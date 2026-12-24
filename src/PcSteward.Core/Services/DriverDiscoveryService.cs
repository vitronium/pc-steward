using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using PcSteward.Core.Models;
using PcSteward.Core.Security;

namespace PcSteward.Core.Services;

public sealed record WindowsUpdateDriverCandidate(
    string Title,
    string DriverManufacturer,
    string DriverModel,
    string DriverHardwareId,
    string? DriverVersion,
    string Description,
    bool RebootRequired);

public interface IWindowsUpdateDriverQuery
{
    Task<IReadOnlyList<WindowsUpdateDriverCandidate>> QueryAvailableDriverUpdatesAsync(
        bool allowOnlineSearch,
        CancellationToken cancellationToken = default);
}

public sealed class ComWindowsUpdateDriverQuery : IWindowsUpdateDriverQuery
{
    private readonly INetworkAuditLog _networkAuditLog;

    public ComWindowsUpdateDriverQuery(INetworkAuditLog networkAuditLog)
    {
        _networkAuditLog = networkAuditLog;
    }

    public Task<IReadOnlyList<WindowsUpdateDriverCandidate>> QueryAvailableDriverUpdatesAsync(
        bool allowOnlineSearch,
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<WindowsUpdateDriverCandidate>>(() =>
        {
            var results = new List<WindowsUpdateDriverCandidate>();
            try
            {
                Type? sessionType = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (sessionType is null)
                {
                    return results;
                }

                dynamic? session = null;
                dynamic? searcher = null;
                dynamic? searchResult = null;
                try
                {
                    session = Activator.CreateInstance(sessionType)!;
                    searcher = session.CreateUpdateSearcher();
                    searcher.Online = allowOnlineSearch;

                    if (allowOnlineSearch)
                    {
                        _networkAuditLog.Record(
                            "windowsupdate.com (Windows Update Agent)",
                            "User-initiated read-only search for verified driver updates",
                            userInitiated: true,
                            outcome: "Dispatched via Windows Update Agent COM");
                    }

                    searchResult = searcher.Search("IsInstalled=0 and Type='Driver' and IsHidden=0");
                    int count = (int)searchResult.Updates.Count;

                    for (int i = 0; i < count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        dynamic upd = searchResult.Updates.Item(i);
                        try
                        {
                            string title = upd.Title?.ToString() ?? "Windows Update Driver";
                            string mfg = TryReadDynamicString(upd, "DriverManufacturer") ?? string.Empty;
                            string model = TryReadDynamicString(upd, "DriverModel") ?? title;
                            string hwid = TryReadDynamicString(upd, "DriverHardwareID") ?? string.Empty;
                            string desc = upd.Description?.ToString() ?? string.Empty;
                            bool reboot = false;
                            try
                            {
                                reboot = upd.InstallationBehavior?.RebootBehavior > 0;
                            }
                            catch
                            {
                            }

                            string? parsedVersion = ExtractVersionFromTitle(title);
                            results.Add(new WindowsUpdateDriverCandidate(title, mfg, model, hwid, parsedVersion, desc, reboot));
                        }
                        finally
                        {
                            ReleaseComQuietly(upd);
                        }
                    }
                }
                finally
                {
                    ReleaseComQuietly(searchResult);
                    ReleaseComQuietly(searcher);
                    ReleaseComQuietly(session);
                }
            }
            catch
            {
                if (allowOnlineSearch)
                {
                    _networkAuditLog.Record(
                        "windowsupdate.com (Windows Update Agent)",
                        "User-initiated read-only search for verified driver updates",
                        userInitiated: true,
                        outcome: "Unavailable or offline (returned empty result safely)");
                }
                // Offline, policy-managed WSUS, or COM unavailable — return empty honestly
            }

            return results;
        }, cancellationToken);
    }

