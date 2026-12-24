using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.ViewModels;

public sealed class OptimizationItemViewModel
{
    public OptimizationEvaluation Evaluation { get; }

    public string Id => Evaluation.Definition.Id;
    public string Title => Evaluation.Definition.Title;
    public string Summary => Evaluation.Definition.Summary;
    public string CategoryLabel => Evaluation.Definition.Category.ToString();
    public string WhyItHelps => Evaluation.Definition.WhyItHelps;
    public string ExpectedBenefit => Evaluation.Definition.ExpectedBenefit;
    public string RisksAndSideEffects => Evaluation.Definition.RisksAndSideEffects;
    public string SupportedWindowsVersions => Evaluation.Definition.SupportedWindowsVersions;
    public string HardwareRequirements => Evaluation.Definition.HardwareRequirements;
    public string MeasurementHint => Evaluation.Definition.MeasurementHint;
    public string DocumentationUrl => Evaluation.Definition.DocumentationUrl;
    public string ApplicabilityReason => Evaluation.ApplicabilityReason;
    public IReadOnlyList<SettingChangePreview> Previews => Evaluation.Previews;

    public string Glyph => Evaluation.Definition.Category switch
    {
        OptimizationCategory.Storage => "\uEDA2",
        OptimizationCategory.DisplayAndGpu => "\uE7F4",
        OptimizationCategory.PowerAndBattery => "\uE83F",
        OptimizationCategory.BackgroundApps => "\uE9D9",
        OptimizationCategory.Privacy => "\uE83D",
        _ => "\uE90F"
    };

    public string StatusText => !Evaluation.IsApplicable
        ? "Not Applicable"
        : Evaluation.IsAlreadyOptimized
            ? "Already Configured"
            : "Available to Review";

    public StatusBadgeVariant StatusVariant => !Evaluation.IsApplicable
        ? StatusBadgeVariant.Caution
        : Evaluation.IsAlreadyOptimized
            ? StatusBadgeVariant.Verified
            : StatusBadgeVariant.Neutral;

    public RiskBadgeKind RiskKind => Evaluation.Definition.Risk == OptimizationRisk.Medium
        ? RiskBadgeKind.MediumRisk
        : RiskBadgeKind.LowRisk;

    public bool RequiresAdmin => Evaluation.Definition.ElevationRequired == ElevationRequirement.Administrator;

    public bool CanApply => Evaluation.IsApplicable && !Evaluation.IsAlreadyOptimized;

    public string ActionButtonLabel => !Evaluation.IsApplicable
        ? "Not Applicable"
        : Evaluation.IsAlreadyOptimized
            ? "Configured"
            : "Review & Apply...";

    public string ReversalGuarantee => Evaluation.Definition.IsReversible
        ? "Reversible: Exact pre-change registry values are persisted in Optimization History before applying."
        : "Non-reversible operation.";

    public OptimizationItemViewModel(OptimizationEvaluation evaluation)
    {
        Evaluation = evaluation;
    }
}

public sealed class SnapshotChoiceItem
{
    public SystemSnapshot Snapshot { get; }
    public string DisplayLabel => $"{Snapshot.Label} ({UiHelpers.FormatTimestampLocal(Snapshot.CapturedAtUtc)})";

    public SnapshotChoiceItem(SystemSnapshot snapshot)
    {
        Snapshot = snapshot;
    }

    public override string ToString() => DisplayLabel;
}

public sealed class BackgroundProcessDisplayItem
{
    public BackgroundProcessInfo Process { get; }
    public string Name => Process.Name;
    public string Description => Process.Description;
    public string MemoryDisplay => $"{Process.WorkingSetMb:N1} MB";
    public string ThreadsDisplay => $"{Process.ThreadCount} threads (PID {Process.ProcessId})";
    public string Note => Process.Note;

    public string StatusText => Process.IsSystemCritical
        ? "Protected OS"
        : Process.WorkingSetMb >= 400
            ? "High Memory"
            : "Normal";

    public StatusBadgeVariant StatusVariant => Process.IsSystemCritical
        ? StatusBadgeVariant.Verified
        : Process.WorkingSetMb >= 400
            ? StatusBadgeVariant.Caution
            : StatusBadgeVariant.Neutral;

    public BackgroundProcessDisplayItem(BackgroundProcessInfo process)
    {
        Process = process;
    }
}

