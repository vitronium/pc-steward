using PcSteward.Core.Models;
using PcSteward.Core.Security;

namespace PcSteward.Core.Services;

public interface IStorageAnalyzerService
{
    Task<CleanupScanResult> ScanStorageAndTempAsync(CancellationToken cancellationToken = default);
    Task<CleanupExecutionResult> ExecuteConfirmedCleanupAsync(
        IReadOnlyList<CleanupCategory> selectedCategories,
        bool userConfirmed,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Read-only drive usage analyzer and strictly allowlisted temporary-file cleaner.
/// Personal user files are never scanned for deletion or removed automatically.
/// </summary>
public sealed class WindowsStorageAnalyzerService : IStorageAnalyzerService
{
    private readonly ITransactionJournalService _journal;
    private readonly IElevationService _elevation;

    public WindowsStorageAnalyzerService(ITransactionJournalService journal, IElevationService elevation)
    {
        _journal = journal;
        _elevation = elevation;
    }

    public Task<CleanupScanResult> ScanStorageAndTempAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ScanInternal(cancellationToken), cancellationToken);
    }

    private CleanupScanResult ScanInternal(CancellationToken cancellationToken)
    {
        string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        var drives = new List<DriveUsageInfo>();

        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!d.IsReady || d.DriveType != DriveType.Fixed)
            {
                continue;
            }

            long total = d.TotalSize;
            long free = d.AvailableFreeSpace;
            long used = Math.Max(0, total - free);
            double usedPct = total > 0 ? Math.Round(used * 100.0 / total, 1) : 0;
            bool isSys = d.RootDirectory.FullName.Equals(sysRoot, StringComparison.OrdinalIgnoreCase);
            bool lowSpace = free < 15L * 1024 * 1024 * 1024 || usedPct >= 90.0;

