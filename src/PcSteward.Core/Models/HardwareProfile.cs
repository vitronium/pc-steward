namespace PcSteward.Core.Models;

public enum DeviceFormFactor
{
    Unknown = 0,
    Desktop = 1,
    Laptop = 2,
    Tablet = 3,
    Workstation = 4
}

public sealed record OperatingSystemInfo(
    string Caption,
    string Version,
    int BuildNumber,
    string DisplayVersion,
    string Architecture,
    bool IsWindows11,
    string CompatibilityStatus,
    string CompatibilityNotes,
    DateTimeOffset? LastBootUpTimeUtc);

public sealed record CpuInfo(
    string Name,
    string Manufacturer,
    int PhysicalCores,
    int LogicalProcessors,
    int MaxClockSpeedMHz,
    int CurrentClockSpeedMHz,
    string Architecture);

public sealed record GpuInfo(
    string Name,
    string AdapterCompatibility,
    string DriverVersion,
    DateTime? DriverDate,
    long AdapterRamBytes,
    string Status,
    bool IsLikelyIntegrated,
    string HardwareAcceleratedSchedulingStatus);

public sealed record MemoryModuleInfo(
    string BankLabel,
    string DeviceLocator,
    long CapacityBytes,
    int ConfiguredClockSpeedMHz,
    string MemoryTypeLabel,
    string FormFactorLabel,
    string Manufacturer);

public sealed record MemorySummary(
    long TotalPhysicalBytes,
    long AvailablePhysicalBytes,
    int SlotsUsed,
    int? TotalSlots,
    string ChannelConfigurationEstimate,
    IReadOnlyList<MemoryModuleInfo> Modules);

public sealed record MotherboardInfo(
    string SystemManufacturer,
    string SystemModel,
    string BoardManufacturer,
    string BoardProduct,
    string BiosVersion,
    string BiosReleaseDate);

public sealed record StorageDeviceInfo(
    string FriendlyName,
    string Model,
    string MediaType,
    string BusType,
    long SizeBytes,
    string HealthStatus,
    int? WearPercentage,
    int? TemperatureCelsius,
    string OperationalStatus,
    bool SupportsTrim);

public sealed record NetworkAdapterInfo(
    string Name,
    string Manufacturer,
    string AdapterType,
    long? LinkSpeedBitsPerSecond,
    string ConnectionStatus,
    bool IsWireless,
    bool IsPhysical);

public sealed record DisplayInfo(
    string DeviceName,
    string FriendlyName,
    int CurrentWidth,
    int CurrentHeight,
    int CurrentRefreshRateHz,
    int MaxSupportedRefreshRateHz,
    bool IsPrimary,
    int BitsPerPixel)
{
    public bool IsRunningBelowMaxRefreshRate =>
        MaxSupportedRefreshRateHz > 0 &&
        CurrentRefreshRateHz > 0 &&
        MaxSupportedRefreshRateHz - CurrentRefreshRateHz >= 5;
}

public sealed record BatteryInfo(
    bool IsPresent,
    string Name,
    string Status,
    int? EstimatedChargeRemainingPercent,
    bool IsOnAcPower,
    uint? DesignCapacityMwh,
    uint? FullChargedCapacityMwh,
    double? WearPercent,
    uint? CycleCount,
    string HealthAssessment);

/// <summary>
/// Read-only local hardware profile. By design, serial numbers, SMBIOS UUIDs,
/// processor IDs, and MAC addresses are never queried or stored.
/// </summary>
public sealed record HardwareProfile(
    DateTimeOffset ScannedAtUtc,
    DeviceFormFactor FormFactor,
    OperatingSystemInfo OperatingSystem,
    CpuInfo Cpu,
    IReadOnlyList<GpuInfo> Gpus,
    MemorySummary Memory,
    MotherboardInfo Motherboard,
    IReadOnlyList<StorageDeviceInfo> StorageDevices,
    IReadOnlyList<NetworkAdapterInfo> NetworkAdapters,
    IReadOnlyList<DisplayInfo> Displays,
    BatteryInfo Battery,
    IReadOnlyList<string> DiagnosticNotes);
