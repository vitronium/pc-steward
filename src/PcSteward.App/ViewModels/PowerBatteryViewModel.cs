using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.ViewModels;

public sealed class PowerPlanItemViewModel
{
    public PowerPlanInfo Plan { get; }

    public string Name => Plan.Name;
    public string Guid => Plan.Guid;
    public string Description => Plan.Description;
    public string CautionNote => Plan.CautionNote;
    public bool IsActive => Plan.IsActive;
    public bool CanSwitch => !Plan.IsActive;

    public string StatusText => Plan.IsActive
        ? "Active Plan"
        : Plan.IsRecommendedForLaptop
            ? "Recommended Default"
            : "Available";

    public StatusBadgeVariant StatusVariant => Plan.IsActive
        ? StatusBadgeVariant.Verified
        : Plan.IsRecommendedForLaptop
            ? StatusBadgeVariant.Neutral
            : StatusBadgeVariant.Caution;

    public string ButtonLabel => Plan.IsActive ? "Currently Active" : "Switch Plan...";

    public PowerPlanItemViewModel(PowerPlanInfo plan)
    {
        Plan = plan;
    }
}

public sealed partial class PowerBatteryViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasSnapshot;
    [ObservableProperty] private bool _isLaptop;
    [ObservableProperty] private bool _hasBattery;
    [ObservableProperty] private bool _isModernStandbyLikely;

    // Form Factor Header
    [ObservableProperty] private string _formFactorSummary = string.Empty;

    // Battery
    [ObservableProperty] private string _batteryName = string.Empty;
    [ObservableProperty] private double _chargePercentValue;
    [ObservableProperty] private string _chargePercentText = "N/A";
    [ObservableProperty] private string _acDcBadgeText = "AC Power";
    [ObservableProperty] private StatusBadgeVariant _acDcBadgeVariant = StatusBadgeVariant.Neutral;
    [ObservableProperty] private string _designCapacityText = "Not exposed";
    [ObservableProperty] private string _fullChargeCapacityText = "Not exposed";
    [ObservableProperty] private string _wearPercentText = "Not exposed";
    [ObservableProperty] private StatusBadgeVariant _wearBadgeVariant = StatusBadgeVariant.Neutral;
    [ObservableProperty] private string _cycleCountText = "Not exposed";
    [ObservableProperty] private string _batteryAssessment = string.Empty;

    // Thermal & Throttling
    [ObservableProperty] private string _thermalStatusText = "Normal";
    [ObservableProperty] private StatusBadgeVariant _thermalStatusVariant = StatusBadgeVariant.Verified;
    [ObservableProperty] private string _maxFreqPercentText = "Not exposed";
    [ObservableProperty] private string _cpuPerfPercentText = "Not exposed";
    [ObservableProperty] private string _acpiTempText = "Not exposed by firmware in user mode";
    [ObservableProperty] private string _sensorSourceDescription = string.Empty;
    [ObservableProperty] private string _honestLimitationNote = string.Empty;

    public Visibility ContentVisibility => HasSnapshot ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmptyVisibility => HasSnapshot ? Visibility.Collapsed : Visibility.Visible;
    public Visibility BatterySectionVisibility => HasBattery ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DesktopPowerNoticeVisibility => HasBattery ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ModernStandbyVisibility => IsModernStandbyLikely ? Visibility.Visible : Visibility.Collapsed;

    public ObservableCollection<string> Recommendations { get; } = [];
    public ObservableCollection<PowerPlanItemViewModel> PowerPlans { get; } = [];

    public PowerBatteryViewModel()
    {
        RefreshFromState();
    }

    partial void OnHasSnapshotChanged(bool value)
    {
        OnPropertyChanged(nameof(ContentVisibility));
        OnPropertyChanged(nameof(EmptyVisibility));
    }

    partial void OnHasBatteryChanged(bool value)
    {
        OnPropertyChanged(nameof(BatterySectionVisibility));
        OnPropertyChanged(nameof(DesktopPowerNoticeVisibility));
    }

    partial void OnIsModernStandbyLikelyChanged(bool value)
    {
        OnPropertyChanged(nameof(ModernStandbyVisibility));
    }

    public void RefreshFromState()
    {
        PowerBatterySnapshot? snap = _state.PowerBatterySnapshot;
        HasSnapshot = snap is not null;
        if (snap is null)
        {
            return;
        }

        IsLaptop = snap.IsLaptop;
        HasBattery = snap.Battery.IsPresent;
        IsModernStandbyLikely = snap.IsModernStandbyLikely;
        FormFactorSummary = snap.IsLaptop
            ? "Laptop / portable hardware profile detected — battery health and thermal efficiency guidance prioritized."
            : "Desktop / AC-powered workstation detected — power plan responsiveness and standard-API thermal telemetry shown.";

        // Battery
        BatteryName = snap.Battery.Name;
        ChargePercentValue = snap.Battery.EstimatedChargeRemainingPercent ?? 0;
        ChargePercentText = snap.Battery.EstimatedChargeRemainingPercent is not null
            ? $"{snap.Battery.EstimatedChargeRemainingPercent}%"
            : "Not reported";
        AcDcBadgeText = snap.Battery.IsOnAcPower ? "Plugged In (AC)" : "Running on Battery (DC)";
        AcDcBadgeVariant = snap.Battery.IsOnAcPower ? StatusBadgeVariant.Verified : StatusBadgeVariant.Caution;
        DesignCapacityText = snap.Battery.DesignCapacityMwh is not null ? $"{snap.Battery.DesignCapacityMwh:N0} mWh" : "Not exposed by firmware";
        FullChargeCapacityText = snap.Battery.FullChargedCapacityMwh is not null ? $"{snap.Battery.FullChargedCapacityMwh:N0} mWh" : "Not exposed by firmware";
        WearPercentText = snap.Battery.WearPercent is not null ? $"{snap.Battery.WearPercent:F1}% capacity wear" : "Not exposed by firmware";
        WearBadgeVariant = snap.Battery.WearPercent is >= 25.0
            ? StatusBadgeVariant.Attention
            : snap.Battery.WearPercent is >= 15.0
                ? StatusBadgeVariant.Caution
                : snap.Battery.WearPercent is not null
                    ? StatusBadgeVariant.Verified
                    : StatusBadgeVariant.Neutral;
        CycleCountText = snap.Battery.CycleCount is not null ? $"{snap.Battery.CycleCount:N0} cycles" : "Not reported by firmware";
        BatteryAssessment = snap.Battery.HealthAssessment;

        // Recommendations
        Recommendations.Clear();
        foreach (string rec in snap.Recommendations)
        {
            Recommendations.Add(rec);
        }

        // Power plans
        PowerPlans.Clear();
        foreach (PowerPlanInfo plan in snap.AvailablePlans)
        {
            PowerPlans.Add(new PowerPlanItemViewModel(plan));
        }

        // Thermal & throttling
        ThermalDiagnostic th = snap.Thermal;
        ThermalStatusText = th.IsThrottlingSuspected ? "Throttling Suspected" : "Normal Operating Range";
        ThermalStatusVariant = th.IsThrottlingSuspected ? StatusBadgeVariant.Attention : StatusBadgeVariant.Verified;
        MaxFreqPercentText = th.CpuMaxFrequencyPercent is not null ? $"{th.CpuMaxFrequencyPercent:F1}%" : "Not exposed";
        CpuPerfPercentText = th.CpuPerformancePercent is not null ? $"{th.CpuPerformancePercent:F1}%" : "Not exposed";
        AcpiTempText = th.AcpiTemperatureCelsius is not null ? $"{th.AcpiTemperatureCelsius:F1} °C" : "Not exposed by firmware in user mode";
        SensorSourceDescription = th.SensorSourceDescription;
        HonestLimitationNote = th.HonestLimitationNote;
    }

    [RelayCommand]
    private async Task RefreshPowerAsync()
    {
        IsBusy = true;
        try
        {
            await _state.RefreshPowerBatteryAsync();
            RefreshFromState();
            _state.AnnounceStatus("Power and thermal diagnostics refreshed", "Updated battery telemetry, power plans, and standard-API CPU frequency counters.", InfoBarSeverity.Informational);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SwitchPowerPlanAsync(PowerPlanItemViewModel target)
    {
        if (!target.CanSwitch)
        {
            return;
        }

        string activeName = _state.PowerBatterySnapshot?.ActivePowerPlan?.Name ?? "Current active plan";

        var preview = new ChangePreviewDialog(new ChangePreviewRequest(
            Title: $"Switch Windows Power Plan to '{target.Name}'",
            Summary: $"{target.Description}\n\nGuidance: {target.CautionNote}",
            RiskKind: IsLaptop && !target.Plan.IsRecommendedForLaptop ? RiskBadgeKind.MediumRisk : RiskBadgeKind.LowRisk,
            RequiresElevation: false,
            IsReversible: true,
            ReversalExplanation: "The previous active Windows power scheme GUID is saved in Optimization History so you can switch back with one click.",
            Changes:
            [
                new SettingChangePreview(
                    "Windows Power Scheme",
                    "powercfg.exe /setactive",
                    "Active Power Plan",
                    activeName,
                    $"{target.Name} ({target.Guid})",
                    IsReversible: true)
            ],
            ShowRestorePointOption: false,
            PrimaryButtonLabel: "Approve & Switch Plan"));

        if (await _state.ShowDialogAsync(preview) != ContentDialogResult.Primary)
        {
            return;
        }

        IsBusy = true;
        try
        {
            OptimizationApplyResult res = await _state.PowerBatteryService.SwitchPowerPlanAsync(
                target.Plan,
                userConfirmed: true);

            await _state.RefreshPowerBatteryAsync();
            RefreshFromState();

            if (res.Succeeded)
            {
                _state.AnnounceStatus("Power plan switched", res.Message, InfoBarSeverity.Success);
            }
            else if (res.RequiresElevation)
            {
                _state.AnnounceStatus("Elevation required", res.Message, InfoBarSeverity.Warning, showElevateAction: true);
            }
            else
            {
                _state.AnnounceStatus("Power plan switch failed", res.Message, InfoBarSeverity.Warning);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