public sealed partial class PerformanceViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isCapturingSnapshot;
    [ObservableProperty] private bool _isSamplingProcesses;
    [ObservableProperty] private string _snapshotLabelInput = string.Empty;

    [ObservableProperty] private string _displayDiagnosticSummary = "Scanning display configuration...";
    [ObservableProperty] private StatusBadgeVariant _displayDiagnosticVariant = StatusBadgeVariant.Neutral;
    [ObservableProperty] private string _thermalDiagnosticSummary = "Scanning thermal & frequency telemetry...";
    [ObservableProperty] private StatusBadgeVariant _thermalDiagnosticVariant = StatusBadgeVariant.Neutral;

    [ObservableProperty] private SnapshotChoiceItem? _selectedBeforeSnapshot;
    [ObservableProperty] private SnapshotChoiceItem? _selectedAfterSnapshot;
    [ObservableProperty] private string _comparisonMethodology = string.Empty;
    [ObservableProperty] private string _comparisonHeader = "Select a Before and After snapshot to compare real measurements.";
    [ObservableProperty] private bool _hasComparison;

    public ObservableCollection<OptimizationItemViewModel> Optimizations { get; } = [];
    public ObservableCollection<SnapshotChoiceItem> SnapshotChoices { get; } = [];
    public ObservableCollection<string> ConfigurationChangesApplied { get; } = [];
    public ObservableCollection<MetricDelta> MeasuredDeltas { get; } = [];
    public ObservableCollection<BackgroundProcessDisplayItem> TopProcesses { get; } = [];

    public Visibility HasComparisonVisibility => HasComparison ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoComparisonVisibility => HasComparison ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HasConfigChangesVisibility => ConfigurationChangesApplied.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoConfigChangesVisibility => ConfigurationChangesApplied.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public PerformanceViewModel()
    {
        RefreshFromState();
    }

    partial void OnSelectedBeforeSnapshotChanged(SnapshotChoiceItem? value) => RecomputeComparison();
    partial void OnSelectedAfterSnapshotChanged(SnapshotChoiceItem? value) => RecomputeComparison();

    partial void OnHasComparisonChanged(bool value)
    {
        OnPropertyChanged(nameof(HasComparisonVisibility));
        OnPropertyChanged(nameof(NoComparisonVisibility));
    }

    public void RefreshFromState()
    {
        Optimizations.Clear();
        foreach (OptimizationEvaluation eval in _state.OptimizationEvaluations)
        {
            Optimizations.Add(new OptimizationItemViewModel(eval));
        }

        // Display & Thermal quick diagnostic strip
        HardwareProfile? hp = _state.HardwareProfile;
        if (hp is not null)
        {
            List<DisplayInfo> belowMax = hp.Displays.Where(d => d.IsRunningBelowMaxRefreshRate).ToList();
            if (belowMax.Count > 0)
            {
                DisplayInfo d = belowMax[0];
                DisplayDiagnosticSummary = $"Display '{d.FriendlyName}' at {d.CurrentRefreshRateHz} Hz (supports {d.MaxSupportedRefreshRateHz} Hz).";
                DisplayDiagnosticVariant = StatusBadgeVariant.Caution;
            }
            else if (hp.Displays.Count > 0)
            {
                DisplayInfo primary = hp.Displays.FirstOrDefault(d => d.IsPrimary) ?? hp.Displays[0];
                DisplayDiagnosticSummary = $"Primary display running at {primary.CurrentRefreshRateHz} Hz (max {primary.MaxSupportedRefreshRateHz} Hz).";
                DisplayDiagnosticVariant = StatusBadgeVariant.Verified;
            }
            else
            {
                DisplayDiagnosticSummary = "No active displays enumerated.";
                DisplayDiagnosticVariant = StatusBadgeVariant.Neutral;
            }
        }

        PowerBatterySnapshot? pwr = _state.PowerBatterySnapshot;
        if (pwr is not null)
        {
            string tempPart = pwr.Thermal.AcpiTemperatureCelsius is not null
                ? $"ACPI {pwr.Thermal.AcpiTemperatureCelsius:F1} °C"
                : "ACPI temp not exposed";
            string freqPart = pwr.Thermal.CpuMaxFrequencyPercent is not null
                ? $"{pwr.Thermal.CpuMaxFrequencyPercent:F0}% max freq"
                : "Freq N/A";
            ThermalDiagnosticSummary = pwr.Thermal.IsThrottlingSuspected
                ? $"Throttling suspected ({freqPart}, {tempPart}) — check Power & Battery."
                : $"Normal standard-API counters ({freqPart}, {tempPart}).";
            ThermalDiagnosticVariant = pwr.Thermal.IsThrottlingSuspected
                ? StatusBadgeVariant.Attention
                : StatusBadgeVariant.Verified;
        }

        // Rebuild snapshot dropdowns while preserving selection if possible
        string? prevBeforeId = SelectedBeforeSnapshot?.Snapshot.SnapshotId;
        string? prevAfterId = SelectedAfterSnapshot?.Snapshot.SnapshotId;

        SnapshotChoices.Clear();
        foreach (SystemSnapshot snap in _state.SavedSnapshots)
        {
            SnapshotChoices.Add(new SnapshotChoiceItem(snap));
        }

        if (SnapshotChoices.Count >= 2)
        {
            SelectedAfterSnapshot = SnapshotChoices.FirstOrDefault(s => s.Snapshot.SnapshotId == prevAfterId) ?? SnapshotChoices[0];
            SelectedBeforeSnapshot = SnapshotChoices.FirstOrDefault(s => s.Snapshot.SnapshotId == prevBeforeId) ?? SnapshotChoices[1];
        }
        else if (SnapshotChoices.Count == 1)
        {
            SelectedBeforeSnapshot = SnapshotChoices[0];
            SelectedAfterSnapshot = null;
        }
        else
        {
            SelectedBeforeSnapshot = null;
            SelectedAfterSnapshot = null;
        }

        RecomputeComparison();
    }

    private void RecomputeComparison()
    {
        ConfigurationChangesApplied.Clear();
        MeasuredDeltas.Clear();

        if (SelectedBeforeSnapshot is null || SelectedAfterSnapshot is null)
        {
            HasComparison = false;
            ComparisonHeader = SnapshotChoices.Count == 1
                ? $"Baseline '{SnapshotChoices[0].Snapshot.Label}' captured. Apply changes (optional) and capture an After snapshot to compare."
                : "Capture a Before Baseline and After Snapshot to inspect real Windows deltas.";
            OnPropertyChanged(nameof(HasConfigChangesVisibility));
            OnPropertyChanged(nameof(NoConfigChangesVisibility));
            return;
        }

        BeforeAfterComparison cmp = _state.MeasurementService.Compare(
            SelectedBeforeSnapshot.Snapshot,
            SelectedAfterSnapshot.Snapshot,
            _state.JournalEntries);

        ComparisonHeader = $"Comparing '{cmp.Before.Label}' → '{cmp.After.Label}'";
        ComparisonMethodology = cmp.MethodologyNote;

        foreach (string change in cmp.ConfigurationChangesApplied)
        {
            ConfigurationChangesApplied.Add(change);
        }

        foreach (MetricDelta delta in cmp.MeasuredDeltas)
        {
            MeasuredDeltas.Add(delta);
        }

        HasComparison = true;
        OnPropertyChanged(nameof(HasConfigChangesVisibility));
        OnPropertyChanged(nameof(NoConfigChangesVisibility));
    }

    public async Task ReviewAndApplyOptimizationAsync(OptimizationItemViewModel item)
    {
        if (_state.HardwareProfile is null || !item.CanApply)
        {
            return;
        }

        var request = new ChangePreviewRequest(
            Title: $"Review & Apply: {item.Title}",
            Summary: $"{item.Summary}\n\nRisks & side effects: {item.RisksAndSideEffects}",
            RiskKind: item.RiskKind,
            RequiresElevation: item.RequiresAdmin,
            IsReversible: item.Evaluation.Definition.IsReversible,
            ReversalExplanation: item.ReversalGuarantee,
            Changes: item.Previews,
            AdditionalDisclosure: $"Supported OS: {item.SupportedWindowsVersions}\nHardware requirement: {item.HardwareRequirements}\nQualification: {item.ApplicabilityReason}",
            ShowRestorePointOption: item.RequiresAdmin && _state.IsElevated,
            CreateRestorePointDefault: _state.Settings.CreateRestorePointBeforeAdminChanges,
            PrimaryButtonLabel: item.RequiresAdmin && !_state.IsElevated ? "Requires Administrator" : "Approve & Apply",
            AllowApprove: !item.RequiresAdmin || _state.IsElevated);

        var dialog = new ChangePreviewDialog(request);
        ContentDialogResult result = await _state.ShowDialogAsync(dialog);
        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        IsBusy = true;
        try
        {
            OptimizationApplyResult applyResult = await _state.OptimizationEngine.ApplyAsync(
                item.Id,
                _state.HardwareProfile,
                userConfirmed: true,
                createRestorePointIfSupported: dialog.CreateRestorePointChecked);

            await _state.RefreshOptimizationsAsync();
            RefreshFromState();

            if (applyResult.Succeeded)
            {
                _state.AnnounceStatus("Optimization applied", applyResult.Message, InfoBarSeverity.Success);
            }
            else if (applyResult.RequiresElevation)
            {
                _state.AnnounceStatus("Administrator permission required", applyResult.Message, InfoBarSeverity.Warning, showElevateAction: true);
            }
            else
            {
                _state.AnnounceStatus("Optimization not applied", applyResult.Message, InfoBarSeverity.Warning);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CaptureBeforeBaselineAsync()
    {
        await CaptureSnapshotInternalAsync(string.IsNullOrWhiteSpace(SnapshotLabelInput) ? "Before Baseline" : SnapshotLabelInput.Trim(), selectAsBefore: true);
    }

    [RelayCommand]
    private async Task CaptureAfterSnapshotAsync()
    {
        await CaptureSnapshotInternalAsync(string.IsNullOrWhiteSpace(SnapshotLabelInput) ? "After Maintenance" : SnapshotLabelInput.Trim(), selectAsBefore: false);
    }

    private async Task CaptureSnapshotInternalAsync(string label, bool selectAsBefore)
    {
        if (_state.HardwareProfile is null || _state.PowerBatterySnapshot is null)
        {
            _state.AnnounceStatus("System scan required", "Wait for the initial read-only scan to complete before capturing a snapshot.", InfoBarSeverity.Warning);
            return;
        }

        IsCapturingSnapshot = true;
        try
        {
            // Refresh memory/hardware & power quickly so measurements are fresh
            HardwareProfile freshHw = await _state.HardwareScanner.ScanAsync();
            PowerBatterySnapshot freshPwr = await _state.PowerBatteryService.InspectPowerAndBatteryAsync(freshHw);
            SystemSnapshot captured = await _state.MeasurementService.CaptureSnapshotAsync(label, freshHw, freshPwr);

            await _state.RefreshJournalAndSnapshotsAsync();
            RefreshFromState();

            SnapshotChoiceItem? match = SnapshotChoices.FirstOrDefault(s => s.Snapshot.SnapshotId == captured.SnapshotId);
            if (match is not null)
            {
                if (selectAsBefore)
                {
                    SelectedBeforeSnapshot = match;
                }
                else
                {
                    SelectedAfterSnapshot = match;
                    if (SelectedBeforeSnapshot is null && SnapshotChoices.Count >= 2)
                    {
                        SelectedBeforeSnapshot = SnapshotChoices.FirstOrDefault(s => s.Snapshot.SnapshotId != captured.SnapshotId);
                    }
                }
            }

            SnapshotLabelInput = string.Empty;
            _state.AnnounceStatus(
                "Measurement snapshot saved",
                $"Captured '{captured.Label}' (Idle CPU: {(captured.IdleCpuPercent is not null ? $"{captured.IdleCpuPercent:F1}%" : "N/A")}, RAM used: {captured.MemoryUsedMb:N0} MB, Processes: {captured.RunningProcessCount}).",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            _state.AnnounceStatus("Snapshot capture failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            IsCapturingSnapshot = false;
        }
    }

    [RelayCommand]
    public async Task RefreshTopProcessesAsync()
    {
        IsSamplingProcesses = true;
        try
        {
            IReadOnlyList<BackgroundProcessInfo> sampled = await _state.StartupManager.SampleBackgroundProcessesAsync(maxCount: 20);
            TopProcesses.Clear();
            foreach (BackgroundProcessInfo p in sampled)
            {
                TopProcesses.Add(new BackgroundProcessDisplayItem(p));
            }
        }
        catch (Exception ex)
        {
            _state.AnnounceStatus("Process sample failed", ex.Message, InfoBarSeverity.Warning);
        }
        finally
        {
            IsSamplingProcesses = false;
        }
    }

    public void OpenDocumentation(string url)
    {
        if (!UiHelpers.TryOpenVerifiedOfficialUrl(url, out string err))
        {
            _state.AnnounceStatus("Blocked external link", err, InfoBarSeverity.Warning);
        }
        else if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            _state.NetworkAuditLog.Record(
                uri.Host,
                "User opened official Microsoft documentation link from Performance",
                userInitiated: true,
                outcome: "Opened in default browser");
        }
    }
}
