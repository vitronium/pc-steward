using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.ViewModels;

public sealed record QuickNavShortcut(string Label, string PageTag);

public sealed class VerifiedFindingItem
{
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public StatusBadgeVariant StatusVariant { get; init; } = StatusBadgeVariant.Neutral;
    public string ActionLabel { get; init; } = "Inspect";
    public string TargetPageTag { get; init; } = "overview";
}

public sealed partial class OverviewViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasProfile;

    [ObservableProperty]
    private string _systemTitle = "Scanning local hardware...";

    [ObservableProperty]
    private string _formFactorLabel = "Unknown";

    [ObservableProperty]
    private string _osSummary = string.Empty;

    [ObservableProperty]
    private string _osCompatStatus = string.Empty;

    [ObservableProperty]
    private StatusBadgeVariant _osCompatVariant = StatusBadgeVariant.Verified;

    [ObservableProperty]
    private string _osCompatNotes = string.Empty;

    [ObservableProperty]
    private string _cpuSummary = string.Empty;

    [ObservableProperty]
    private string _memorySummary = string.Empty;

    [ObservableProperty]
    private string _gpuSummary = string.Empty;

    [ObservableProperty]
    private string _elevationSummary = string.Empty;

    [ObservableProperty]
    private string _lastScanText = "Not yet scanned";

    [ObservableProperty]
    private string _snapshotHeading = "Before-and-After Measurement";

    [ObservableProperty]
    private string _snapshotSummary = "Capture a local baseline before applying maintenance changes to compare real Windows metrics honestly.";

    [ObservableProperty]
    private string _snapshotButtonText = "Open Measurement Panel";

    [ObservableProperty]
    private int _appliedJournalCount;

    [ObservableProperty]
    private int _networkRequestCount;

    public bool CanRelaunchElevated => !_state.IsElevated;
    public Visibility ElevateButtonVisibility => !_state.IsElevated ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ContentVisibility => HasProfile ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmptyVisibility => HasProfile ? Visibility.Collapsed : Visibility.Visible;

    public ObservableCollection<VerifiedFindingItem> Findings { get; } = [];
    public ObservableCollection<MetricDelta> LatestDeltas { get; } = [];

    public IReadOnlyList<QuickNavShortcut> QuickShortcuts { get; } =
    [
        new("Hardware", "hardware"),
        new("Performance", "performance"),
        new("Drivers", "drivers"),
        new("Startup", "startup"),
        new("Storage", "storage"),
        new("Privacy", "privacy"),
        new("Power & Battery", "power"),
        new("History", "history")
    ];

    public Visibility LatestDeltasVisibility => LatestDeltas.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public OverviewViewModel()
    {
        RefreshFromState();
    }

    partial void OnHasProfileChanged(bool value)
    {
        OnPropertyChanged(nameof(ContentVisibility));
        OnPropertyChanged(nameof(EmptyVisibility));
    }

    public void RefreshFromState()
    {
        IsLoading = _state.IsScanning;
        HardwareProfile? hp = _state.HardwareProfile;
        HasProfile = hp is not null;

        ElevationSummary = _state.IsElevated
            ? "Administrator (machine-wide actions unlocked; explicit confirmation still required)"
            : "Standard User (read-only scanning & user-level settings active; zero unnecessary UAC prompts)";

        LastScanText = _state.LastFullScanUtc is not null
            ? $"Last local scan: {UiHelpers.FormatTimestampLocal(_state.LastFullScanUtc.Value)} (0 automatic network requests)"
            : "Local read-only scan pending";

        AppliedJournalCount = _state.JournalEntries.Count(e => e.Status == TransactionStatus.Applied);
        NetworkRequestCount = _state.NetworkAuditLog.GetEntries().Count;

        if (hp is null)
        {
            return;
        }

        string modelPart = string.Equals(hp.Motherboard.SystemModel, "Unknown", StringComparison.OrdinalIgnoreCase)
            ? hp.Motherboard.BoardProduct
            : hp.Motherboard.SystemModel;
        SystemTitle = $"{hp.Motherboard.SystemManufacturer} {modelPart}".Trim();
        FormFactorLabel = hp.FormFactor.ToString();

        OsSummary = $"{hp.OperatingSystem.Caption} ({hp.OperatingSystem.DisplayVersion}, Build {hp.OperatingSystem.BuildNumber}, {hp.OperatingSystem.Architecture})";
        OsCompatStatus = hp.OperatingSystem.CompatibilityStatus;
        OsCompatVariant = hp.OperatingSystem.IsWindows11
            ? StatusBadgeVariant.Verified
            : hp.OperatingSystem.BuildNumber >= 19041
                ? StatusBadgeVariant.Neutral
                : StatusBadgeVariant.Caution;
        OsCompatNotes = hp.OperatingSystem.CompatibilityNotes;

        CpuSummary = $"{hp.Cpu.Name} ({hp.Cpu.PhysicalCores} cores / {hp.Cpu.LogicalProcessors} logical threads, max {hp.Cpu.MaxClockSpeedMHz:N0} MHz)";
        MemorySummary = $"{UiHelpers.FormatBytes(hp.Memory.TotalPhysicalBytes)} total ({UiHelpers.FormatBytes(hp.Memory.AvailablePhysicalBytes)} available) — {hp.Memory.ChannelConfigurationEstimate}";
        GpuSummary = hp.Gpus.Count > 0
            ? string.Join("  •  ", hp.Gpus.Select(g => $"{g.Name} ({UiHelpers.FormatVram(g.AdapterRamBytes)})"))
            : "No display adapter reported";

        RebuildFindings(hp);
        RebuildSnapshotSummary();
    }

    private void RebuildFindings(HardwareProfile hp)
    {
        Findings.Clear();

        // 1. Displays running below max Hz
        foreach (DisplayInfo d in hp.Displays.Where(x => x.IsRunningBelowMaxRefreshRate))
        {
            Findings.Add(new VerifiedFindingItem
            {
                Title = $"Display refresh rate below maximum ({d.CurrentRefreshRateHz} Hz vs {d.MaxSupportedRefreshRateHz} Hz)",
                Detail = $"'{d.FriendlyName}' at {d.CurrentWidth}x{d.CurrentHeight} supports up to {d.MaxSupportedRefreshRateHz} Hz. Check Windows Settings -> Display -> Advanced display.",
                StatusText = "Caution",
                StatusVariant = StatusBadgeVariant.Caution,
                ActionLabel = "Inspect Display",
                TargetPageTag = "hardware"
            });
        }

        // 2. Battery wear
        if (hp.Battery.IsPresent && hp.Battery.WearPercent is >= 25.0)
        {
            Findings.Add(new VerifiedFindingItem
            {
                Title = $"Battery capacity degradation ({hp.Battery.WearPercent:F1}% wear)",
                Detail = hp.Battery.HealthAssessment,
                StatusText = "Attention",
                StatusVariant = StatusBadgeVariant.Attention,
                ActionLabel = "Open Power & Battery",
                TargetPageTag = "power"
            });
        }

        // 3. Low free space drives
        if (_state.StorageScanResult is not null)
        {
            foreach (DriveUsageInfo drive in _state.StorageScanResult.Drives.Where(d => d.LowSpaceWarning))
            {
                Findings.Add(new VerifiedFindingItem
                {
                    Title = $"Low free disk space on {drive.RootPath} ({drive.VolumeLabel})",
                    Detail = $"Only {UiHelpers.FormatBytes(drive.FreeBytes)} free ({drive.UsedPercent:F1}% used). SSDs perform best with at least 15–20% free headroom.",
                    StatusText = "Low Space",
                    StatusVariant = StatusBadgeVariant.Attention,
                    ActionLabel = "Inspect Storage",
                    TargetPageTag = "storage"
                });
            }

            if (_state.StorageScanResult.TotalReclaimableBytes >= 25L * 1024 * 1024)
            {
                Findings.Add(new VerifiedFindingItem
                {
                    Title = $"{UiHelpers.FormatBytes(_state.StorageScanResult.TotalReclaimableBytes)} in allowlisted temporary caches",
                    Detail = "Reviewed across Temp, Thumbnail Cache, DirectX Shader Cache, and Crash Dumps. Personal folders are never touched.",
                    StatusText = "Reviewable",
                    StatusVariant = StatusBadgeVariant.Neutral,
                    ActionLabel = "Review Cleanup",
                    TargetPageTag = "storage"
                });
            }
        }

        // 4. Power & Thermal recommendations
        if (_state.PowerBatterySnapshot is not null)
        {
            PowerBatterySnapshot pwr = _state.PowerBatterySnapshot;
            if (pwr.Thermal.IsThrottlingSuspected)
            {
                Findings.Add(new VerifiedFindingItem
                {
                    Title = "Processor frequency reduction or thermal throttling suspected",
                    Detail = $"Sampled max frequency: {pwr.Thermal.CpuMaxFrequencyPercent?.ToString("F1", CultureInfo.CurrentCulture) ?? "N/A"}%. Inspect ventilation, power adapter, and active power plan.",
                    StatusText = "Caution",
                    StatusVariant = StatusBadgeVariant.Caution,
                    ActionLabel = "Check Thermals",
                    TargetPageTag = "power"
                });
            }
            else if (pwr.IsLaptop && pwr.ActivePowerPlan is not null &&
                     (pwr.ActivePowerPlan.Name.Contains("High performance", StringComparison.OrdinalIgnoreCase) ||
                      pwr.ActivePowerPlan.Name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase)))
            {
                Findings.Add(new VerifiedFindingItem
                {
                    Title = $"Laptop is using '{pwr.ActivePowerPlan.Name}' power plan",
                    Detail = "High/Ultimate Performance raises idle clocks, fan noise, and battery drain on laptops. Balanced is recommended.",
                    StatusText = "Power Mismatch",
                    StatusVariant = StatusBadgeVariant.Caution,
                    ActionLabel = "Review Power Plans",
                    TargetPageTag = "power"
                });
            }
        }

        // 5. Pending Windows Update drivers or local inventory
        int wuUpdates = _state.Drivers.Count(d => d.VerificationStatus == DriverVerificationStatus.UpdateAvailableViaWindowsUpdate);
        if (wuUpdates > 0)
        {
            Findings.Add(new VerifiedFindingItem
            {
                Title = $"{wuUpdates} driver update(s) reported by Windows Update",
                Detail = "Review each driver individually with hardware ID verification and pre-install backup before making changes.",
                StatusText = "Updates Available",
                StatusVariant = StatusBadgeVariant.Caution,
                ActionLabel = "Inspect Drivers",
                TargetPageTag = "drivers"
            });
        }
        else if (_state.Drivers.Count > 0)
        {
            Findings.Add(new VerifiedFindingItem
            {
                Title = $"{_state.Drivers.Count} installed signed drivers inventoried locally",
                Detail = _state.HasCheckedWindowsUpdateForDrivers
                    ? "Checked against Windows Update catalog. Official vendor portals are mapped for OEM verification."
                    : "Local read-only scan complete. Opt-in Windows Update verification is available on the Drivers page.",
                StatusText = "Local Inventory",
                StatusVariant = StatusBadgeVariant.Verified,
                ActionLabel = "Open Drivers",
                TargetPageTag = "drivers"
            });
        }

        // 6. Vetted optimizations available
        int availableOpts = _state.OptimizationEvaluations.Count(e => e.IsApplicable && !e.IsAlreadyOptimized);
        int alreadyOpts = _state.OptimizationEvaluations.Count(e => e.IsApplicable && e.IsAlreadyOptimized);
        if (availableOpts > 0)
        {
            Findings.Add(new VerifiedFindingItem
            {
                Title = $"{availableOpts} vetted Windows optimization(s) available for review",
                Detail = $"{alreadyOpts} applicable setting(s) are already in the recommended state. Every change shows an exact preview and saves a rollback snapshot.",
                StatusText = "Available",
                StatusVariant = StatusBadgeVariant.Neutral,
                ActionLabel = "Review Performance",
                TargetPageTag = "performance"
            });
        }

        // 7. Startup apps summary
        int enabledStartup = _state.StartupEntries.Count(s => s.IsEnabled);
        if (enabledStartup > 0)
        {
            Findings.Add(new VerifiedFindingItem
            {
                Title = $"{enabledStartup} enabled startup application(s) detected",
                Detail = "Review HKCU, HKLM, and Startup folder entries using non-destructive Task Manager StartupApproved toggles.",
                StatusText = "Inspectable",
                StatusVariant = StatusBadgeVariant.Neutral,
                ActionLabel = "Review Startup",
                TargetPageTag = "startup"
            });
        }

        // 8. Hardware diagnostic notes (e.g., Windows 10 compatibility mode, single-channel RAM, unhealthy disk)
        foreach (string note in hp.DiagnosticNotes)
        {
            if (note.Contains("below its maximum supported", StringComparison.OrdinalIgnoreCase) ||
                note.Contains("degraded by", StringComparison.OrdinalIgnoreCase))
            {
                continue; // Already surfaced above
            }

            bool isWarning = note.Contains("Warning", StringComparison.OrdinalIgnoreCase) ||
                             note.Contains("Unhealthy", StringComparison.OrdinalIgnoreCase);

            Findings.Add(new VerifiedFindingItem
            {
                Title = isWarning ? "Storage health alert detected" : "System configuration note",
                Detail = note,
                StatusText = isWarning ? "Attention" : "Informational",
                StatusVariant = isWarning ? StatusBadgeVariant.Attention : StatusBadgeVariant.Neutral,
                ActionLabel = "View Hardware",
                TargetPageTag = "hardware"
            });
        }
    }

    private void RebuildSnapshotSummary()
    {
        LatestDeltas.Clear();
        IReadOnlyList<SystemSnapshot> snapshots = _state.SavedSnapshots;

        if (snapshots.Count >= 2)
        {
            SystemSnapshot after = snapshots[0];
            SystemSnapshot before = snapshots[1];
            BeforeAfterComparison cmp = _state.MeasurementService.Compare(before, after, _state.JournalEntries);

            SnapshotHeading = $"Latest Comparison: {before.Label} → {after.Label}";
            SnapshotSummary =
                $"Captured {UiHelpers.FormatTimestampLocal(before.CapturedAtUtc)} to {UiHelpers.FormatTimestampLocal(after.CapturedAtUtc)}. " +
                $"{cmp.ConfigurationChangesApplied.Count} configuration change(s) applied between snapshots.";
            SnapshotButtonText = "Open Full Comparison";

            foreach (MetricDelta delta in cmp.MeasuredDeltas.Take(4))
            {
                LatestDeltas.Add(delta);
            }
        }
        else if (snapshots.Count == 1)
        {
            SystemSnapshot snap = snapshots[0];
            SnapshotHeading = $"Baseline Captured: {snap.Label}";
            SnapshotSummary =
                $"Captured {UiHelpers.FormatTimestampLocal(snap.CapturedAtUtc)} — " +
                $"Idle CPU: {(snap.IdleCpuPercent is not null ? $"{snap.IdleCpuPercent:F1}%" : "N/A")}, " +
                $"RAM Used: {snap.MemoryUsedMb:N0} / {snap.MemoryTotalMb:N0} MB, " +
                $"Free C: {UiHelpers.FormatBytes(snap.SystemDriveFreeBytes)}, " +
                $"Processes: {snap.RunningProcessCount}.";
            SnapshotButtonText = "Capture After Snapshot";
        }
        else
        {
            SnapshotHeading = "No Before/After Snapshots Captured Yet";
            SnapshotSummary =
                "Capture a real point-in-time Windows baseline before applying optimizations or cleanup to inspect measured deltas honestly.";
            SnapshotButtonText = "Capture Baseline in Performance";
        }

        OnPropertyChanged(nameof(LatestDeltasVisibility));
    }

    [RelayCommand]
    private async Task RunReadOnlyScanAsync()
    {
        await _state.RunFullReadOnlyScanAsync();
        RefreshFromState();
        _state.AnnounceStatus(
            "Read-only scan complete",
            "Updated hardware, power, storage, startup, driver inventory, privacy, and optimization evaluations locally.",
            InfoBarSeverity.Success);
    }

    [RelayCommand]
    private void RelaunchElevated()
    {
        _state.TryRelaunchElevated("overview");
    }

    public void NavigateTo(string pageTag)
    {
        _state.RequestNavigation(pageTag);
    }
}
