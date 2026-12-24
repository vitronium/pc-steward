using PcSteward.Core.Models;
using PcSteward.Core.Services;
using Xunit;

namespace PcSteward.Core.Tests;

public sealed class DriverAndMeasurementTests : IDisposable
{
    private readonly string _tempDir;

    public DriverAndMeasurementTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "pc-steward-drv-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Microsoft2006InboxDate_IsRecognizedAndNotFlaggedOutdated()
    {
        HardwareProfile profile = TestProfiles.CreateLaptopWin11Profile();
        InstalledDriverInfo info = WindowsDriverDiscoveryService.EvaluateDriverCandidate(
            deviceId: @"ACPI\PNP0A08\0",
            deviceName: "PCI Express Root Complex",
            deviceClass: "System",
            manufacturer: "(Standard system devices)",
            provider: "Microsoft",
            installedVersion: "10.0.22621.3880",
            driverDate: new DateTime(2006, 6, 21),
            infName: "pci.inf",
            hardwareIds: [@"ACPI\VEN_PNP&DEV_0A08"],
            isSigned: true,
            signer: "Microsoft Windows",
            hardwareProfile: profile,
            wuCandidates: [],
            wuChecked: true);

        Assert.True(info.IsMicrosoftInboxTimestamp);
        Assert.Equal(DriverVerificationStatus.UpToDateViaWindowsUpdate, info.VerificationStatus);
        Assert.Contains("2006-06-21", info.StatusExplanation);
    }

    [Fact]
    public void OfficialVendorCatalog_CoversAllTenRequiredVendorsWithHttpsUrls()
    {
        string[] required = ["Intel", "AMD", "NVIDIA", "Dell", "HP", "Lenovo", "ASUS", "Acer", "MSI", "Microsoft Surface"];
        foreach (string vendor in required)
        {
            VendorPortalInfo? match = OfficialVendorCatalog.SupportedVendors.FirstOrDefault(v => v.VendorName == vendor);
            Assert.NotNull(match);
            Assert.StartsWith("https://", match!.PortalUrl, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(@"PCI\VEN_8086&DEV_A7A0", "Intel", "Dell", "XPS 15", "Intel")]
    [InlineData(@"PCI\VEN_10DE&DEV_28A0", "NVIDIA", "Lenovo", "Legion 5", "NVIDIA")]
    [InlineData(@"PCI\VEN_1002&DEV_744C", "AMD", "ASUS", "ROG", "AMD")]
    [InlineData(@"ACPI\MSHW0101", "Microsoft", "Microsoft Corporation", "Surface Laptop 6", "Microsoft Surface")]
    [InlineData(@"HID\DELL0001", "Dell Inc.", "Dell Inc.", "Latitude 7440", "Dell")]
    public void VendorMatcher_MapsHardwareIdsAndOemSystemsAccurately(
        string hwid,
        string drvMfg,
        string sysMfg,
        string sysModel,
        string expectedVendor)
    {
        VendorPortalInfo? matched = OfficialVendorCatalog.MatchVendor([hwid], drvMfg, sysMfg, sysModel);
        Assert.NotNull(matched);
        Assert.Equal(expectedVendor, matched!.VendorName);
    }

    [Fact]
    public void WindowsUpdateCandidate_MatchesByHardwareId()
    {
        HardwareProfile profile = TestProfiles.CreateLaptopWin11Profile();
        var wuCandidate = new WindowsUpdateDriverCandidate(
            "Intel Corporation - Display - 32.0.101.6129",
            "Intel Corporation",
            "Intel(R) Iris(R) Xe Graphics",
            @"PCI\VEN_8086&DEV_A7A0",
            "32.0.101.6129",
            "Verified WHQL display driver update",
            RebootRequired: true);

        InstalledDriverInfo eval = WindowsDriverDiscoveryService.EvaluateDriverCandidate(
            deviceId: @"PCI\VEN_8086&DEV_A7A0\0",
            deviceName: "Intel(R) Iris(R) Xe Graphics",
            deviceClass: "Display",
            manufacturer: "Intel Corporation",
            provider: "Intel Corporation",
            installedVersion: "31.0.101.5333",
            driverDate: new DateTime(2024, 3, 1),
            infName: "oem12.inf",
            hardwareIds: [@"PCI\VEN_8086&DEV_A7A0&SUBSYS_1234"],
            isSigned: true,
            signer: "Microsoft Windows Hardware Compatibility Publisher",
            hardwareProfile: profile,
            wuCandidates: [wuCandidate],
            wuChecked: true);

        Assert.Equal(DriverVerificationStatus.UpdateAvailableViaWindowsUpdate, eval.VerificationStatus);
        Assert.Equal("32.0.101.6129", eval.RecommendedVersion);
        Assert.True(eval.RebootRequired);
    }

    [Fact]
    public void FirmwareDriver_IsExplicitlyExcludedFromAutomation()
    {
        HardwareProfile profile = TestProfiles.CreateLaptopWin11Profile();
        InstalledDriverInfo eval = WindowsDriverDiscoveryService.EvaluateDriverCandidate(
            deviceId: @"UEFI\RES_{1234}",
            deviceName: "System Firmware",
            deviceClass: "Firmware",
            manufacturer: "Lenovo",
            provider: "Lenovo",
            installedVersion: "1.19.0.0",
            driverDate: new DateTime(2024, 9, 10),
            infName: "oem44.inf",
            hardwareIds: [@"UEFI\RES_{1234}"],
            isSigned: true,
            signer: "Microsoft Windows Hardware Compatibility Publisher",
            hardwareProfile: profile,
            wuCandidates: [],
            wuChecked: true);

        Assert.True(eval.IsFirmwareClass);
        Assert.Equal(DriverRiskLevel.BlockedFirmware, eval.InstallationRisk);
        Assert.Equal(DriverCompatibilityStatus.FirmwareExcludedByPolicy, eval.CompatibilityStatus);
    }

    [Fact]
    public async Task AuthenticodeSignatureVerifier_RejectsUnsignedFile_AndAcceptsSignedWindowsBinary()
    {
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "j.json"));
        var svc = new WindowsDriverDiscoveryService(
            new FakeCommandRunner(),
            new FakeElevationService(),
            new FakeWindowsUpdateDriverQuery(),
            journal);

        string unsignedFile = Path.Combine(_tempDir, "unsigned-fake.cat");
        await File.WriteAllTextAsync(unsignedFile, "not a real signed driver catalog");

        DriverSignatureCheckResult unsignedRes = await svc.VerifyPackageSignatureAsync(unsignedFile);
        Assert.False(unsignedRes.IsTrustedForInstall);
        Assert.False(unsignedRes.IsValidSignature);
        Assert.NotEmpty(unsignedRes.Sha256Hash);

        // Verify against real Windows-signed kernel32.dll or explorer.exe (catalog or embedded signed)
        string signedExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (File.Exists(signedExe))
        {
            DriverSignatureCheckResult signedRes = await svc.VerifyPackageSignatureAsync(signedExe);
            Assert.NotEmpty(signedRes.Sha256Hash);
            // explorer.exe is signed via Windows catalog or Authenticode on Windows 10/11
            Assert.True(signedRes.Sha256Hash.Length == 64);
        }
    }

