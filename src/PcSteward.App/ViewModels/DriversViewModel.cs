using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;
using PcSteward.Core.Security;
using PcSteward.Core.Services;

namespace PcSteward.App.ViewModels;

public sealed class DriverItemViewModel
{
    public InstalledDriverInfo Info { get; }

    public string DeviceName => Info.DeviceName;
    public string DeviceClass => Info.DeviceClass;
    public string Manufacturer => Info.Manufacturer;
    public string DriverProvider => Info.DriverProvider;
    public string InstalledVersion => Info.InstalledVersion;
    public string RecommendedVersionDisplay => string.IsNullOrWhiteSpace(Info.RecommendedVersion)
        ? "None advertised"
        : Info.RecommendedVersion;
    public string DriverDateDisplay => Info.IsMicrosoftInboxTimestamp
        ? $"{UiHelpers.FormatDateShort(Info.DriverDate)} (Microsoft inbox timestamp convention — not outdated)"
        : UiHelpers.FormatDateShort(Info.DriverDate);
    public string InfNameDisplay => string.IsNullOrWhiteSpace(Info.InfName) ? "Not exposed" : Info.InfName;
    public string HardwareIdsDisplay => Info.HardwareIds.Count > 0 ? string.Join("\n", Info.HardwareIds) : "Not exposed";
    public string SignatureDisplay => Info.IsSigned ? $"Signed ({Info.Signer})" : "Unsigned";
    public string ReleaseSummary => Info.ReleaseSummary;
    public string VerifiedSourceName => Info.VerifiedSourceName;
    public string? VerifiedSourceUrl => Info.VerifiedSourceUrl;
    public string VerifiedSourceUrlDisplay => Info.VerifiedSourceUrl ?? string.Empty;
    public bool HasVerifiedPortalUrl => !string.IsNullOrWhiteSpace(Info.VerifiedSourceUrl);
    public string CompatibilityDisplay => Info.CompatibilityStatus switch
    {
        DriverCompatibilityStatus.Compatible => "Compatible (Hardware ID / OS verified)",
        DriverCompatibilityStatus.VerifyModelAndOsBuild => "Verify exact PC model & Windows build on vendor portal",
        DriverCompatibilityStatus.FirmwareExcludedByPolicy => "Firmware excluded by PC Steward safety policy",
        _ => "Unknown — no verified catalog mapping"
    };
    public string RebootRequirementDisplay => Info.RebootRequired ? "Restart likely required after update" : "Typically no restart required";
    public string StatusExplanation => Info.StatusExplanation;
    public bool CanBackupOrInstall => !Info.IsFirmwareClass;

    public string StatusBadgeText => Info.IsFirmwareClass
        ? "Firmware Excluded"
        : Info.VerificationStatus switch
        {
            DriverVerificationStatus.UpdateAvailableViaWindowsUpdate => "Update Available",
            DriverVerificationStatus.UpToDateViaWindowsUpdate => "Up to Date",
            DriverVerificationStatus.VerifyAtOfficialOemPortal => "OEM Portal",
            DriverVerificationStatus.NoVerifiedSourceAvailable => "No Verified Source",
            _ => Info.IsMicrosoftInboxTimestamp ? "Microsoft Inbox" : "Local Inventory"
        };

    public StatusBadgeVariant StatusVariant => Info.IsFirmwareClass
        ? StatusBadgeVariant.Blocked
        : Info.VerificationStatus switch
        {
            DriverVerificationStatus.UpdateAvailableViaWindowsUpdate => StatusBadgeVariant.Caution,
            DriverVerificationStatus.UpToDateViaWindowsUpdate => StatusBadgeVariant.Verified,
            DriverVerificationStatus.VerifyAtOfficialOemPortal => StatusBadgeVariant.Neutral,
            DriverVerificationStatus.NoVerifiedSourceAvailable => StatusBadgeVariant.Neutral,
            _ => Info.IsMicrosoftInboxTimestamp ? StatusBadgeVariant.Verified : StatusBadgeVariant.Neutral
        };

    public RiskBadgeKind RiskKind => Info.InstallationRisk switch
    {
        DriverRiskLevel.BlockedFirmware => RiskBadgeKind.FirmwareExcluded,
        DriverRiskLevel.Medium or DriverRiskLevel.High => RiskBadgeKind.MediumRisk,
        _ => RiskBadgeKind.LowRisk
    };

    public string SummaryLine => $"{DeviceClass}  •  v{InstalledVersion}  •  {DriverProvider}";

