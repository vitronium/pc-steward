namespace PcSteward.Core.Models;

public sealed record StartupEntry(
    string Id,
    string Name,
    string Command,
    string LocationLabel,
    string Scope,
    bool IsEnabled,
    string Publisher,
    bool IsMicrosoftComponent,
    string AssessmentNote,
    bool RequiresElevationToToggle,
    string RegistryHive,
    string ApprovedSubKeyPath,
    string ValueName,
    bool IsScheduledTask);

public sealed record BackgroundProcessInfo(
    int ProcessId,
    string Name,
    string Description,
    double WorkingSetMb,
    int ThreadCount,
    bool IsSystemCritical,
    string Note);

public sealed record DriveUsageInfo(
    string RootPath,
    string VolumeLabel,
    string FileSystem,
    long TotalBytes,
    long FreeBytes,
    long UsedBytes,
    double UsedPercent,
    bool IsSystemDrive,
    string MediaTypeHint,
    bool LowSpaceWarning);

public sealed record CleanupCategory(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> TargetPaths,
    int FileCount,
    long TotalBytes,
    bool RequiresElevation,
    bool IsSelectedByDefault,
    string SafetyNote,
    int SkippedInaccessibleCount);

public sealed record CleanupScanResult(
    DateTimeOffset ScannedAtUtc,
    IReadOnlyList<DriveUsageInfo> Drives,
    IReadOnlyList<CleanupCategory> Categories,
    long TotalReclaimableBytes);

public sealed record CleanupExecutionResult(
    int FilesDeleted,
    int FilesSkippedLocked,
    int FilesSkippedByPolicy,
    long BytesFreed,
    IReadOnlyList<string> Warnings,
    TransactionJournalEntry? JournalEntry);

public sealed record PowerPlanInfo(
    string Guid,
    string Name,
    bool IsActive,
    string Description,
    bool IsRecommendedForLaptop,
    string CautionNote);

public sealed record ThermalDiagnostic(
    double? CpuMaxFrequencyPercent,
    double? CpuPerformancePercent,
    double? AcpiTemperatureCelsius,
    bool IsThrottlingSuspected,
    string SensorSourceDescription,
    string HonestLimitationNote);

public sealed record PowerBatterySnapshot(
    bool IsLaptop,
    BatteryInfo Battery,
    PowerPlanInfo? ActivePowerPlan,
    IReadOnlyList<PowerPlanInfo> AvailablePlans,
    bool IsModernStandbyLikely,
    ThermalDiagnostic Thermal,
    IReadOnlyList<string> Recommendations);

public sealed record PrivacySettingItem(
    string Id,
    string Title,
    string Category,
    string Description,
    string RegistryPreview,
    bool IsPrivacyPreservingEnabled,
    string CurrentValueDisplay,
    string RecommendedValueDisplay,
    string RiskNote,
    string DocumentationUrl,
    bool RequiresElevation,
    string SupportedWindowsVersions);

public sealed record NetworkAuditEntry(
    DateTimeOffset TimestampUtc,
    string DestinationHost,
    string Purpose,
    bool UserInitiated,
    string Outcome);

public sealed record SystemSnapshot(
    string SnapshotId,
    string Label,
    DateTimeOffset CapturedAtUtc,
    double? LastBootDurationSeconds,
    double? IdleCpuPercent,
    double MemoryUsedMb,
    double MemoryTotalMb,
    long SystemDriveFreeBytes,
    int RunningProcessCount,
    double? BatteryWearPercent,
    string ActivePowerPlanName,
    double? CpuPerformancePercent,
    double? AcpiTemperatureCelsius,
    IReadOnlyList<string> AppliedTransactionIds);

public sealed record MetricDelta(
    string MetricName,
    string Unit,
    string BeforeDisplay,
    string AfterDisplay,
    string DeltaDisplay,
    string InterpretationNote,
    bool IsConfigurationFactOnly);

public sealed record BeforeAfterComparison(
    SystemSnapshot Before,
    SystemSnapshot After,
    IReadOnlyList<string> ConfigurationChangesApplied,
    IReadOnlyList<MetricDelta> MeasuredDeltas,
    string MethodologyNote);

public enum AppThemePreference
{
    System = 0,
    Light = 1,
    Dark = 2
}

public sealed class AppSettingsModel
{
    public AppThemePreference ThemePreference { get; set; } = AppThemePreference.System;
    public bool? ReducedMotionOverride { get; set; }
    public bool AllowExternalDriverLookups { get; set; }
    public bool CreateRestorePointBeforeAdminChanges { get; set; } = true;
    public string DriverBackupDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PcSteward",
        "DriverBackups");
}
