using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Text.Json;
using PcSteward.Core.Models;

namespace PcSteward.Core.Services;

public interface IMeasurementService
{
    Task<SystemSnapshot> CaptureSnapshotAsync(
        string label,
        HardwareProfile hardwareProfile,
        PowerBatterySnapshot powerSnapshot,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SystemSnapshot>> GetSavedSnapshotsAsync(CancellationToken cancellationToken = default);
    BeforeAfterComparison Compare(SystemSnapshot before, SystemSnapshot after, IReadOnlyList<TransactionJournalEntry> journalEntries);
}

/// <summary>
/// Captures honest, timestamped system measurements before and after maintenance actions.
/// Explicitly separates configuration changes applied from measured system deltas and never
/// fabricates FPS gains or synthetic health scores.
/// </summary>
public sealed class WindowsMeasurementService : IMeasurementService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ITransactionJournalService _journal;
    private readonly string _snapshotsPath;

    public WindowsMeasurementService(ITransactionJournalService journal, string? snapshotsPath = null)
    {
        _journal = journal;
        _snapshotsPath = snapshotsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PcSteward",
            "snapshots.json");
    }

    public async Task<SystemSnapshot> CaptureSnapshotAsync(
        string label,
        HardwareProfile hardwareProfile,
        PowerBatterySnapshot powerSnapshot,
        CancellationToken cancellationToken = default)
    {
        double? idleCpu = await SampleIdleCpuPercentAsync(cancellationToken).ConfigureAwait(false);
        double? lastBootSeconds = TryReadLastBootDurationSeconds();

        string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        long freeBytes = 0;
        try
        {
            var di = new DriveInfo(sysRoot);
            if (di.IsReady)
            {
                freeBytes = di.AvailableFreeSpace;
            }
        }
        catch
        {
        }

        int processCount = Process.GetProcesses().Length;
        double memTotalMb = Math.Round(hardwareProfile.Memory.TotalPhysicalBytes / (1024.0 * 1024.0), 0);
        double memAvailMb = Math.Round(hardwareProfile.Memory.AvailablePhysicalBytes / (1024.0 * 1024.0), 0);
        double memUsedMb = Math.Max(0, memTotalMb - memAvailMb);

        IReadOnlyList<TransactionJournalEntry> entries = await _journal.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        List<string> appliedIds = entries
            .Where(e => e.Status is TransactionStatus.Applied or TransactionStatus.NonReversibleCompleted)
            .Select(e => e.TransactionId)
            .ToList();

        var snapshot = new SystemSnapshot(
            Guid.NewGuid().ToString("N")[..12],
            string.IsNullOrWhiteSpace(label) ? $"Snapshot {DateTime.Now:yyyy-MM-dd HH:mm}" : label.Trim(),
            DateTimeOffset.UtcNow,
            lastBootSeconds,
            idleCpu,
            memUsedMb,
            memTotalMb,
            freeBytes,
            processCount,
            powerSnapshot.Battery.WearPercent,
            powerSnapshot.ActivePowerPlan?.Name ?? "Unknown",
            powerSnapshot.Thermal.CpuPerformancePercent,
            powerSnapshot.Thermal.AcpiTemperatureCelsius,
            appliedIds);

        await PersistSnapshotAsync(snapshot, cancellationToken).ConfigureAwait(false);
        return snapshot;
    }

    public async Task<IReadOnlyList<SystemSnapshot>> GetSavedSnapshotsAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_snapshotsPath))
        {
            return [];
        }

        string json = await File.ReadAllTextAsync(_snapshotsPath, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        List<SystemSnapshot> list = JsonSerializer.Deserialize<List<SystemSnapshot>>(json, JsonOptions) ?? [];
        return list.OrderByDescending(s => s.CapturedAtUtc).ToList();
    }

    public BeforeAfterComparison Compare(
        SystemSnapshot before,
        SystemSnapshot after,
        IReadOnlyList<TransactionJournalEntry> journalEntries)
    {
        var beforeSet = new HashSet<string>(before.AppliedTransactionIds, StringComparer.Ordinal);
        List<string> appliedBetween = journalEntries
            .Where(e => after.AppliedTransactionIds.Contains(e.TransactionId) && !beforeSet.Contains(e.TransactionId))
            .OrderBy(e => e.TimestampUtc)
            .Select(e => $"{e.Title} ({e.ActionType})")
            .ToList();

        var deltas = new List<MetricDelta>();

        if (before.IdleCpuPercent is not null && after.IdleCpuPercent is not null)
        {
            double diff = Math.Round(after.IdleCpuPercent.Value - before.IdleCpuPercent.Value, 1);
            deltas.Add(new MetricDelta(
                "Sampled Idle CPU Usage",
                "%",
                $"{before.IdleCpuPercent:F1}%",
                $"{after.IdleCpuPercent:F1}%",
                FormatSigned(diff, "%"),
                Math.Abs(diff) < 1.5 ? "Within normal run-to-run background noise." : diff < 0 ? "Lower sampled CPU usage." : "Higher sampled CPU usage (check active background apps).",
                IsConfigurationFactOnly: false));
        }

        double memDiffMb = Math.Round(after.MemoryUsedMb - before.MemoryUsedMb, 0);
        deltas.Add(new MetricDelta(
            "Memory In Use",
            "MB",
            $"{before.MemoryUsedMb:N0} MB",
            $"{after.MemoryUsedMb:N0} MB",
            FormatSigned(memDiffMb, " MB"),
            Math.Abs(memDiffMb) < 150 ? "Minimal difference; Windows caches frequently used pages automatically." : memDiffMb < 0 ? "Less physical RAM in use." : "More physical RAM in use.",
            IsConfigurationFactOnly: false));

        long freeDiffBytes = after.SystemDriveFreeBytes - before.SystemDriveFreeBytes;
        deltas.Add(new MetricDelta(
            "System Drive Free Space",
            "GB",
            WindowsStorageAnalyzerService.FormatBytes(before.SystemDriveFreeBytes),
            WindowsStorageAnalyzerService.FormatBytes(after.SystemDriveFreeBytes),
            (freeDiffBytes >= 0 ? "+" : "-") + WindowsStorageAnalyzerService.FormatBytes(Math.Abs(freeDiffBytes)),
            freeDiffBytes > 0 ? "More free disk space available." : freeDiffBytes == 0 ? "Unchanged." : "Less free space (may reflect normal OS/app activity).",
            IsConfigurationFactOnly: false));

        int procDiff = after.RunningProcessCount - before.RunningProcessCount;
        deltas.Add(new MetricDelta(
            "Running Process Count",
            "processes",
            before.RunningProcessCount.ToString(),
            after.RunningProcessCount.ToString(),
            FormatSigned(procDiff, string.Empty),
            procDiff < 0 ? "Fewer concurrent background processes." : procDiff == 0 ? "Unchanged." : "More processes active during the second sample.",
            IsConfigurationFactOnly: false));

        if (before.LastBootDurationSeconds is not null || after.LastBootDurationSeconds is not null)
        {
            string bStr = before.LastBootDurationSeconds is not null ? $"{before.LastBootDurationSeconds:F1} s" : "Not logged";
            string aStr = after.LastBootDurationSeconds is not null ? $"{after.LastBootDurationSeconds:F1} s" : "Not logged";
            string dStr = before.LastBootDurationSeconds is not null && after.LastBootDurationSeconds is not null
                ? FormatSigned(Math.Round(after.LastBootDurationSeconds.Value - before.LastBootDurationSeconds.Value, 1), " s")
                : "Reboot required to re-measure";
            deltas.Add(new MetricDelta(
                "Last Recorded Windows Boot Duration",
                "seconds",
                bStr,
                aStr,
                dStr,
                "Read from Windows Diagnostics-Performance Event ID 100 when available. Startup changes require a reboot to measure.",
                IsConfigurationFactOnly: false));
        }

        deltas.Add(new MetricDelta(
            "Active Power Plan (Configuration)",
            string.Empty,
            before.ActivePowerPlanName,
            after.ActivePowerPlanName,
            before.ActivePowerPlanName.Equals(after.ActivePowerPlanName, StringComparison.OrdinalIgnoreCase) ? "Unchanged" : "Changed",
            "Configuration state — not a benchmark score.",
            IsConfigurationFactOnly: true));

        if (before.BatteryWearPercent is not null || after.BatteryWearPercent is not null)
        {
            deltas.Add(new MetricDelta(
                "Battery Capacity Wear",
                "%",
                before.BatteryWearPercent is not null ? $"{before.BatteryWearPercent:F1}%" : "N/A",
                after.BatteryWearPercent is not null ? $"{after.BatteryWearPercent:F1}%" : "N/A",
                "Hardware condition",
                "Reflects physical battery chemistry; software changes cannot reverse hardware cell wear.",
                IsConfigurationFactOnly: false));
        }

        if (before.AcpiTemperatureCelsius is not null || after.AcpiTemperatureCelsius is not null)
        {
            deltas.Add(new MetricDelta(
                "ACPI Thermal Zone Temperature",
                "°C",
                before.AcpiTemperatureCelsius is not null ? $"{before.AcpiTemperatureCelsius:F1} °C" : "Not exposed",
                after.AcpiTemperatureCelsius is not null ? $"{after.AcpiTemperatureCelsius:F1} °C" : "Not exposed",
                before.AcpiTemperatureCelsius is not null && after.AcpiTemperatureCelsius is not null
                    ? FormatSigned(Math.Round(after.AcpiTemperatureCelsius.Value - before.AcpiTemperatureCelsius.Value, 1), " °C")
                    : "N/A",
                "Depends heavily on ambient room temperature and workload.",
                IsConfigurationFactOnly: false));
        }

        string methodology =
            "Measurements reflect real point-in-time Windows counters captured locally. " +
            "Configuration changes are listed separately from measured deltas. PC Steward never invents FPS gains or composite optimization scores.";

        return new BeforeAfterComparison(before, after, appliedBetween, deltas, methodology);
    }

    private static async Task<double?> SampleIdleCpuPercentAsync(CancellationToken cancellationToken)
    {
        return await Task.Run<double?>(() =>
        {
            try
            {
                using var counter = new PerformanceCounter("Processor", "% Processor Time", "_Total", readOnly: true);
                _ = counter.NextValue();
                double sum = 0;
                const int samples = 4;
                for (int i = 0; i < samples; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Thread.Sleep(350);
                    sum += counter.NextValue();
                }

                return Math.Round(sum / samples, 1);
            }
            catch
            {
                return null;
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private static double? TryReadLastBootDurationSeconds()
    {
        try
        {
            const string logName = "Microsoft-Windows-Diagnostics-Performance/Operational";
            var query = new EventLogQuery(logName, PathType.LogName, "*[System[(EventID=100)]]")
            {
                ReverseDirection = true
            };

            using var reader = new EventLogReader(query);
            using EventRecord? record = reader.ReadEvent();
            if (record is null)
            {
                return null;
            }

            // Event ID 100 typically puts BootTime (ms) in Properties[6]
            if (record.Properties.Count > 6 && record.Properties[6].Value is uint bootMs && bootMs > 0)
            {
                return Math.Round(bootMs / 1000.0, 1);
            }
        }
        catch
        {
            // Diagnostics-Performance log may be restricted for standard users on some builds
        }

        return null;
    }

    private async Task PersistSnapshotAsync(SystemSnapshot snapshot, CancellationToken cancellationToken)
    {
        List<SystemSnapshot> list = (await GetSavedSnapshotsAsync(cancellationToken).ConfigureAwait(false)).ToList();
        list.Add(snapshot);
        if (list.Count > 40)
        {
            list = list.OrderByDescending(s => s.CapturedAtUtc).Take(40).ToList();
        }

        string? dir = Path.GetDirectoryName(_snapshotsPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string temp = $"{_snapshotsPath}.{Guid.NewGuid():N}.tmp";
        byte[] payload = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(list, JsonOptions));
        await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await fs.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
            fs.Flush(flushToDisk: true);
        }
        File.Move(temp, _snapshotsPath, overwrite: true);
    }

    private static string FormatSigned(double value, string suffix)
    {
        if (Math.Abs(value) < 0.05)
        {
            return $"0{suffix}";
        }

        return value > 0 ? $"+{value:0.#}{suffix}" : $"{value:0.#}{suffix}";
    }
}