            drives.Add(new DriveUsageInfo(
                d.RootDirectory.FullName,
                string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel,
                d.DriveFormat,
                total,
                free,
                used,
                usedPct,
                isSys,
                "Fixed Drive",
                lowSpace));
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string userTemp = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);

        var categorySpecs = new List<(string Id, string Name, string Desc, string[] Paths, bool Admin, bool DefaultSel, string Safety)>
        {
            (
                "user-temp",
                "User Temporary Files",
                "Temporary scratch files created by applications under your local profile Temp folder.",
                [userTemp],
                false,
                true,
                "In-use files are skipped automatically. Personal folders are never touched."
            ),
            (
                "thumb-cache",
                "Explorer Thumbnail Cache",
                "Cached image thumbnails in LocalAppData\\Microsoft\\Windows\\Explorer. Windows regenerates them automatically.",
                [Path.Combine(localAppData, "Microsoft", "Windows", "Explorer")],
                false,
                false,
                "Only thumbcache_*.db files are eligible; active locked cache databases are skipped."
            ),
            (
                "dx-shader-cache",
                "DirectX Shader Cache",
                "Compiled DirectX graphics shaders stored in LocalAppData\\D3DSCache.",
                [Path.Combine(localAppData, "D3DSCache")],
                false,
                false,
                "Games or apps may briefly recompile shaders on next launch."
            ),
            (
                "crash-dumps",
                "Windows Error Reporting & Local Crash Dumps",
                "Diagnostic crash dumps and error reports under LocalAppData\\CrashDumps and ProgramData\\Microsoft\\Windows\\WER\\ReportArchive.",
                [
                    Path.Combine(localAppData, "CrashDumps"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows", "WER", "ReportArchive")
                ],
                false,
                true,
                "Removes historical crash diagnostics only; does not affect applications."
            ),
            (
                "windows-temp",
                "Windows System Temp Folder",
                "System-wide temporary files under C:\\Windows\\Temp.",
                [Path.Combine(windowsDir, "Temp")],
                true,
                false,
                "Requires Administrator permission. Locked files in use by Windows services are skipped."
            )
        };

        var categories = new List<CleanupCategory>();
        foreach (var spec in categorySpecs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (int count, long bytes, int skipped) = MeasurePaths(spec.Id, spec.Paths, cancellationToken);
            categories.Add(new CleanupCategory(
                spec.Id,
                spec.Name,
                spec.Desc,
                spec.Paths,
                count,
                bytes,
                spec.Admin,
                spec.DefaultSel && count > 0,
                spec.Safety,
                skipped));
        }

        return new CleanupScanResult(
            DateTimeOffset.UtcNow,
            drives,
            categories,
            categories.Sum(c => c.TotalBytes));
    }

    private static IReadOnlyDictionary<string, (string[] Roots, bool RequiresElevation)> GetAuthoritativeCategoryRoots()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string userTemp = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);

        return new Dictionary<string, (string[] Roots, bool RequiresElevation)>(StringComparer.OrdinalIgnoreCase)
        {
            ["user-temp"] = ([userTemp], false),
            ["thumb-cache"] = ([Path.Combine(localAppData, "Microsoft", "Windows", "Explorer")], false),
            ["dx-shader-cache"] = ([Path.Combine(localAppData, "D3DSCache")], false),
            ["crash-dumps"] = (
                [
                    Path.Combine(localAppData, "CrashDumps"),
                    Path.Combine(commonAppData, "Microsoft", "Windows", "WER", "ReportArchive")
                ],
                false),
            ["windows-temp"] = ([Path.Combine(windowsDir, "Temp")], true)
        };
    }

    public async Task<CleanupExecutionResult> ExecuteConfirmedCleanupAsync(
        IReadOnlyList<CleanupCategory> selectedCategories,
        bool userConfirmed,
        CancellationToken cancellationToken = default)
    {
        if (!userConfirmed)
        {
            return new CleanupExecutionResult(0, 0, 0, 0, ["Cleanup cancelled: explicit user confirmation is required."], null);
        }

        IReadOnlyDictionary<string, (string[] Roots, bool RequiresElevation)> authoritativeMap = GetAuthoritativeCategoryRoots();

        int deleted = 0;
        int skippedLocked = 0;
        int skippedPolicy = 0;
        long bytesFreed = 0;
        var warnings = new List<string>();

        foreach (CleanupCategory cat in selectedCategories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(cat.Id) || !authoritativeMap.TryGetValue(cat.Id, out var authoritativeSpec))
            {
                skippedPolicy++;
                warnings.Add($"Blocked unrecognized cleanup category '{cat.Id}': only explicitly allowlisted temporary categories are permitted.");
                continue;
            }

            bool requiresElevation = authoritativeSpec.RequiresElevation || cat.RequiresElevation;
            if (requiresElevation && !_elevation.IsElevated)
            {
                warnings.Add($"Skipped '{cat.Name}': requires Administrator permission.");
                continue;
            }

            foreach (string rawRoot in cat.TargetPaths)
            {
                if (string.IsNullOrWhiteSpace(rawRoot))
                {
                    continue;
                }

                string fullRoot;
                try
                {
                    fullRoot = Path.GetFullPath(rawRoot);
                    if (!IsEqualToOrWithinAnyRoot(fullRoot, authoritativeSpec.Roots))
                    {
                        skippedPolicy++;
                        warnings.Add($"[Security Policy SEC-FS-002] Rejected caller-supplied path '{fullRoot}' outside authoritative allowlist for category '{cat.Id}'.");
                        continue;
                    }

                    // If targeting a subdirectory inside an authoritative root, verify zero reparse points down to it
                    if (!IsEqualToAnyRoot(fullRoot, authoritativeSpec.Roots))
                    {
                        SecurityPolicyGuard.EnsureSafeCleanupPath(fullRoot, authoritativeSpec.Roots);
                    }
                }
                catch (SecurityPolicyViolationException ex)
                {
                    skippedPolicy++;
                    warnings.Add(ex.Message);
                    continue;
                }
                catch (Exception ex)
                {
                    skippedPolicy++;
                    warnings.Add($"Skipped invalid path '{rawRoot}': {ex.Message}");
                    continue;
                }

                if (!Directory.Exists(fullRoot))
                {
                    continue;
                }

                // Skip if root itself is a reparse point
                if ((File.GetAttributes(fullRoot) & FileAttributes.ReparsePoint) != 0)
                {
                    skippedPolicy++;
                    warnings.Add($"Skipped '{fullRoot}': symbolic link / junction detected.");
                    continue;
                }

                IEnumerable<string> files = EnumerateFilesSafely(fullRoot, cat.Id);
                foreach (string file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        // Always validate against authoritative server-side allowlisted roots, NEVER caller-supplied roots
                        SecurityPolicyGuard.EnsureSafeCleanupPath(file, authoritativeSpec.Roots);
                    }
                    catch (SecurityPolicyViolationException ex)
                    {
                        skippedPolicy++;
                        warnings.Add(ex.Message);
                        continue;
                    }

                    try
                    {
                        var fi = new FileInfo(file);
                        if (!fi.Exists)
                        {
                            continue;
                        }

                        // Narrow TOCTOU window: re-verify reparse-point bit immediately before deletion
                        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        {
                            skippedPolicy++;
                            warnings.Add($"[Security Policy SEC-FS-003] Skipped '{file}': reparse point detected before deletion.");
                            continue;
                        }

                        long len = fi.Length;
                        // Skip files modified in the last 5 minutes to avoid touching active installer/app temp files
                        if (DateTime.UtcNow - fi.LastWriteTimeUtc < TimeSpan.FromMinutes(5))
                        {
                            skippedLocked++;
                            continue;
                        }

                        fi.Delete();
                        deleted++;
                        bytesFreed += len;
                    }
                    catch (IOException)
                    {
                        skippedLocked++;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        skippedLocked++;
                    }
                }
            }
        }

        TransactionJournalEntry? entry = null;
        if (deleted > 0)
        {
            entry = await _journal.AppendAsync(new TransactionJournalEntry(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                "storage-temp-cleanup",
                $"Temporary file cleanup ({selectedCategories.Count} categories)",
                OptimizationCategory.Storage,
                TransactionActionType.TempCleanup,
                TransactionStatus.NonReversibleCompleted,
                IsReversible: false,
                ElevationUsed: _elevation.IsElevated,
                Description: $"Removed {deleted} temporary files ({FormatBytes(bytesFreed)}), skipped {skippedLocked} active/locked files. Deleted temporary cache files cannot be restored; personal folders were never accessed.",
                RegistrySnapshots: [],
                StartupSnapshots: [],
                PowerPlanSnapshot: null,
                DriverBackupRecord: null,
                CleanupBytesFreed: bytesFreed,
                CleanupFilesRemoved: deleted,
                RestorePointAttempted: false,
                RestorePointMessage: null,
                RolledBackAtUtc: null,
                IntegritySha256: string.Empty), cancellationToken).ConfigureAwait(false);
        }

        return new CleanupExecutionResult(deleted, skippedLocked, skippedPolicy, bytesFreed, warnings, entry);
    }

    private static (int Count, long Bytes, int Skipped) MeasurePaths(
        string categoryId,
        IEnumerable<string> roots,
        CancellationToken cancellationToken)
    {
        int count = 0;
        long total = 0;
        int skipped = 0;

        foreach (string root in roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            try
            {
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                {
                    skipped++;
                    continue;
                }
            }
            catch
            {
                skipped++;
                continue;
            }

            foreach (string file in EnumerateFilesSafely(root, categoryId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var fi = new FileInfo(file);
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped++;
                        continue;
                    }

                    count++;
                    total += fi.Length;
                }
                catch
                {
                    skipped++;
                }
            }
        }

        return (count, total, skipped);
    }

    private static IEnumerable<string> EnumerateFilesSafely(string root, string categoryId)
    {
        var queue = new Queue<string>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            string[] files;
            try
            {
                files = Directory.GetFiles(current);
            }
            catch
            {
                continue;
            }

            foreach (string file in files)
            {
                if (categoryId == "thumb-cache")
                {
                    string name = Path.GetFileName(file);
                    if (!name.StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase) ||
                        !name.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                yield return file;
            }

            if (categoryId == "thumb-cache")
            {
                continue;
            }

            string[] dirs;
            try
            {
                dirs = Directory.GetDirectories(current);
            }
            catch
            {
                continue;
            }

            foreach (string dir in dirs)
            {
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                    {
                        queue.Enqueue(dir);
                    }
                }
                catch
                {
                }
            }
        }
    }

    private static bool IsEqualToAnyRoot(string fullCandidate, IEnumerable<string> allowedRoots)
    {
        string trimmedCandidate = fullCandidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (string root in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            string trimmedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmedCandidate.Equals(trimmedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsEqualToOrWithinAnyRoot(string fullCandidate, IEnumerable<string> allowedRoots)
    {
        if (IsEqualToAnyRoot(fullCandidate, allowedRoots))
        {
            return true;
        }

        foreach (string root in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            string fullRoot = Path.GetFullPath(root);
            string normalizedRoot = fullRoot.EndsWith(Path.DirectorySeparatorChar)
                ? fullRoot
                : fullRoot + Path.DirectorySeparatorChar;
            if (fullCandidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }
        return $"{value:F1} {units[idx]}";
    }
}
