namespace PcSteward.Core.Models;

public enum OptimizationCategory
{
    Startup = 0,
    Storage = 1,
    PowerAndBattery = 2,
    DisplayAndGpu = 3,
    Privacy = 4,
    BackgroundApps = 5
}

public enum OptimizationRisk
{
    Low = 0,
    Medium = 1
}

public enum ElevationRequirement
{
    StandardUser = 0,
    Administrator = 1
}

public enum TransactionActionType
{
    RegistryWrite = 0,
    StartupToggle = 1,
    PowerPlanSwitch = 2,
    TempCleanup = 3,
    DriverBackup = 4,
    DriverInstall = 5,
    PrivacyChange = 6
}

public enum TransactionStatus
{
    Applied = 0,
    RolledBack = 1,
    NonReversibleCompleted = 2,
    RollbackFailed = 3
}

public sealed record SettingChangePreview(
    string TargetKind,
    string Location,
    string KeyOrSetting,
    string CurrentValue,
    string ProposedValue,
    bool IsReversible);

public sealed record OptimizationDefinition(
    string Id,
    string Title,
    OptimizationCategory Category,
    string Summary,
    string WhyItHelps,
    string ExpectedBenefit,
    string RisksAndSideEffects,
    string SupportedWindowsVersions,
    string HardwareRequirements,
    string DocumentationUrl,
    OptimizationRisk Risk,
    ElevationRequirement ElevationRequired,
    bool IsReversible,
    string MeasurementHint);

public sealed record OptimizationEvaluation(
    OptimizationDefinition Definition,
    bool IsApplicable,
    string ApplicabilityReason,
    bool IsAlreadyOptimized,
    string CurrentStateSummary,
    IReadOnlyList<SettingChangePreview> Previews);

public sealed record RegistrySnapshot(
    string Hive,
    string SubKeyPath,
    string ValueName,
    bool ExistedBefore,
    string? OriginalValueKind,
    string? OriginalValueSerialized,
    string NewValueKind,
    string NewValueSerialized);

public sealed record StartupSnapshot(
    string Hive,
    string ApprovedSubKeyPath,
    string ValueName,
    bool ExistedInApprovedKey,
    string? OriginalApprovedBytesBase64,
    bool WasEnabledBefore);

public sealed record PowerPlanSnapshot(
    string OriginalSchemeGuid,
    string OriginalSchemeName,
    string NewSchemeGuid,
    string NewSchemeName);

public sealed record TransactionJournalEntry(
    string TransactionId,
    DateTimeOffset TimestampUtc,
    string OptimizationId,
    string Title,
    OptimizationCategory Category,
    TransactionActionType ActionType,
    TransactionStatus Status,
    bool IsReversible,
    bool ElevationUsed,
    string Description,
    IReadOnlyList<RegistrySnapshot> RegistrySnapshots,
    IReadOnlyList<StartupSnapshot> StartupSnapshots,
    PowerPlanSnapshot? PowerPlanSnapshot,
    DriverBackupRecord? DriverBackupRecord,
    long? CleanupBytesFreed,
    int? CleanupFilesRemoved,
    bool RestorePointAttempted,
    string? RestorePointMessage,
    DateTimeOffset? RolledBackAtUtc,
    string IntegritySha256);

public sealed record OptimizationApplyResult(
    bool Succeeded,
    bool RequiresElevation,
    string Message,
    TransactionJournalEntry? JournalEntry);

public sealed record RollbackResult(
    bool Succeeded,
    bool RequiresElevation,
    string Message,
    TransactionJournalEntry? UpdatedEntry);
