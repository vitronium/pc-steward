namespace PcSteward.Core.Models;

public enum DriverVerificationStatus
{
    LocalInventoryOnly = 0,
    UpToDateViaWindowsUpdate = 1,
    UpdateAvailableViaWindowsUpdate = 2,
    VerifyAtOfficialOemPortal = 3,
    NoVerifiedSourceAvailable = 4
}

public enum DriverCompatibilityStatus
{
    Compatible = 0,
    VerifyModelAndOsBuild = 1,
    FirmwareExcludedByPolicy = 2,
    Unknown = 3
}

public enum DriverRiskLevel
{
    Low = 0,
    Medium = 1,
    High = 2,
    BlockedFirmware = 3
}

public sealed record VendorPortalInfo(
    string VendorName,
    string PortalUrl,
    string SupportScope,
    string VerificationNote,
    IReadOnlyList<string> PciVendorIds,
    IReadOnlyList<string> SystemManufacturerKeywords);

public sealed record InstalledDriverInfo(
    string DeviceId,
    string DeviceName,
    string DeviceClass,
    string Manufacturer,
    string DriverProvider,
    string InstalledVersion,
    DateTime? DriverDate,
    bool IsMicrosoftInboxTimestamp,
    string InfName,
    IReadOnlyList<string> HardwareIds,
    bool IsSigned,
    string Signer,
    bool IsFirmwareClass,
    string? RecommendedVersion,
    string ReleaseSummary,
    string VerifiedSourceName,
    string? VerifiedSourceUrl,
    DriverVerificationStatus VerificationStatus,
    DriverCompatibilityStatus CompatibilityStatus,
    DriverRiskLevel InstallationRisk,
    bool RebootRequired,
    string StatusExplanation);

public sealed record DriverSignatureCheckResult(
    string FilePath,
    bool IsValidSignature,
    string SignerSubject,
    string Issuer,
    string Sha256Hash,
    string StatusMessage,
    bool IsTrustedForInstall);

public sealed record DriverBackupRecord(
    string BackupId,
    DateTimeOffset CreatedAtUtc,
    string DeviceName,
    string InfName,
    string DriverVersion,
    string BackupDirectory,
    string? ExportedInfPath,
    bool Success,
    string Message);

public sealed record DriverUpdateResult(
    bool Succeeded,
    bool RequiresElevation,
    bool RequiresReboot,
    string Message,
    DriverSignatureCheckResult? SignatureCheck,
    DriverBackupRecord? BackupRecord);