    public DriverItemViewModel(InstalledDriverInfo info)
    {
        Info = info;
    }
}

public sealed partial class DriversViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;
    private List<DriverItemViewModel> _allDrivers = [];

    public IReadOnlyList<string> FilterOptions { get; } =
    [
        "All Drivers",
        "Updates Available",
        "OEM Portals",
        "Microsoft Inbox",
        "Signed",
        "Firmware Excluded"
    ];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _selectedFilter = "All Drivers";
    [ObservableProperty] private DriverItemViewModel? _selectedDriver;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _inventorySummary = "Local read-only driver inventory";

    public ObservableCollection<DriverItemViewModel> FilteredDrivers { get; } = [];

    public Visibility HasSelectionVisibility => SelectedDriver is not null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoSelectionVisibility => SelectedDriver is null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmptyListVisibility => FilteredDrivers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public DriversViewModel()
    {
        RefreshFromState();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnSelectedFilterChanged(string value) => ApplyFilter();

    partial void OnSelectedDriverChanged(DriverItemViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectionVisibility));
        OnPropertyChanged(nameof(NoSelectionVisibility));
    }

    public void RefreshFromState()
    {
        string? prevDeviceId = SelectedDriver?.Info.DeviceId;
        _allDrivers = _state.Drivers.Select(d => new DriverItemViewModel(d)).ToList();

        int wuUpdates = _allDrivers.Count(d => d.Info.VerificationStatus == DriverVerificationStatus.UpdateAvailableViaWindowsUpdate);
        int inbox = _allDrivers.Count(d => d.Info.IsMicrosoftInboxTimestamp);
        int oem = _allDrivers.Count(d => d.HasVerifiedPortalUrl);

        InventorySummary = _state.HasCheckedWindowsUpdateForDrivers
            ? $"{_allDrivers.Count} drivers inventoried  •  {wuUpdates} Windows Update candidate(s)  •  {oem} official vendor portal mapping(s)  •  {inbox} Microsoft inbox driver(s)"
            : $"{_allDrivers.Count} drivers inventoried locally (0 network calls)  •  {oem} official vendor portal mapping(s)  •  {inbox} Microsoft inbox driver(s)";

        ApplyFilter(prevDeviceId);
    }

    private void ApplyFilter(string? preserveDeviceId = null)
    {
        string query = SearchText.Trim();
        IEnumerable<DriverItemViewModel> seq = _allDrivers;

        seq = SelectedFilter switch
        {
            "Updates Available" => seq.Where(d => d.Info.VerificationStatus == DriverVerificationStatus.UpdateAvailableViaWindowsUpdate),
            "OEM Portals" => seq.Where(d => d.HasVerifiedPortalUrl),
            "Microsoft Inbox" => seq.Where(d => d.Info.IsMicrosoftInboxTimestamp),
            "Signed" => seq.Where(d => d.Info.IsSigned),
            "Firmware Excluded" => seq.Where(d => d.Info.IsFirmwareClass),
            _ => seq
        };

        if (!string.IsNullOrWhiteSpace(query))
        {
            seq = seq.Where(d =>
                d.DeviceName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.DeviceClass.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.Manufacturer.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.DriverProvider.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                d.InfNameDisplay.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        string? keepId = preserveDeviceId ?? SelectedDriver?.Info.DeviceId;
        FilteredDrivers.Clear();
        foreach (DriverItemViewModel item in seq)
        {
            FilteredDrivers.Add(item);
        }

        SelectedDriver = FilteredDrivers.FirstOrDefault(d => d.Info.DeviceId == keepId) ?? FilteredDrivers.FirstOrDefault();
        OnPropertyChanged(nameof(EmptyListVisibility));
    }

    [RelayCommand]
    private async Task CheckWindowsUpdateAsync()
    {
        if (!_state.Settings.AllowExternalDriverLookups)
        {
            var consentDialog = new ChangePreviewDialog(new ChangePreviewRequest(
                Title: "Confirm External Windows Update Driver Query",
                Summary: "PC Steward performs zero automatic network calls by default. Running this check queries Microsoft's official Windows Update Agent COM catalog online to identify verified driver updates for your hardware IDs.",
                RiskKind: RiskBadgeKind.LowRisk,
                RequiresElevation: false,
                IsReversible: true,
                ReversalExplanation: "Read-only catalog query: no drivers are downloaded or installed automatically. The request is logged in PC Steward's Local Network Audit log.",
                Changes:
                [
                    new SettingChangePreview(
                        "Network Query (Opt-In)",
                        "windowsupdate.com (Windows Update Agent COM)",
                        "Driver Update Search",
                        "Local inventory only (0 network requests)",
                        "Read-only online search: IsInstalled=0 and Type='Driver'",
                        IsReversible: true)
                ],
                AdditionalDisclosure: "No hardware serial numbers, SMBIOS UUIDs, or personal files are transmitted by PC Steward. You can toggle default opt-in consent anytime on the Settings page.",
                ShowRestorePointOption: false,
                PrimaryButtonLabel: "Query Windows Update Now"));

            if (await _state.ShowDialogAsync(consentDialog) != ContentDialogResult.Primary)
            {
                return;
            }
        }

        IsBusy = true;
        try
        {
            await _state.ScanDriversAsync(queryWindowsUpdateOnline: true);
            RefreshFromState();

            int found = _allDrivers.Count(d => d.Info.VerificationStatus == DriverVerificationStatus.UpdateAvailableViaWindowsUpdate);
            _state.AnnounceStatus(
                "Windows Update driver check complete",
                found > 0
                    ? $"Found {found} verified driver update(s) via Windows Update. Review each driver individually before taking action."
                    : "No pending driver updates were advertised by Windows Update. Official OEM support links remain available for manual verification.",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            _state.AnnounceStatus("Driver check failed", ex.Message, InfoBarSeverity.Warning);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenOfficialPortal()
    {
        if (SelectedDriver is null || string.IsNullOrWhiteSpace(SelectedDriver.VerifiedSourceUrl))
        {
            return;
        }

        if (!UiHelpers.TryOpenVerifiedOfficialUrl(SelectedDriver.VerifiedSourceUrl, out string err))
        {
            _state.AnnounceStatus("Vendor portal blocked", err, InfoBarSeverity.Warning);
        }
        else
        {
            _state.NetworkAuditLog.Record(
                new Uri(SelectedDriver.VerifiedSourceUrl).Host,
                $"User opened official vendor support portal for {SelectedDriver.DeviceName}",
                userInitiated: true,
                outcome: "Opened in default browser");
        }
    }

    [RelayCommand]
    private async Task BackupSelectedDriverAsync()
    {
        if (SelectedDriver is null || !SelectedDriver.CanBackupOrInstall)
        {
            return;
        }

        IsBusy = true;
        try
        {
            DriverBackupRecord record = await _state.DriverDiscoveryService.BackupDriverAsync(
                SelectedDriver.Info,
                _state.Settings.DriverBackupDirectory);

            await _state.RefreshJournalAndSnapshotsAsync();
            _state.AnnounceStatus(
                record.Success ? "Driver backed up" : "Driver backup notice",
                record.Message,
                record.Success ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            _state.AnnounceStatus("Driver backup blocked", ex.Message, InfoBarSeverity.Warning);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task VerifyAndInstallLocalInfAsync()
    {
        if (SelectedDriver is null || !SelectedDriver.CanBackupOrInstall)
        {
            return;
        }

        string? infPath = await UiHelpers.PickOpenFileAsync(_state.WindowHandle, ".inf");
        if (string.IsNullOrWhiteSpace(infPath))
        {
            return;
        }

        IsBusy = true;
        DriverSignatureCheckResult? sigResult = null;
        string? catFile = null;
        bool infAttestedByCat = false;
        string? policyFailureReason = null;
        string fullInfPath = infPath;

        try
        {
            // Run the exact same security invariants Core enforces so the preview dialog never misleads the user
            fullInfPath = SecurityPolicyGuard.ValidateLocalPackagePath(infPath, ".inf");
            SecurityPolicyGuard.EnsureInfFileIsNotFirmware(fullInfPath);

            string infContent;
            using (var reader = new StreamReader(fullInfPath, detectEncodingFromByteOrderMarks: true))
            {
                infContent = await reader.ReadToEndAsync();
            }

            IReadOnlyList<string> declaredCatalogs = SecurityPolicyGuard.ExtractDeclaredCatalogFiles(infContent);
            if (declaredCatalogs.Count == 0)
            {
                policyFailureReason = "BLOCKED: The selected .inf file does not declare a companion CatalogFile in its [Version] section.";
            }
            else
            {
                string? folder = Path.GetDirectoryName(fullInfPath);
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
                    policyFailureReason = $"BLOCKED: Declared security catalog ({string.Join(", ", declaredCatalogs)}) was not found alongside the selected .inf file.";
                }
                else
                {
                    sigResult = await _state.DriverDiscoveryService.VerifyPackageSignatureAsync(catFile);
                    if (sigResult.IsTrustedForInstall)
                    {
                        infAttestedByCat = await Task.Run(() =>
                            WindowsDriverDiscoveryService.VerifyInfAttestedByCatalog(fullInfPath, catFile));
                        if (!infAttestedByCat)
                        {
                            policyFailureReason = "BLOCKED: The .inf file hash is not cryptographically attested by its declared security catalog (.cat). The package may be modified or paired with an unrelated catalog.";
                        }
                    }
                }
            }
        }
        catch (SecurityPolicyViolationException ex)
        {
            policyFailureReason = $"BLOCKED BY SECURITY POLICY ({ex.PolicyRule}): {ex.Message}";
        }
        catch (Exception ex)
        {
            _state.AnnounceStatus("Signature verification error", ex.Message, InfoBarSeverity.Error);
            IsBusy = false;
            return;
        }
        finally
        {
            IsBusy = false;
        }

        bool trusted = policyFailureReason is null && sigResult is not null && sigResult.IsTrustedForInstall && infAttestedByCat;
        string sigDetails = policyFailureReason is not null
            ? policyFailureReason + (sigResult is not null ? $"\nCatalog: {Path.GetFileName(catFile)}\nSigner: {sigResult.SignerSubject}\nSHA-256: {sigResult.Sha256Hash}" : string.Empty)
            : $"Catalog File: {Path.GetFileName(catFile)}\n" +
              $"Trust Status: {sigResult!.StatusMessage}\n" +
              $"INF Catalog Attestation: Verified (WinVerifyTrust WTD_CHOICE_CATALOG)\n" +
              $"Signer: {sigResult.SignerSubject}\n" +
              $"Issuer: {sigResult.Issuer}\n" +
              $"SHA-256: {sigResult.Sha256Hash}";

        var previewDialog = new ChangePreviewDialog(new ChangePreviewRequest(
            Title: trusted ? $"Install Verified Driver: {SelectedDriver.DeviceName}" : "Driver Verification Blocked",
            Summary: trusted
                ? $"Authenticode digital signature and catalog attestation verified for '{Path.GetFileName(fullInfPath)}'. Before staging via pnputil, PC Steward will export a mandatory backup of your current driver to '{_state.Settings.DriverBackupDirectory}'."
                : "This local driver package failed PC Steward's firmware exclusion, catalog attestation, or Authenticode signature checks and cannot be installed.",
            RiskKind: SelectedDriver.RiskKind,
            RequiresElevation: true,
            IsReversible: true,
            ReversalExplanation: "Pre-install driver backup will be exported via pnputil and logged in Optimization History (install aborts automatically if backup fails). You can also roll back via Device Manager.",
            Changes:
            [
                new SettingChangePreview(
                    "Driver Package",
                    fullInfPath,
                    SelectedDriver.DeviceName,
                    $"v{SelectedDriver.InstalledVersion} ({SelectedDriver.InfNameDisplay})",
                    $"Stage & install {Path.GetFileName(fullInfPath)} via pnputil",
                    IsReversible: true)
            ],
            AdditionalDisclosure: sigDetails,
            ShowRestorePointOption: false,
            PrimaryButtonLabel: _state.IsElevated ? "Back Up & Install Driver" : "Requires Administrator",
            AllowApprove: trusted && _state.IsElevated));

        if (await _state.ShowDialogAsync(previewDialog) != ContentDialogResult.Primary)
        {
            return;
        }

        IsBusy = true;
        try
        {
            DriverUpdateResult res = await _state.DriverDiscoveryService.InstallVerifiedDriverPackageAsync(
                SelectedDriver.Info,
                fullInfPath,
                _state.Settings.DriverBackupDirectory,
                userConfirmed: true);

            await _state.ScanDriversAsync(_state.HasCheckedWindowsUpdateForDrivers);
            await _state.RefreshJournalAndSnapshotsAsync();
            RefreshFromState();

            if (res.Succeeded)
            {
                _state.AnnounceStatus("Verified driver installed", res.Message, InfoBarSeverity.Success);
            }
            else if (res.RequiresElevation)
            {
                _state.AnnounceStatus("Administrator permission required", res.Message, InfoBarSeverity.Warning, showElevateAction: true);
            }
            else
            {
                _state.AnnounceStatus("Driver install not completed", res.Message, InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            _state.AnnounceStatus("Driver install blocked", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
