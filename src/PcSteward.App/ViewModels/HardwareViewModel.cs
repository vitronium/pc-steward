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

public sealed record GpuDisplayItem(
    string Name,
    string Vendor,
    string DedicatedVramDisplay,
    string ClassificationLabel,
    StatusBadgeVariant ClassificationVariant,
    string DriverDisplay,
    string HagsStatus,
    string Status);

public sealed record MemoryModuleDisplayItem(
    string LocationLabel,
    string SpecSummary,
    string Manufacturer);

public sealed record StorageDeviceDisplayItem(
    string FriendlyName,
    string Model,
    string InterfaceSummary,
    string SizeDisplay,
    string HealthStatus,
    StatusBadgeVariant HealthVariant,
    string TelemetrySummary);

public sealed record NetworkAdapterDisplayItem(
    string Name,
    string Manufacturer,
    string AdapterType,
    string ConnectionStatus,
    StatusBadgeVariant ConnectionVariant,
    string LinkSpeedDisplay);

public sealed record DisplaySpecItem(
    string FriendlyName,
    string ResolutionSummary,
    string RefreshRateSummary,
    bool IsBelowMaxHz,
    string RefreshBadgeText,
    StatusBadgeVariant RefreshBadgeVariant,
    string PrimaryNote);

public sealed partial class HardwareViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasProfile;

    // OS
    [ObservableProperty] private string _osCaption = string.Empty;
    [ObservableProperty] private string _osVersionDetail = string.Empty;
    [ObservableProperty] private string _osCompatStatus = string.Empty;
    [ObservableProperty] private string _osCompatBadgeText = string.Empty;
    [ObservableProperty] private StatusBadgeVariant _osCompatVariant = StatusBadgeVariant.Verified;
    [ObservableProperty] private string _osCompatNotes = string.Empty;
    [ObservableProperty] private string _osLastBoot = string.Empty;

    // CPU
    [ObservableProperty] private string _cpuName = string.Empty;
    [ObservableProperty] private string _cpuManufacturer = string.Empty;
    [ObservableProperty] private string _cpuTopology = string.Empty;
    [ObservableProperty] private string _cpuClockSummary = string.Empty;
    [ObservableProperty] private string _cpuArchitecture = string.Empty;

    // Memory
    [ObservableProperty] private string _memTotalAndAvailable = string.Empty;
    [ObservableProperty] private string _memSlotsSummary = string.Empty;
    [ObservableProperty] private string _memChannelEstimate = string.Empty;

    // Motherboard & BIOS
    [ObservableProperty] private string _sysMfgAndModel = string.Empty;
    [ObservableProperty] private string _formFactor = string.Empty;
    [ObservableProperty] private string _boardSummary = string.Empty;
    [ObservableProperty] private string _biosSummary = string.Empty;

    // Battery
    [ObservableProperty] private string _batteryPresence = string.Empty;
    [ObservableProperty] private StatusBadgeVariant _batteryVariant = StatusBadgeVariant.Neutral;
    [ObservableProperty] private string _batteryChargeAndPower = string.Empty;
    [ObservableProperty] private string _batteryCapacitySummary = string.Empty;
    [ObservableProperty] private string _batteryWearAndCycles = string.Empty;
    [ObservableProperty] private string _batteryAssessment = string.Empty;
    [ObservableProperty] private bool _hasBattery;

    public Visibility ContentVisibility => HasProfile ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmptyVisibility => HasProfile ? Visibility.Collapsed : Visibility.Visible;
    public Visibility BatteryDetailVisibility => HasBattery ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MemoryModulesVisibility => MemoryModules.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public ObservableCollection<GpuDisplayItem> Gpus { get; } = [];
    public ObservableCollection<MemoryModuleDisplayItem> MemoryModules { get; } = [];
    public ObservableCollection<StorageDeviceDisplayItem> StorageDevices { get; } = [];
    public ObservableCollection<NetworkAdapterDisplayItem> NetworkAdapters { get; } = [];
    public ObservableCollection<DisplaySpecItem> Displays { get; } = [];

    public HardwareViewModel()
    {
        RefreshFromState();
    }

    partial void OnHasProfileChanged(bool value)
    {
        OnPropertyChanged(nameof(ContentVisibility));
        OnPropertyChanged(nameof(EmptyVisibility));
    }

    partial void OnHasBatteryChanged(bool value)
    {
        OnPropertyChanged(nameof(BatteryDetailVisibility));
    }

    public void RefreshFromState()
    {
        IsLoading = _state.IsScanning;
        HardwareProfile? hp = _state.HardwareProfile;
        HasProfile = hp is not null;
        if (hp is null)
        {
            return;
        }

        // OS
        OsCaption = hp.OperatingSystem.Caption;
        OsVersionDetail = $"Version {hp.OperatingSystem.DisplayVersion} (Build {hp.OperatingSystem.BuildNumber}, {hp.OperatingSystem.Version}, {hp.OperatingSystem.Architecture})";
        OsCompatStatus = hp.OperatingSystem.CompatibilityStatus;
        OsCompatBadgeText = hp.OperatingSystem.IsWindows11
            ? "Windows 11 Native"
            : hp.OperatingSystem.BuildNumber >= 19041
                ? "Win 10 Assessed"
                : "Older Win 10 Build";
        OsCompatVariant = hp.OperatingSystem.IsWindows11
            ? StatusBadgeVariant.Verified
            : hp.OperatingSystem.BuildNumber >= 19041
                ? StatusBadgeVariant.Neutral
                : StatusBadgeVariant.Caution;
        OsCompatNotes = hp.OperatingSystem.CompatibilityNotes;
        OsLastBoot = hp.OperatingSystem.LastBootUpTimeUtc is not null
            ? UiHelpers.FormatTimestampLocal(hp.OperatingSystem.LastBootUpTimeUtc.Value)
            : "Not reported";

        // CPU
        CpuName = hp.Cpu.Name;
        CpuManufacturer = hp.Cpu.Manufacturer;
        CpuTopology = $"{hp.Cpu.PhysicalCores} physical cores / {hp.Cpu.LogicalProcessors} logical processors";
        CpuClockSummary = hp.Cpu.MaxClockSpeedMHz > 0
            ? $"Max rated {hp.Cpu.MaxClockSpeedMHz:N0} MHz (current sample {hp.Cpu.CurrentClockSpeedMHz:N0} MHz)"
            : "Clock frequency not exposed by firmware";
        CpuArchitecture = hp.Cpu.Architecture;

        // GPUs
        Gpus.Clear();
        foreach (GpuInfo gpu in hp.Gpus)
        {
            Gpus.Add(new GpuDisplayItem(
                gpu.Name,
                gpu.AdapterCompatibility,
                UiHelpers.FormatVram(gpu.AdapterRamBytes),
                gpu.IsLikelyIntegrated ? "Integrated Graphics" : "Discrete GPU",
                gpu.IsLikelyIntegrated ? StatusBadgeVariant.Neutral : StatusBadgeVariant.Verified,
                $"{gpu.DriverVersion} ({UiHelpers.FormatDateShort(gpu.DriverDate)})",
                gpu.HardwareAcceleratedSchedulingStatus,
                gpu.Status));
        }

        // Memory
        MemTotalAndAvailable = $"{UiHelpers.FormatBytes(hp.Memory.TotalPhysicalBytes)} installed ({UiHelpers.FormatBytes(hp.Memory.AvailablePhysicalBytes)} currently available)";
        MemSlotsSummary = hp.Memory.TotalSlots is not null
            ? $"{hp.Memory.SlotsUsed} of {hp.Memory.TotalSlots} physical slots populated"
            : $"{hp.Memory.SlotsUsed} module(s) reported by SMBIOS";
        MemChannelEstimate = hp.Memory.ChannelConfigurationEstimate;

        MemoryModules.Clear();
        foreach (MemoryModuleInfo m in hp.Memory.Modules)
        {
            string speedPart = m.ConfiguredClockSpeedMHz > 0 ? $"{m.ConfiguredClockSpeedMHz} MT/s" : "Speed unreported";
            MemoryModules.Add(new MemoryModuleDisplayItem(
                $"{m.BankLabel} / {m.DeviceLocator}",
                $"{UiHelpers.FormatBytes(m.CapacityBytes)}  •  {m.MemoryTypeLabel}  •  {speedPart}  •  {m.FormFactorLabel}",
                m.Manufacturer));
        }
        OnPropertyChanged(nameof(MemoryModulesVisibility));

        // Motherboard & BIOS
        SysMfgAndModel = $"{hp.Motherboard.SystemManufacturer} — {hp.Motherboard.SystemModel}";
        FormFactor = hp.FormFactor.ToString();
        BoardSummary = $"{hp.Motherboard.BoardManufacturer} {hp.Motherboard.BoardProduct}".Trim();
        BiosSummary = $"Version {hp.Motherboard.BiosVersion} (Released {hp.Motherboard.BiosReleaseDate})";

        // Storage Devices
        StorageDevices.Clear();
        foreach (StorageDeviceInfo s in hp.StorageDevices)
        {
            StatusBadgeVariant variant = s.HealthStatus.Equals("Healthy", StringComparison.OrdinalIgnoreCase) ||
                                         s.HealthStatus.Equals("OK", StringComparison.OrdinalIgnoreCase)
                ? StatusBadgeVariant.Verified
                : s.HealthStatus.Equals("Warning", StringComparison.OrdinalIgnoreCase)
                    ? StatusBadgeVariant.Caution
                    : s.HealthStatus.Equals("Unhealthy", StringComparison.OrdinalIgnoreCase)
                        ? StatusBadgeVariant.Attention
                        : StatusBadgeVariant.Neutral;

            var extras = new List<string>
            {
                s.SupportsTrim ? "TRIM supported (SSD/NVMe)" : "Standard disk maintenance"
            };
            if (s.WearPercentage is not null)
            {
                extras.Add($"Reported wear: {s.WearPercentage}%");
            }
            if (s.TemperatureCelsius is not null)
            {
                extras.Add($"Temperature: {s.TemperatureCelsius} °C");
            }

            StorageDevices.Add(new StorageDeviceDisplayItem(
                s.FriendlyName,
                s.Model,
                $"{s.MediaType} over {s.BusType}",
                UiHelpers.FormatBytes(s.SizeBytes),
                s.HealthStatus,
                variant,
                string.Join("  •  ", extras)));
        }

        // Network Adapters
        NetworkAdapters.Clear();
        foreach (NetworkAdapterInfo n in hp.NetworkAdapters)
        {
            StatusBadgeVariant variant = n.ConnectionStatus.Equals("Connected", StringComparison.OrdinalIgnoreCase)
                ? StatusBadgeVariant.Verified
                : StatusBadgeVariant.Neutral;

            NetworkAdapters.Add(new NetworkAdapterDisplayItem(
                n.Name,
                n.Manufacturer,
                $"{(n.IsWireless ? "Wireless" : "Wired")} ({n.AdapterType})",
                n.ConnectionStatus,
                variant,
                UiHelpers.FormatLinkSpeed(n.LinkSpeedBitsPerSecond)));
        }

        // Displays
        Displays.Clear();
        foreach (DisplayInfo d in hp.Displays)
        {
            Displays.Add(new DisplaySpecItem(
                d.FriendlyName,
                $"{d.CurrentWidth} × {d.CurrentHeight} ({d.BitsPerPixel}-bit) — {d.DeviceName}",
                d.IsRunningBelowMaxRefreshRate
                    ? $"Running at {d.CurrentRefreshRateHz} Hz (supports up to {d.MaxSupportedRefreshRateHz} Hz at current resolution)"
                    : $"{d.CurrentRefreshRateHz} Hz (maximum supported: {d.MaxSupportedRefreshRateHz} Hz)",
                d.IsRunningBelowMaxRefreshRate,
                d.IsRunningBelowMaxRefreshRate ? $"Below Max ({d.CurrentRefreshRateHz} vs {d.MaxSupportedRefreshRateHz} Hz)" : $"Optimal ({d.CurrentRefreshRateHz} Hz)",
                d.IsRunningBelowMaxRefreshRate ? StatusBadgeVariant.Caution : StatusBadgeVariant.Verified,
                d.IsPrimary ? "Primary display" : "Secondary display"));
        }

        // Battery
        HasBattery = hp.Battery.IsPresent;
        if (hp.Battery.IsPresent)
        {
            BatteryPresence = $"{hp.Battery.Name} ({hp.Battery.Status})";
            BatteryVariant = hp.Battery.WearPercent is >= 25.0
                ? StatusBadgeVariant.Attention
                : hp.Battery.WearPercent is >= 15.0
                    ? StatusBadgeVariant.Caution
                    : StatusBadgeVariant.Verified;
            BatteryChargeAndPower = $"{(hp.Battery.EstimatedChargeRemainingPercent is not null ? $"{hp.Battery.EstimatedChargeRemainingPercent}%" : "Unknown charge")} — {(hp.Battery.IsOnAcPower ? "Plugged in (AC)" : "On battery (DC)")}";
            BatteryCapacitySummary = hp.Battery.DesignCapacityMwh is not null && hp.Battery.FullChargedCapacityMwh is not null
                ? $"Full-charge {hp.Battery.FullChargedCapacityMwh:N0} mWh / Design {hp.Battery.DesignCapacityMwh:N0} mWh"
                : "Detailed mWh capacity telemetry not exposed by firmware";
            BatteryWearAndCycles =
                $"Wear: {(hp.Battery.WearPercent is not null ? $"{hp.Battery.WearPercent:F1}%" : "N/A")}  •  " +
                $"Charge cycles: {(hp.Battery.CycleCount is not null ? hp.Battery.CycleCount.Value.ToString("N0", CultureInfo.CurrentCulture) : "Not reported")}";
            BatteryAssessment = hp.Battery.HealthAssessment;
        }
        else
        {
            BatteryPresence = hp.Battery.Name;
            BatteryVariant = StatusBadgeVariant.Neutral;
            BatteryAssessment = hp.Battery.HealthAssessment;
        }
    }

    [RelayCommand]
    private async Task RescanHardwareAsync()
    {
        await _state.RunFullReadOnlyScanAsync();
        RefreshFromState();
        _state.AnnounceStatus("Hardware scan refreshed", "Local hardware inventory updated without collecting persistent identifiers.", InfoBarSeverity.Success);
    }
}