    private static string? TryReadDynamicString(dynamic obj, string propertyName)
    {
        try
        {
            object? val = obj.GetType().InvokeMember(
                propertyName,
                System.Reflection.BindingFlags.GetProperty,
                null,
                obj,
                null);
            return val?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractVersionFromTitle(string title)
    {
        Match m = Regex.Match(title, @"\b\d+\.\d+\.\d+(\.\d+)?\b");
        return m.Success ? m.Value : null;
    }

    private static void ReleaseComQuietly(object? comObj)
    {
        if (comObj is not null && Marshal.IsComObject(comObj))
        {
            try
            {
                Marshal.FinalReleaseComObject(comObj);
            }
            catch
            {
            }
        }
    }
}

public interface IDriverDiscoveryService
{
    Task<IReadOnlyList<InstalledDriverInfo>> ScanInstalledDriversAsync(
        HardwareProfile hardwareProfile,
        bool queryWindowsUpdateOnline = false,
        CancellationToken cancellationToken = default);

    Task<DriverSignatureCheckResult> VerifyPackageSignatureAsync(
        string filePath,
        CancellationToken cancellationToken = default);

    Task<DriverBackupRecord> BackupDriverAsync(
        InstalledDriverInfo driver,
        string backupRootDirectory,
        CancellationToken cancellationToken = default);

    Task<DriverUpdateResult> InstallVerifiedDriverPackageAsync(
        InstalledDriverInfo targetDriver,
        string verifiedInfOrCatalogPath,
        string backupRootDirectory,
        bool userConfirmed,
        CancellationToken cancellationToken = default);

    Task<DriverUpdateResult> RollbackDriverAsync(
        DriverBackupRecord backupRecord,
        CancellationToken cancellationToken = default);
}

public sealed class WindowsDriverDiscoveryService : IDriverDiscoveryService
{
    private static readonly DateTime MicrosoftInboxDriverTimestamp = new(2006, 6, 21);
    private static readonly Regex SafeInfNamePattern = new(@"^[A-Za-z0-9][A-Za-z0-9_\-\.]*\.inf$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly ISystemCommandRunner _commandRunner;
    private readonly IElevationService _elevationService;
    private readonly IWindowsUpdateDriverQuery _windowsUpdateQuery;
    private readonly ITransactionJournalService _journalService;

    public WindowsDriverDiscoveryService(
        ISystemCommandRunner commandRunner,
        IElevationService elevationService,
        IWindowsUpdateDriverQuery windowsUpdateQuery,
        ITransactionJournalService journalService)
    {
        _commandRunner = commandRunner;
        _elevationService = elevationService;
        _windowsUpdateQuery = windowsUpdateQuery;
        _journalService = journalService;
    }

    public async Task<IReadOnlyList<InstalledDriverInfo>> ScanInstalledDriversAsync(
        HardwareProfile hardwareProfile,
        bool queryWindowsUpdateOnline = false,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<WindowsUpdateDriverCandidate> wuCandidates = [];
        bool wuChecked = false;
        if (queryWindowsUpdateOnline)
        {
            wuCandidates = await _windowsUpdateQuery
                .QueryAvailableDriverUpdatesAsync(allowOnlineSearch: true, cancellationToken)
                .ConfigureAwait(false);
            wuChecked = true;
        }

        return await Task.Run(
            () => EnumerateAndMatchDrivers(hardwareProfile, wuCandidates, wuChecked, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    internal static bool IsInboxDateConvention(DateTime? driverDate, string? driverProvider)
    {
        if (driverDate is null)
        {
            return false;
        }

        return driverDate.Value.Date == MicrosoftInboxDriverTimestamp &&
               (driverProvider?.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static IReadOnlyList<InstalledDriverInfo> EnumerateAndMatchDrivers(
        HardwareProfile hardwareProfile,
        IReadOnlyList<WindowsUpdateDriverCandidate> wuCandidates,
        bool wuChecked,
        CancellationToken cancellationToken)
    {
        var list = new List<InstalledDriverInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, DeviceName, DeviceClass, Manufacturer, DriverProviderName, DriverVersion, DriverDate, InfName, HardWareID, IsSigned, Signer FROM Win32_PnPSignedDriver");

            foreach (ManagementObject obj in searcher.Get())
            {
                cancellationToken.ThrowIfCancellationRequested();

                string deviceName = obj["DeviceName"]?.ToString()?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(deviceName))
                {
                    continue;
                }

                string deviceId = obj["DeviceID"]?.ToString()?.Trim() ?? deviceName;
                string deviceClass = obj["DeviceClass"]?.ToString()?.Trim() ?? "System";
                string manufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown";
                string provider = obj["DriverProviderName"]?.ToString()?.Trim() ?? manufacturer;
                string version = obj["DriverVersion"]?.ToString()?.Trim() ?? "Unknown";
                string infName = obj["InfName"]?.ToString()?.Trim() ?? string.Empty;
                bool isSigned = obj["IsSigned"] is bool s && s;
                string signer = obj["Signer"]?.ToString()?.Trim() ?? (isSigned ? "Signed" : "Unsigned");

                DateTime? driverDate = null;
                string? rawDate = obj["DriverDate"]?.ToString();
                if (!string.IsNullOrWhiteSpace(rawDate))
                {
                    try
                    {
                        driverDate = ManagementDateTimeConverter.ToDateTime(rawDate);
                    }
                    catch
                    {
                    }
                }

                var hwids = new List<string>();
                string? hwidSingle = obj["HardWareID"]?.ToString();
                if (!string.IsNullOrWhiteSpace(hwidSingle))
                {
                    hwids.Add(hwidSingle);
                }

                InstalledDriverInfo item = EvaluateDriverCandidate(
                    deviceId,
                    deviceName,
                    deviceClass,
                    manufacturer,
                    provider,
                    version,
                    driverDate,
                    infName,
                    hwids,
                    isSigned,
                    signer,
                    hardwareProfile,
                    wuCandidates,
                    wuChecked);

                list.Add(item);
            }
        }
        catch
        {
            // Safe empty fallback if WMI inaccessible
        }

        // Prioritize actionable drivers (GPU, Network, Audio, Storage, OEM, Updates available) cleanly
        return list
            .OrderByDescending(d => d.VerificationStatus == DriverVerificationStatus.UpdateAvailableViaWindowsUpdate)
            .ThenBy(d => d.DeviceClass, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static InstalledDriverInfo EvaluateDriverCandidate(
        string deviceId,
        string deviceName,
        string deviceClass,
        string manufacturer,
        string provider,
        string installedVersion,
        DateTime? driverDate,
        string infName,
        IReadOnlyList<string> hardwareIds,
        bool isSigned,
        string signer,
        HardwareProfile hardwareProfile,
        IReadOnlyList<WindowsUpdateDriverCandidate> wuCandidates,
        bool wuChecked)
    {
        bool isInboxTimestamp = IsInboxDateConvention(driverDate, provider);
        bool isFirmware = SecurityPolicyGuard.BlockedFirmwareDeviceClasses.Contains(deviceClass) ||
                          deviceName.Contains("System Firmware", StringComparison.OrdinalIgnoreCase) ||
                          deviceName.Contains("UEFI", StringComparison.OrdinalIgnoreCase);

        if (isFirmware)
        {
            return new InstalledDriverInfo(
                deviceId,
                deviceName,
                deviceClass,
                manufacturer,
                provider,
                installedVersion,
                driverDate,
                isInboxTimestamp,
                infName,
                hardwareIds,
                isSigned,
                signer,
                IsFirmwareClass: true,
                RecommendedVersion: null,
                ReleaseSummary: "System firmware / BIOS updates are excluded by PC Steward safety policy.",
                VerifiedSourceName: "OEM Firmware Policy (Manual Only)",
                VerifiedSourceUrl: null,
                VerificationStatus: DriverVerificationStatus.NoVerifiedSourceAvailable,
                CompatibilityStatus: DriverCompatibilityStatus.FirmwareExcludedByPolicy,
                InstallationRisk: DriverRiskLevel.BlockedFirmware,
                RebootRequired: true,
                StatusExplanation: "PC Steward never forces BIOS or UEFI firmware flashes. Review firmware updates directly from your PC manufacturer only when needed.");
        }

        // Match Windows Update driver candidate by Hardware ID or exact device name
        WindowsUpdateDriverCandidate? matchedWu = wuCandidates.FirstOrDefault(c =>
            (!string.IsNullOrWhiteSpace(c.DriverHardwareId) &&
             hardwareIds.Any(h => h.Contains(c.DriverHardwareId, StringComparison.OrdinalIgnoreCase) ||
                                  c.DriverHardwareId.Contains(h, StringComparison.OrdinalIgnoreCase))) ||
            (!string.IsNullOrWhiteSpace(c.DriverModel) &&
             c.DriverModel.Equals(deviceName, StringComparison.OrdinalIgnoreCase)));

        VendorPortalInfo? officialVendor = OfficialVendorCatalog.MatchVendor(
            hardwareIds,
            manufacturer,
            hardwareProfile.Motherboard.SystemManufacturer,
            hardwareProfile.Motherboard.SystemModel);

        DriverRiskLevel risk = ClassifyDriverRisk(deviceClass);
        bool rebootRequired = deviceClass.Equals("Display", StringComparison.OrdinalIgnoreCase) ||
                              deviceClass.Equals("Net", StringComparison.OrdinalIgnoreCase) ||
                              deviceClass.Equals("SCSIAdapter", StringComparison.OrdinalIgnoreCase) ||
                              deviceClass.Equals("System", StringComparison.OrdinalIgnoreCase);

        if (matchedWu is not null)
        {
            return new InstalledDriverInfo(
                deviceId,
                deviceName,
                deviceClass,
                manufacturer,
                provider,
                installedVersion,
                driverDate,
                isInboxTimestamp,
                infName,
                hardwareIds,
                isSigned,
                signer,
                IsFirmwareClass: false,
                RecommendedVersion: matchedWu.DriverVersion ?? "Available via Windows Update",
                ReleaseSummary: matchedWu.Title,
                VerifiedSourceName: "Windows Update (Microsoft Signed Catalog)",
                VerifiedSourceUrl: "https://catalog.update.microsoft.com/",
                VerificationStatus: DriverVerificationStatus.UpdateAvailableViaWindowsUpdate,
                CompatibilityStatus: DriverCompatibilityStatus.Compatible,
                InstallationRisk: risk,
                RebootRequired: matchedWu.RebootRequired || rebootRequired,
                StatusExplanation: $"Matched via Hardware ID / model for Windows Build {hardwareProfile.OperatingSystem.BuildNumber} ({hardwareProfile.OperatingSystem.Architecture}). Review and approve before installation.");
        }

        if (isInboxTimestamp)
        {
            return new InstalledDriverInfo(
                deviceId,
                deviceName,
                deviceClass,
                manufacturer,
                provider,
                installedVersion,
                driverDate,
                IsMicrosoftInboxTimestamp: true,
                infName,
                hardwareIds,
                isSigned,
                signer,
                IsFirmwareClass: false,
                RecommendedVersion: null,
                ReleaseSummary: "Microsoft inbox Windows driver (standard 2006-06-21 timestamp convention).",
                VerifiedSourceName: "Windows Inbox Driver",
                VerifiedSourceUrl: officialVendor?.PortalUrl,
                VerificationStatus: wuChecked
                    ? DriverVerificationStatus.UpToDateViaWindowsUpdate
                    : DriverVerificationStatus.LocalInventoryOnly,
                CompatibilityStatus: DriverCompatibilityStatus.Compatible,
                InstallationRisk: DriverRiskLevel.Low,
                RebootRequired: false,
                StatusExplanation: "Microsoft assigns 2006-06-21 to built-in Windows drivers so OEM packages take precedence when applicable. This date does NOT indicate an outdated driver.");
        }

        if (wuChecked && officialVendor is not null)
        {
            return new InstalledDriverInfo(
                deviceId,
                deviceName,
                deviceClass,
                manufacturer,
                provider,
                installedVersion,
                driverDate,
                isInboxTimestamp,
                infName,
                hardwareIds,
                isSigned,
                signer,
                IsFirmwareClass: false,
                RecommendedVersion: null,
                ReleaseSummary: $"No pending Windows Update driver found. Official vendor portal available: {officialVendor.VendorName}.",
                VerifiedSourceName: $"{officialVendor.VendorName} Official Support Portal",
                VerifiedSourceUrl: officialVendor.PortalUrl,
                VerificationStatus: DriverVerificationStatus.VerifyAtOfficialOemPortal,
                CompatibilityStatus: DriverCompatibilityStatus.VerifyModelAndOsBuild,
                InstallationRisk: risk,
                RebootRequired: rebootRequired,
                StatusExplanation: officialVendor.VerificationNote);
        }

        if (wuChecked)
        {
            return new InstalledDriverInfo(
                deviceId,
                deviceName,
                deviceClass,
                manufacturer,
                provider,
                installedVersion,
                driverDate,
                isInboxTimestamp,
                infName,
                hardwareIds,
                isSigned,
                signer,
                IsFirmwareClass: false,
                RecommendedVersion: null,
                ReleaseSummary: "No verified driver update is currently advertised by Windows Update, and no official vendor catalog mapping matched this device.",
                VerifiedSourceName: "No Verified External Source Mapped",
                VerifiedSourceUrl: null,
                VerificationStatus: DriverVerificationStatus.NoVerifiedSourceAvailable,
                CompatibilityStatus: DriverCompatibilityStatus.Unknown,
                InstallationRisk: risk,
                RebootRequired: rebootRequired,
                StatusExplanation: "PC Steward does not guess updates from driver dates or scrape third-party driver websites.");
        }

        return new InstalledDriverInfo(
            deviceId,
            deviceName,
            deviceClass,
            manufacturer,
            provider,
            installedVersion,
            driverDate,
            isInboxTimestamp,
            infName,
            hardwareIds,
            isSigned,
            signer,
            IsFirmwareClass: false,
            RecommendedVersion: null,
            ReleaseSummary: officialVendor is not null
                ? $"Local inventory only. Verified vendor portal: {officialVendor.VendorName}. Run 'Check Windows Update' to query Microsoft's catalog."
                : "Local read-only inventory. Run 'Check Windows Update' to check Microsoft's catalog.",
            VerifiedSourceName: officialVendor is not null
                ? $"{officialVendor.VendorName} Official Portal (Unchecked)"
                : "Local Driver Store",
            VerifiedSourceUrl: officialVendor?.PortalUrl,
            VerificationStatus: DriverVerificationStatus.LocalInventoryOnly,
            CompatibilityStatus: DriverCompatibilityStatus.VerifyModelAndOsBuild,
            InstallationRisk: risk,
            RebootRequired: rebootRequired,
            StatusExplanation: "Read-only local scan complete. No network request has been made yet.");
    }

    public Task<DriverSignatureCheckResult> VerifyPackageSignatureAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => VerifyAuthenticodeInternal(filePath), cancellationToken);
    }

    public async Task<DriverBackupRecord> BackupDriverAsync(
        InstalledDriverInfo driver,
        string backupRootDirectory,
        CancellationToken cancellationToken = default)
    {
        SecurityPolicyGuard.EnsureNotFirmwareDriverClass(driver.DeviceClass, driver.DeviceName);

        string backupId = $"drv-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        if (string.IsNullOrWhiteSpace(driver.InfName) ||
            driver.InfName.Contains("..", StringComparison.Ordinal) ||
            !SafeInfNamePattern.IsMatch(driver.InfName))
        {
            return new DriverBackupRecord(
                backupId,
                DateTimeOffset.UtcNow,
                driver.DeviceName,
                driver.InfName,
                driver.InstalledVersion,
                backupRootDirectory,
                null,
                false,
                "Driver does not expose an exportable OEM INF package name in the Windows Driver Store.");
        }

        string fullBackupRoot = Path.GetFullPath(backupRootDirectory);
        if (Directory.Exists(fullBackupRoot) && (File.GetAttributes(fullBackupRoot) & FileAttributes.ReparsePoint) != 0)
        {
            throw new SecurityPolicyViolationException(
                "SEC-DRV-007",
                $"Driver backup root '{fullBackupRoot}' is a symbolic link or junction point and is rejected.");
        }

        string safeDir = Path.Combine(fullBackupRoot, backupId);
        Directory.CreateDirectory(safeDir);

        CommandExecutionResult res = await _commandRunner.RunAsync(
            "pnputil.exe",
            ["/export-driver", driver.InfName, safeDir],
            TimeSpan.FromSeconds(45),
            cancellationToken).ConfigureAwait(false);

        string? exportedInf = Directory.EnumerateFiles(safeDir, "*.inf", SearchOption.AllDirectories).FirstOrDefault();
        bool ok = res.ExitCode == 0 && exportedInf is not null;

        var record = new DriverBackupRecord(
            backupId,
            DateTimeOffset.UtcNow,
            driver.DeviceName,
            driver.InfName,
            driver.InstalledVersion,
            safeDir,
            exportedInf,
            ok,
            ok
                ? $"Backed up driver package '{driver.InfName}' to '{safeDir}'."
                : $"pnputil export returned exit code {res.ExitCode}. Inbox Windows drivers cannot always be exported individually ({res.StandardOutput.Trim()} {res.StandardError.Trim()}).");

        if (ok)
        {
            await _journalService.AppendAsync(new TransactionJournalEntry(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                "driver-backup",
                $"Driver backup: {driver.DeviceName}",
                OptimizationCategory.DisplayAndGpu,
                TransactionActionType.DriverBackup,
                TransactionStatus.Applied,
                IsReversible: true,
                ElevationUsed: _elevationService.IsElevated,
                Description: record.Message,
                RegistrySnapshots: [],
                StartupSnapshots: [],
                PowerPlanSnapshot: null,
                DriverBackupRecord: record,
                CleanupBytesFreed: null,
                CleanupFilesRemoved: null,
                RestorePointAttempted: false,
                RestorePointMessage: null,
                RolledBackAtUtc: null,
                IntegritySha256: string.Empty), cancellationToken).ConfigureAwait(false);
        }

        return record;
    }

    public async Task<DriverUpdateResult> InstallVerifiedDriverPackageAsync(
        InstalledDriverInfo targetDriver,
        string verifiedInfOrCatalogPath,
        string backupRootDirectory,
        bool userConfirmed,
        CancellationToken cancellationToken = default)
    {
        SecurityPolicyGuard.EnsureNotFirmwareDriverClass(targetDriver.DeviceClass, targetDriver.DeviceName);

        if (!userConfirmed)
        {
            return new DriverUpdateResult(
                false,
                false,
                false,
                "Installation blocked: explicit individual user approval is required before modifying any driver.",
                null,
                null);
        }

        if (string.IsNullOrWhiteSpace(verifiedInfOrCatalogPath) || !File.Exists(verifiedInfOrCatalogPath))
        {
            return new DriverUpdateResult(false, false, false, $"Driver package file not found: '{verifiedInfOrCatalogPath}'.", null, null);
        }

        string ext = Path.GetExtension(verifiedInfOrCatalogPath);
        if (!ext.Equals(".inf", StringComparison.OrdinalIgnoreCase))
        {
            return new DriverUpdateResult(
                false,
                false,
                false,
                "Only verified .inf driver packages with a companion signed .cat catalog can be staged directly via pnputil. Never execute unverified third-party installer executables.",
                null,
                null);
        }

        // Canonicalize and block UNC/device/ADS/reparse-point paths
        string fullInfPath = SecurityPolicyGuard.ValidateLocalPackagePath(verifiedInfOrCatalogPath, ".inf");

        // Inspect raw .inf content directly so disguised firmware/BIOS/UEFI capsule packages are ALWAYS blocked
        SecurityPolicyGuard.EnsureInfFileIsNotFirmware(fullInfPath);

        string infContent;
        using (var reader = new StreamReader(fullInfPath, detectEncodingFromByteOrderMarks: true))
        {
            infContent = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        // Require the .inf [Version] section to declare its companion CatalogFile(s) explicitly
        IReadOnlyList<string> declaredCatalogs = SecurityPolicyGuard.ExtractDeclaredCatalogFiles(infContent);
        if (declaredCatalogs.Count == 0)
        {
            return new DriverUpdateResult(
                false,
                false,
                false,
                "Installation blocked: the .inf file does not declare a companion CatalogFile in its [Version] section.",
                null,
                null);
        }

        string? folder = Path.GetDirectoryName(fullInfPath);
        string? catFile = null;
        if (folder is not null)
        {
            foreach (string declaredCat in declaredCatalogs)
            {
                string candidateCat = Path.Combine(folder, declaredCat);
                if (File.Exists(candidateCat))
                {
                    catFile = SecurityPolicyGuard.ValidateLocalPackagePath(candidateCat, ".cat");
                    break;
                }
            }
        }

        if (catFile is null)
        {
            return new DriverUpdateResult(
                false,
                false,
                false,
                $"Installation blocked: declared security catalog ({string.Join(", ", declaredCatalogs)}) was not found alongside the .inf driver package.",
                null,
                null);
        }

        DriverSignatureCheckResult sigCheck = await VerifyPackageSignatureAsync(catFile, cancellationToken).ConfigureAwait(false);
        if (!sigCheck.IsTrustedForInstall)
        {
            return new DriverUpdateResult(
                false,
                false,
                false,
                $"Installation blocked: Authenticode digital signature verification failed ({sigCheck.StatusMessage}).",
                sigCheck,
                null);
        }

        // Verify cryptographically that this exact .inf file's hash is attested inside the signed .cat file
        bool infCoveredByCat = await Task.Run(() => VerifyInfAttestedByCatalog(fullInfPath, catFile), cancellationToken).ConfigureAwait(false);
        if (!infCoveredByCat)
        {
            return new DriverUpdateResult(
                false,
                false,
                false,
                "Installation blocked: the .inf file hash is not attested by its companion signed security catalog (.cat). The package may be modified or paired with an unrelated catalog.",
                sigCheck with { IsTrustedForInstall = false, StatusMessage = "INF file hash is not covered by the signed catalog." },
                null);
        }

        if (!_elevationService.IsElevated)
        {
            return new DriverUpdateResult(
                false,
                RequiresElevation: true,
                RequiresReboot: targetDriver.RebootRequired,
                "Administrator permission is required to stage and install a verified driver package via pnputil.",
                sigCheck,
                null);
        }

        // Mandatory pre-install driver backup — abort install if backup does not succeed
        DriverBackupRecord backup = await BackupDriverAsync(targetDriver, backupRootDirectory, cancellationToken).ConfigureAwait(false);
        if (!backup.Success)
        {
            return new DriverUpdateResult(
                false,
                RequiresElevation: false,
                RequiresReboot: false,
                $"Installation aborted: mandatory pre-install driver backup failed ({backup.Message}). No driver changes were made.",
                sigCheck,
                backup);
        }

        CommandExecutionResult installRes = await _commandRunner.RunAsync(
            "pnputil.exe",
            ["/add-driver", fullInfPath, "/install"],
            TimeSpan.FromMinutes(2),
            cancellationToken).ConfigureAwait(false);

        bool succeeded = installRes.ExitCode is 0 or 3010; // 3010 = ERROR_SUCCESS_REBOOT_REQUIRED
        bool needsReboot = installRes.ExitCode == 3010 || targetDriver.RebootRequired;

        if (succeeded)
        {
            await _journalService.AppendAsync(new TransactionJournalEntry(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                $"driver-install:{targetDriver.DeviceId}",
                $"Driver install: {targetDriver.DeviceName}",
                OptimizationCategory.DisplayAndGpu,
                TransactionActionType.DriverInstall,
                TransactionStatus.Applied,
                IsReversible: true,
                ElevationUsed: true,
                Description: $"Installed verified signed driver package '{Path.GetFileName(fullInfPath)}' (catalog SHA-256: {sigCheck.Sha256Hash}). Pre-install backup ID: {backup.BackupId}.",
                RegistrySnapshots: [],
                StartupSnapshots: [],
                PowerPlanSnapshot: null,
                DriverBackupRecord: backup,
                CleanupBytesFreed: null,
                CleanupFilesRemoved: null,
                RestorePointAttempted: false,
                RestorePointMessage: null,
                RolledBackAtUtc: null,
                IntegritySha256: string.Empty), cancellationToken).ConfigureAwait(false);
        }

        return new DriverUpdateResult(
            succeeded,
            RequiresElevation: false,
            RequiresReboot: needsReboot,
            succeeded
                ? $"Verified driver package installed (exit code {installRes.ExitCode}). {(needsReboot ? "Restart recommended to finish loading the driver." : string.Empty)}"
                : $"pnputil failed with exit code {installRes.ExitCode}: {installRes.StandardOutput.Trim()} {installRes.StandardError.Trim()}",
            sigCheck,
            backup);
    }

    public async Task<DriverUpdateResult> RollbackDriverAsync(
        DriverBackupRecord backupRecord,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(backupRecord.ExportedInfPath) || !File.Exists(backupRecord.ExportedInfPath))
        {
            return new DriverUpdateResult(
                false,
                false,
                false,
                "Backed-up INF file could not be found on disk. You can also roll back via Device Manager -> Driver -> Roll Back Driver.",
                null,
                backupRecord);
        }

        string fullInfPath = SecurityPolicyGuard.ValidateLocalPackagePath(backupRecord.ExportedInfPath, ".inf");
        SecurityPolicyGuard.EnsureInfFileIsNotFirmware(fullInfPath);

        if (!_elevationService.IsElevated)
        {
            return new DriverUpdateResult(
                false,
                RequiresElevation: true,
                RequiresReboot: true,
                "Administrator permission is required to restore a backed-up driver package.",
                null,
                backupRecord);
        }

        CommandExecutionResult res = await _commandRunner.RunAsync(
            "pnputil.exe",
            ["/add-driver", fullInfPath, "/install"],
            TimeSpan.FromMinutes(2),
            cancellationToken).ConfigureAwait(false);

        bool ok = res.ExitCode is 0 or 3010;
        return new DriverUpdateResult(
            ok,
            RequiresElevation: false,
            RequiresReboot: res.ExitCode == 3010,
            ok
                ? $"Restored backed-up driver '{backupRecord.DeviceName}' ({backupRecord.DriverVersion})."
                : $"Rollback command returned exit code {res.ExitCode}: {res.StandardOutput.Trim()}",
            null,
            backupRecord);
    }

    private static DriverRiskLevel ClassifyDriverRisk(string deviceClass) =>
        deviceClass.ToUpperInvariant() switch
        {
            "DISPLAY" or "SCSIADAPTER" or "HDC" or "NET" => DriverRiskLevel.Medium,
            "FIRMWARE" or "SYSTEMFIRMWARE" => DriverRiskLevel.BlockedFirmware,
            _ => DriverRiskLevel.Low
        };

    private static DriverSignatureCheckResult VerifyAuthenticodeInternal(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new DriverSignatureCheckResult(filePath, false, "None", "None", string.Empty, "File does not exist.", false);
        }

        string sha256;
        using (FileStream fs = File.OpenRead(filePath))
        {
            sha256 = Convert.ToHexString(SHA256.HashData(fs));
        }

        string subject = "Unsigned";
        string issuer = "None";
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = X509Certificate.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057
            subject = cert.Subject;
            issuer = cert.Issuer;
        }
        catch
        {
            // Fallback for PKCS#7 security catalog (.cat) files which are not PE binaries
            try
            {
                var collection = new X509Certificate2Collection();
                collection.Import(filePath);
                X509Certificate2? leaf = collection
                    .Cast<X509Certificate2>()
                    .FirstOrDefault(c => !string.Equals(c.Subject, c.Issuer, StringComparison.OrdinalIgnoreCase))
                    ?? collection.Cast<X509Certificate2>().FirstOrDefault();

                if (leaf is not null)
                {
                    subject = leaf.Subject;
                    issuer = leaf.Issuer;
                }

                foreach (X509Certificate2 c in collection)
                {
                    c.Dispose();
                }
            }
            catch
            {
                // No parseable Authenticode / PKCS#7 signature
            }
        }

        uint verifyResult = RunWinVerifyTrust(filePath);
        bool valid = verifyResult == 0;
        string statusMsg = valid
            ? "Valid Authenticode signature verified by Windows Trust Provider."
            : $"Authenticode trust check failed (WinVerifyTrust 0x{verifyResult:X8}).";

        return new DriverSignatureCheckResult(filePath, valid, subject, issuer, sha256, statusMsg, valid);
    }

    public static bool VerifyInfAttestedByCatalog(string infFilePath, string catFilePath)
    {
        if (!File.Exists(infFilePath) || !File.Exists(catFilePath))
        {
            return false;
        }

        // Try SHA-256 first (modern WHQL standard), then SHA-1 for older signed catalogs
        return VerifyInfWithCatalogAlgorithm(infFilePath, catFilePath, "SHA256") ||
               VerifyInfWithCatalogAlgorithm(infFilePath, catFilePath, "SHA1");
    }

    private static bool VerifyInfWithCatalogAlgorithm(string infFilePath, string catFilePath, string hashAlgorithm)
    {
        IntPtr hCatAdmin = IntPtr.Zero;
        IntPtr catPathPtr = IntPtr.Zero;
        IntPtr memberPathPtr = IntPtr.Zero;
        IntPtr memberTagPtr = IntPtr.Zero;
        IntPtr hashBufferPtr = IntPtr.Zero;
        IntPtr catInfoPtr = IntPtr.Zero;
        Guid actionGuid = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var data = default(WINTRUST_DATA);
        bool stateOpen = false;

        try
        {
            if (!CryptCATAdminAcquireContext2(out hCatAdmin, IntPtr.Zero, hashAlgorithm, IntPtr.Zero, 0) || hCatAdmin == IntPtr.Zero)
            {
                return false;
            }

            using FileStream fs = File.OpenRead(infFilePath);
            IntPtr hFile = fs.SafeFileHandle.DangerousGetHandle();

            uint hashLen = 0;
            CryptCATAdminCalcHashFromFileHandle2(hCatAdmin, hFile, ref hashLen, null, 0);
            if (hashLen == 0 || hashLen > 128)
            {
                return false;
            }

            byte[] hashBytes = new byte[hashLen];
            if (!CryptCATAdminCalcHashFromFileHandle2(hCatAdmin, hFile, ref hashLen, hashBytes, 0))
            {
                return false;
            }

            string memberTag = Convert.ToHexString(hashBytes);

            catPathPtr = Marshal.StringToCoTaskMemUni(catFilePath);
            memberPathPtr = Marshal.StringToCoTaskMemUni(infFilePath);
            memberTagPtr = Marshal.StringToCoTaskMemUni(memberTag);
            hashBufferPtr = Marshal.AllocCoTaskMem((int)hashLen);
            Marshal.Copy(hashBytes, 0, hashBufferPtr, (int)hashLen);

            var catInfo = new WINTRUST_CATALOG_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_CATALOG_INFO>(),
                dwCatalogVersion = 0,
                pcwszCatalogFilePath = catPathPtr,
                pcwszMemberTag = memberTagPtr,
                pcwszMemberFilePath = memberPathPtr,
                hMemberFile = hFile,
                pbCalculatedFileHash = hashBufferPtr,
                cbCalculatedFileHash = hashLen,
                pcCatalogContext = IntPtr.Zero,
                hCatAdmin = hCatAdmin
            };

            catInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_CATALOG_INFO>());
            Marshal.StructureToPtr(catInfo, catInfoPtr, false);

            data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                dwUnionChoice = 2, // WTD_CHOICE_CATALOG
                pFile = catInfoPtr,
                dwStateAction = 1, // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x00000010 | 0x00001000 | 0x00002000 // REVOCATION_CHECK_NONE | CACHE_ONLY_URL_RETRIEVAL | DISABLE_MD2_MD4
            };

            stateOpen = true;
            uint status = WinVerifyTrust(IntPtr.Zero, ref actionGuid, ref data);
            return status == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (stateOpen)
            {
                try
                {
                    data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
                    _ = WinVerifyTrust(IntPtr.Zero, ref actionGuid, ref data);
                }
                catch
                {
                }
            }

            if (catInfoPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(catInfoPtr);
            if (hashBufferPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(hashBufferPtr);
            if (memberTagPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(memberTagPtr);
            if (memberPathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(memberPathPtr);
            if (catPathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(catPathPtr);
            if (hCatAdmin != IntPtr.Zero) _ = CryptCATAdminReleaseContext(hCatAdmin, 0);
        }
    }

    private static uint RunWinVerifyTrust(string filePath)
    {
        IntPtr filePathPtr = Marshal.StringToCoTaskMemUni(filePath);
        IntPtr fileInfoPtr = IntPtr.Zero;
        Guid actionGuid = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var data = default(WINTRUST_DATA);
        bool stateOpen = false;
        try
        {
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = filePathPtr,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };

            fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = 0, // WTD_REVOKE_NONE (offline-safe; never forces hidden network CRL fetch)
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pFile = fileInfoPtr,
                dwStateAction = 1, // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x00000010 | 0x00001000 | 0x00002000 // REVOCATION_CHECK_NONE | CACHE_ONLY_URL_RETRIEVAL | DISABLE_MD2_MD4
            };

            stateOpen = true;
            uint status = WinVerifyTrust(IntPtr.Zero, ref actionGuid, ref data);
            return status;
        }
        finally
        {
            if (stateOpen)
            {
                try
                {
                    data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
                    _ = WinVerifyTrust(IntPtr.Zero, ref actionGuid, ref data);
                }
                catch
                {
                }
            }

            if (fileInfoPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(fileInfoPtr);
            }
            if (filePathPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(filePathPtr);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_CATALOG_INFO
    {
        public uint cbStruct;
        public uint dwCatalogVersion;
        public IntPtr pcwszCatalogFilePath;
        public IntPtr pcwszMemberTag;
        public IntPtr pcwszMemberFilePath;
        public IntPtr hMemberFile;
        public IntPtr pbCalculatedFileHash;
        public uint cbCalculatedFileHash;
        public IntPtr pcCatalogContext;
        public IntPtr hCatAdmin;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptCATAdminAcquireContext2(
        out IntPtr phCatAdmin,
        IntPtr pgSubsystem,
        string pwszHashAlgorithm,
        IntPtr pStrongHashPolicy,
        uint dwFlags);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptCATAdminCalcHashFromFileHandle2(
        IntPtr hCatAdmin,
        IntPtr hFile,
        ref uint pcbHash,
        byte[]? pbHash,
        uint dwFlags);

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptCATAdminReleaseContext(IntPtr hCatAdmin, uint dwFlags);
}