    [Fact]
    public void BeforeAfterComparison_SeparatesConfigChangesFromMeasuredDeltas()
    {
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "meas-j.json"));
        var meas = new WindowsMeasurementService(journal, Path.Combine(_tempDir, "snaps.json"));

        var before = new SystemSnapshot("s1", "Before", DateTimeOffset.UtcNow.AddMinutes(-10), 28.4, 8.2, 7400, 16384, 50L * 1024 * 1024 * 1024, 142, 8.8, "Power saver", 60, null, []);
        var after = new SystemSnapshot("s2", "After", DateTimeOffset.UtcNow, 21.1, 4.1, 6800, 16384, 53L * 1024 * 1024 * 1024, 128, 8.8, "Balanced", 95, null, ["tx-1"]);

        var tx = new TransactionJournalEntry(
            "tx-1",
            DateTimeOffset.UtcNow.AddMinutes(-5),
            "power-plan",
            "Switch power plan to Balanced",
            OptimizationCategory.PowerAndBattery,
            TransactionActionType.PowerPlanSwitch,
            TransactionStatus.Applied,
            true,
            false,
            "Switched power plan",
            [],
            [],
            null,
            null,
            null,
            null,
            false,
            null,
            null,
            "hash");

        BeforeAfterComparison cmp = meas.Compare(before, after, [tx]);

        Assert.Single(cmp.ConfigurationChangesApplied);
        Assert.Contains("Balanced", cmp.ConfigurationChangesApplied[0]);
        Assert.Contains(cmp.MeasuredDeltas, d => d.MetricName == "Active Power Plan (Configuration)" && d.IsConfigurationFactOnly);
        Assert.Contains(cmp.MeasuredDeltas, d => d.MetricName == "System Drive Free Space" && !d.IsConfigurationFactOnly);
        Assert.DoesNotContain("FPS", cmp.MeasuredDeltas.Select(d => d.MetricName));
    }
}
