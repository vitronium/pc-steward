using System.Diagnostics;
using Microsoft.Win32;
using PcSteward.Core.Models;

namespace PcSteward.Core.Services;

public interface IStartupManagerService
{
    Task<IReadOnlyList<StartupEntry>> ScanStartupEntriesAsync(CancellationToken cancellationToken = default);
    Task<OptimizationApplyResult> SetStartupEntryEnabledAsync(
        StartupEntry entry,
        bool enable,
        bool userConfirmed,
        CancellationToken cancellationToken = default);
    Task<RollbackResult> RollbackStartupSnapshotAsync(
        TransactionJournalEntry journalEntry,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BackgroundProcessInfo>> SampleBackgroundProcessesAsync(
        int maxCount = 25,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads Windows startup entries and toggles them non-destructively using Windows' official
/// StartupApproved binary flags (the same mechanism Windows Task Manager uses).
/// </summary>
public sealed class WindowsStartupManagerService : IStartupManagerService
{
    private const string RunSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunApprovedSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Run32SubKey = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32ApprovedSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";

    private static readonly HashSet<string> CriticalProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "services",
        "lsass", "svchost", "dwm", "explorer", "MsMpEng", "SecurityHealthService",
        "NisSrv", "spoolsv", "fontdrvhost", "sihost", "ctfmon", "Memory Compression"
    };

    private readonly IRegistryAccessor _registry;
    private readonly IElevationService _elevationService;
    private readonly ITransactionJournalService _journal;

    public WindowsStartupManagerService(
        IRegistryAccessor registry,
        IElevationService elevationService,
        ITransactionJournalService journal)
    {
        _registry = registry;
        _elevationService = elevationService;
        _journal = journal;
    }

    public Task<IReadOnlyList<StartupEntry>> ScanStartupEntriesAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<StartupEntry>>(() =>
        {
            var entries = new List<StartupEntry>();

            ReadRegistryRunEntries(entries, RegistryHive.CurrentUser, RunSubKey, RunApprovedSubKey, "Current User (HKCU)", requiresElevation: false);
            ReadRegistryRunEntries(entries, RegistryHive.LocalMachine, RunSubKey, RunApprovedSubKey, "All Users (HKLM)", requiresElevation: true);
            ReadRegistryRunEntries(entries, RegistryHive.LocalMachine, Run32SubKey, Run32ApprovedSubKey, "All Users 32-bit (HKLM)", requiresElevation: true);

            // Inspect user Startup folder (read-only awareness)
            string userStartupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (Directory.Exists(userStartupDir))
            {
                foreach (string file in Directory.EnumerateFiles(userStartupDir))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string fileName = Path.GetFileName(file);
                    if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    entries.Add(new StartupEntry(
                        $"folder-user:{fileName}",
                        Path.GetFileNameWithoutExtension(fileName),
                        file,
                        "User Startup Folder",
                        "Current User",
                        IsEnabled: true,
                        Publisher: InferPublisher(file),
                        IsMicrosoftComponent: file.Contains("Microsoft", StringComparison.OrdinalIgnoreCase),
                        AssessmentNote: "Shortcut launched from user Startup folder. Manage via Startup folder or Task Manager.",
                        RequiresElevationToToggle: false,
                        RegistryHive: "Folder",
                        ApprovedSubKeyPath: userStartupDir,
                        ValueName: fileName,
                        IsScheduledTask: false));
                }
            }

            return entries
                .OrderByDescending(e => e.IsEnabled)
                .ThenBy(e => e.RequiresElevationToToggle)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, cancellationToken);
    }

    private void ReadRegistryRunEntries(
        List<StartupEntry> target,
        RegistryHive hive,
        string runSubKey,
        string approvedSubKey,
        string locationLabel,
        bool requiresElevation)
    {
        IReadOnlyDictionary<string, object?> runValues = _registry.EnumerateValues(hive, runSubKey);
        IReadOnlyDictionary<string, object?> approvedValues = _registry.EnumerateValues(hive, approvedSubKey);

        foreach (KeyValuePair<string, object?> kv in runValues)
        {
            if (string.IsNullOrWhiteSpace(kv.Key))
            {
                continue;
            }

            string command = kv.Value?.ToString()?.Trim() ?? string.Empty;
            bool isEnabled = IsStartupApprovedEnabled(approvedValues.TryGetValue(kv.Key, out object? approvedObj) ? approvedObj as byte[] : null);
            string publisher = InferPublisher(command);
            bool isMs = publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.Contains("SecurityHealth", StringComparison.OrdinalIgnoreCase);

            string assessment = BuildStartupAssessment(kv.Key, command, isMs);

            target.Add(new StartupEntry(
                $"{hive}:{runSubKey}:{kv.Key}",
                kv.Key,
                command,
                locationLabel,
                hive == RegistryHive.CurrentUser ? "Current User" : "All Users",
                isEnabled,
                publisher,
                isMs,
                assessment,
                requiresElevation,
                hive.ToString(),
                approvedSubKey,
                kv.Key,
                IsScheduledTask: false));
        }
    }

    public async Task<OptimizationApplyResult> SetStartupEntryEnabledAsync(
        StartupEntry entry,
        bool enable,
        bool userConfirmed,
        CancellationToken cancellationToken = default)
    {
        if (!userConfirmed)
        {
            return new OptimizationApplyResult(false, false, "Explicit user confirmation is required before changing startup items.", null);
        }

        if (IsProtectedSecurityStartupEntry(entry.Name, entry.ValueName, entry.Command))
        {
            return new OptimizationApplyResult(
                false,
                false,
                "Blocked by security policy: Windows Security notification tray and Defender startup entries cannot be disabled.",
                null);
        }

        if (entry.RegistryHive == "Folder")
        {
            return new OptimizationApplyResult(
                false,
                false,
                "Startup folder shortcuts are displayed read-only so personal files are never deleted automatically.",
                null);
        }

        if (!Enum.TryParse<RegistryHive>(entry.RegistryHive, ignoreCase: false, out RegistryHive hive) ||
            (hive != RegistryHive.CurrentUser && hive != RegistryHive.LocalMachine))
        {
            return new OptimizationApplyResult(
                false,
                false,
                $"Unsupported registry hive '{entry.RegistryHive}' for startup entry '{entry.Name}'.",
                null);
        }

        if (!IsAllowedStartupApprovedSubKey(entry.ApprovedSubKeyPath))
        {
            return new OptimizationApplyResult(
                false,
                false,
                $"Blocked by security policy: startup toggles may only modify official Windows StartupApproved keys, not '{entry.ApprovedSubKeyPath}'.",
                null);
        }

        bool needsElevation = hive == RegistryHive.LocalMachine || entry.RequiresElevationToToggle;
        if (needsElevation && !_elevationService.IsElevated)
        {
            return new OptimizationApplyResult(
                false,
                RequiresElevation: true,
                $"Administrator permission is required to change all-users startup entry '{entry.Name}'.",
                null);
        }

        RegistryReadResult existing = _registry.ReadValue(hive, entry.ApprovedSubKeyPath, entry.ValueName);
        byte[]? origBytes = existing.Value as byte[];
        bool wasEnabled = IsStartupApprovedEnabled(origBytes);

        // Windows StartupApproved 12-byte structure:
        // First byte 0x02 = enabled, 0x03 = disabled; bytes 4..11 = FILETIME when disabled (or 0 when enabled)
        byte[] newBytes = new byte[12];
        if (enable)
        {
            newBytes[0] = 0x02;
        }
        else
        {
            newBytes[0] = 0x03;
            byte[] fileTime = BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc());
            Array.Copy(fileTime, 0, newBytes, 4, 8);
        }

        _registry.WriteValue(hive, entry.ApprovedSubKeyPath, entry.ValueName, newBytes, RegistryValueKind.Binary);

        var snapshot = new StartupSnapshot(
            hive.ToString(),
            entry.ApprovedSubKeyPath,
            entry.ValueName,
            existing.Exists,
            origBytes is not null ? Convert.ToBase64String(origBytes) : null,
            wasEnabled);

        TransactionJournalEntry journalEntry;
        try
        {
            journalEntry = await _journal.AppendAsync(new TransactionJournalEntry(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                $"startup-toggle:{entry.Name}",
                $"{(enable ? "Enable" : "Disable")} startup app: {entry.Name}",
                OptimizationCategory.Startup,
                TransactionActionType.StartupToggle,
                TransactionStatus.Applied,
                IsReversible: true,
                ElevationUsed: needsElevation,
                Description: $"Updated Task Manager StartupApproved flag for '{entry.Name}' ({entry.LocationLabel}) from {(wasEnabled ? "Enabled" : "Disabled")} to {(enable ? "Enabled" : "Disabled")}. Original registry Run entry was preserved intact.",
                RegistrySnapshots: [],
                StartupSnapshots: [snapshot],
                PowerPlanSnapshot: null,
                DriverBackupRecord: null,
                CleanupBytesFreed: null,
                CleanupFilesRemoved: null,
                RestorePointAttempted: false,
                RestorePointMessage: null,
                RolledBackAtUtc: null,
                IntegritySha256: string.Empty), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Revert registry write if journal persistence failed so no unjournaled mutation remains
            try
            {
                if (!existing.Exists)
                {
                    _registry.DeleteValueIfExists(hive, entry.ApprovedSubKeyPath, entry.ValueName);
                }
                else if (origBytes is not null)
                {
                    _registry.WriteValue(hive, entry.ApprovedSubKeyPath, entry.ValueName, origBytes, RegistryValueKind.Binary);
                }
            }
            catch
            {
            }

            throw;
        }

        return new OptimizationApplyResult(
            true,
            false,
            $"Startup entry '{entry.Name}' is now {(enable ? "enabled" : "disabled")}. Change recorded in Optimization History.",
            journalEntry);
    }

    public async Task<RollbackResult> RollbackStartupSnapshotAsync(
        TransactionJournalEntry journalEntry,
        CancellationToken cancellationToken = default)
    {
        if (!_journal.VerifyEntryIntegrity(journalEntry))
        {
            return new RollbackResult(
                false,
                false,
                "Rollback refused: startup journal entry integrity hash check failed (file may have been modified externally).",
                journalEntry);
        }

        if (journalEntry.Status == TransactionStatus.RolledBack)
        {
            return new RollbackResult(true, false, $"Startup change '{journalEntry.Title}' was already rolled back.", journalEntry);
        }

        if (journalEntry.StartupSnapshots.Count == 0)
        {
            return new RollbackResult(false, false, "No startup snapshots were recorded in this transaction.", journalEntry);
        }

        // Pre-validate every snapshot (hive, allowed key, elevation) before mutating any registry key
        var parsedSnapshots = new List<(RegistryHive Hive, StartupSnapshot Snapshot)>(journalEntry.StartupSnapshots.Count);
        foreach (StartupSnapshot snap in journalEntry.StartupSnapshots)
        {
            if (!Enum.TryParse<RegistryHive>(snap.Hive, ignoreCase: false, out RegistryHive hive) ||
                (hive != RegistryHive.CurrentUser && hive != RegistryHive.LocalMachine))
            {
                return new RollbackResult(false, false, $"Invalid registry hive '{snap.Hive}' in startup snapshot.", journalEntry);
            }

            if (!IsAllowedStartupApprovedSubKey(snap.ApprovedSubKeyPath))
            {
                return new RollbackResult(false, false, $"Blocked rollback to non-StartupApproved registry key '{snap.ApprovedSubKeyPath}'.", journalEntry);
            }

            if (hive == RegistryHive.LocalMachine && !_elevationService.IsElevated)
            {
                return new RollbackResult(
                    false,
                    RequiresElevation: true,
                    $"Administrator permission is required to revert all-users startup entry '{snap.ValueName}'.",
                    journalEntry);
            }

            parsedSnapshots.Add((hive, snap));
        }

        foreach ((RegistryHive hive, StartupSnapshot snap) in parsedSnapshots)
        {
            if (!snap.ExistedInApprovedKey)
            {
                _registry.DeleteValueIfExists(hive, snap.ApprovedSubKeyPath, snap.ValueName);
            }
            else if (snap.OriginalApprovedBytesBase64 is not null)
            {
                byte[] orig = Convert.FromBase64String(snap.OriginalApprovedBytesBase64);
                _registry.WriteValue(hive, snap.ApprovedSubKeyPath, snap.ValueName, orig, RegistryValueKind.Binary);
            }
        }

        TransactionJournalEntry updated = await _journal.UpdateStatusAsync(
            journalEntry.TransactionId,
            TransactionStatus.RolledBack,
            DateTimeOffset.UtcNow,
            cancellationToken).ConfigureAwait(false);

        return new RollbackResult(true, false, $"Reverted '{journalEntry.Title}' to its exact previous state.", updated);
    }

    private static bool IsAllowedStartupApprovedSubKey(string? subKeyPath)
    {
        if (string.IsNullOrWhiteSpace(subKeyPath))
        {
            return false;
        }

        return subKeyPath.Equals(RunApprovedSubKey, StringComparison.OrdinalIgnoreCase) ||
               subKeyPath.Equals(Run32ApprovedSubKey, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProtectedSecurityStartupEntry(string? name, string? valueName, string? command)
    {
        static bool Matches(string? text) =>
            !string.IsNullOrWhiteSpace(text) &&
            (text.Contains("SecurityHealth", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("SecurityHealthSystray", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("WindowsDefender", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("MsMpEng", StringComparison.OrdinalIgnoreCase));

        return Matches(name) || Matches(valueName) || Matches(command);
    }

    public Task<IReadOnlyList<BackgroundProcessInfo>> SampleBackgroundProcessesAsync(
        int maxCount = 25,
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<BackgroundProcessInfo>>(() =>
        {
            var list = new List<BackgroundProcessInfo>();
            foreach (Process p in Process.GetProcesses())
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    double ramMb = Math.Round(p.WorkingSet64 / (1024.0 * 1024.0), 1);
                    if (ramMb < 5.0)
                    {
                        continue;
                    }

                    bool isCritical = CriticalProcessNames.Contains(p.ProcessName);
                    string desc = p.ProcessName;
                    try
                    {
                        string? fileDesc = p.MainModule?.FileVersionInfo.FileDescription;
                        if (!string.IsNullOrWhiteSpace(fileDesc))
                        {
                            desc = fileDesc.Trim();
                        }
                    }
                    catch
                    {
                        // Standard-user access denied on elevated/protected processes — expected
                    }

                    string note = isCritical
                        ? "Protected Windows system or security process (do not terminate)."
                        : ramMb >= 400
                            ? "High memory footprint — inspect if idle or unintended at startup."
                            : "Normal user/background process.";

                    list.Add(new BackgroundProcessInfo(
                        p.Id,
                        p.ProcessName,
                        desc,
                        ramMb,
                        p.Threads.Count,
                        isCritical,
                        note));
                }
                catch
                {
                }
                finally
                {
                    p.Dispose();
                }
            }

            return list
                .OrderByDescending(x => x.WorkingSetMb)
                .Take(maxCount)
                .ToList();
        }, cancellationToken);
    }

    public static bool IsStartupApprovedEnabled(byte[]? approvedBytes)
    {
        if (approvedBytes is null || approvedBytes.Length == 0)
        {
            return true;
        }

        // Even values (0x02, 0x06) mean enabled; odd values (0x03, 0x07) mean disabled in Windows Explorer
        return (approvedBytes[0] & 0x01) == 0;
    }

    private static string InferPublisher(string command)
    {
        if (command.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("OneDrive", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("Edge", StringComparison.OrdinalIgnoreCase))
        {
            return "Microsoft";
        }
        if (command.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            return "Intel";
        }
        if (command.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
        {
            return "NVIDIA";
        }
        if (command.Contains("AMD", StringComparison.OrdinalIgnoreCase))
        {
            return "AMD";
        }
        if (command.Contains("Discord", StringComparison.OrdinalIgnoreCase))
        {
            return "Discord";
        }
        if (command.Contains("Steam", StringComparison.OrdinalIgnoreCase))
        {
            return "Valve";
        }
        if (command.Contains("Spotify", StringComparison.OrdinalIgnoreCase))
        {
            return "Spotify";
        }
        return "Third-party / Unverified publisher";
    }

    private static string BuildStartupAssessment(string name, string command, bool isMicrosoft)
    {
        if (name.Contains("SecurityHealth", StringComparison.OrdinalIgnoreCase))
        {
            return "Core Windows Security indicator — protected and kept enabled.";
        }

        if (command.Contains("Discord", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("Spotify", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("Steam", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("EpicGames", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("Adobe", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("Teams", StringComparison.OrdinalIgnoreCase))
        {
            return "Optional launcher/chat app — disabling at sign-in can shorten login time and reduce idle RAM/battery use.";
        }

        if (isMicrosoft)
        {
            return "Microsoft component — review whether you rely on automatic startup (e.g., OneDrive sync) before disabling.";
        }

        return "Review whether you use this application immediately after signing in.";
    }
}
