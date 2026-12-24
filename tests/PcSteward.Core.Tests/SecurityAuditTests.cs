using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using PcSteward.Core.Models;
using PcSteward.Core.Security;
using PcSteward.Core.Services;
using Xunit;

namespace PcSteward.Core.Tests;

/// <summary>
/// Adversarial security, bypass-resistance, static invariant, dependency, and rollback reliability
/// audit test suite for PC Steward.
/// </summary>
public sealed class SecurityAuditTests : IDisposable
{
    private readonly string _tempDir;
    private readonly List<string> _junctionsToRemove = [];

    public SecurityAuditTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "pc-steward-sec-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        foreach (string junction in _junctionsToRemove)
        {
            try
            {
                if (Directory.Exists(junction))
                {
                    Directory.Delete(junction, recursive: false);
                }
            }
            catch
            {
            }
        }

        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    // -------------------------------------------------------------------------
    // 1. Administrator permissions, manifest & process execution safety
    // -------------------------------------------------------------------------

    [Fact]
    public void AppManifest_RequestsStandardUserAsInvoker_AndNoUiAccess()
    {
        string repoRoot = LocateRepositoryRoot();
        string manifestPath = Path.Combine(repoRoot, "src", "PcSteward.App", "app.manifest");
        Assert.True(File.Exists(manifestPath), $"Manifest not found at {manifestPath}");

        XDocument doc = XDocument.Load(manifestPath);
        XElement? execLevel = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "requestedExecutionLevel");
        Assert.NotNull(execLevel);
        Assert.Equal("asInvoker", execLevel!.Attribute("level")?.Value);
        Assert.Equal("false", execLevel.Attribute("uiAccess")?.Value);
    }

    [Theory]
    [InlineData("--page overview & calc.exe")]
    [InlineData("--page overview | powershell")]
    [InlineData("--page overview; whoami")]
    [InlineData("--page overview\n--evil")]
    [InlineData("--page overview $(evil)")]
    public void ElevationService_RejectsMaliciousRelaunchArguments(string badArgs)
    {
        var elev = new WindowsElevationService();
        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => elev.TryRelaunchElevated(badArgs));
        Assert.Equal("SEC-ELEV-001", ex.PolicyRule);
    }

    [Fact]
    public void ElevationService_RejectsOversizedRelaunchArguments()
    {
        var elev = new WindowsElevationService();
        string oversized = new('a', 300);
        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => elev.TryRelaunchElevated(oversized));
        Assert.Equal("SEC-ELEV-001", ex.PolicyRule);
    }

    [Theory]
    [InlineData("powercfg.exe")]
    [InlineData("pnputil.exe")]
    public void SystemCommandRunner_ResolvesAllowlistedToolsStrictlyFromSystem32(string tool)
    {
        string resolved = WindowsSystemCommandRunner.ResolveTrustedSystemBinaryPath(tool);
        string expected = Path.Combine(Environment.SystemDirectory, tool);
        Assert.Equal(expected, resolved, ignoreCase: true);
    }

    [Theory]
    [InlineData("cmd.exe")]
    [InlineData("powershell.exe")]
    [InlineData("reg.exe")]
    [InlineData(@"C:\Temp\powercfg.exe")]
    [InlineData(@".\powercfg.exe")]
    [InlineData(@"..\pnputil.exe")]
    [InlineData("sub\\powercfg.exe")]
    public void SystemCommandRunner_BlocksNonAllowlistedOrPlantedExecutables(string badExe)
    {
        Assert.Throws<SecurityPolicyViolationException>(
            () => WindowsSystemCommandRunner.ResolveTrustedSystemBinaryPath(badExe));
    }

    [Fact]
    public async Task SystemCommandRunner_RejectsNulByteInArguments()
    {
        var runner = new WindowsSystemCommandRunner();
        SecurityPolicyViolationException ex = await Assert.ThrowsAsync<SecurityPolicyViolationException>(
            () => runner.RunAsync("powercfg.exe", ["/list\0evil"]));
        Assert.Equal("SEC-PROC-004", ex.PolicyRule);
    }

    // -------------------------------------------------------------------------
    // 2. Driver discovery, INF firmware bypass resistance, catalog & backup
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("[Version]\nSignature=\"$WINDOWS NT$\"\nClass=Firmware\nCatalogFile=fw.cat", "SEC-DRV-003")]
    [InlineData("[Version]\nSignature=\"$WINDOWS NT$\"\nClass = SystemFirmware\nCatalogFile=fw.cat", "SEC-DRV-003")]
    [InlineData("[Version]\nSignature=\"$WINDOWS NT$\"\nClass = \"BIOS\"\nCatalogFile=fw.cat", "SEC-DRV-003")]
    [InlineData("[Version]\nSignature=\"$WINDOWS NT$\"\nClass = UEFI\nCatalogFile=fw.cat", "SEC-DRV-003")]
    [InlineData("[Version]\nSignature=\"$WINDOWS NT$\"\nClass=System\nClassGuid={f2e7dd72-6468-4e36-b6f1-6488f42c1b52}\nCatalogFile=fw.cat", "SEC-DRV-004")]
    [InlineData("[Version]\nClass=System\n[Models]\n%Dev%=Install, UEFI\\RES_{11223344-5566-7788-99AA-BBCCDDEEFF00}", "SEC-DRV-004")]
    public async Task DriverInstall_BlocksDisguisedFirmwareInsideInfContents_EvenWhenDeviceClassIsSystem(
        string infContent,
        string expectedPolicyRule)
    {
        string pkgDir = Path.Combine(_tempDir, "fw-pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pkgDir);
        string infPath = Path.Combine(pkgDir, "disguised.inf");
        await File.WriteAllTextAsync(infPath, infContent, Encoding.Unicode); // UTF-16 LE like real Windows INFs

        var commands = new FakeCommandRunner();
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, $"j-{Guid.NewGuid():N}.json"));
        var svc = new WindowsDriverDiscoveryService(
            commands,
            new FakeElevationService { IsElevated = true },
            new FakeWindowsUpdateDriverQuery(),
            journal);

        InstalledDriverInfo disguisedTarget = CreateNonFirmwareDriverInfo(deviceClass: "System", deviceName: "Generic Device");

        SecurityPolicyViolationException ex = await Assert.ThrowsAsync<SecurityPolicyViolationException>(
            () => svc.InstallVerifiedDriverPackageAsync(disguisedTarget, infPath, _tempDir, userConfirmed: true));

        Assert.Equal(expectedPolicyRule, ex.PolicyRule);
        Assert.Empty(commands.RecordedCalls);
    }

    [Fact]
    public void InfFirmwareInspector_AllowsSafeInfWithFirmwareMentionedOnlyInComments()
    {
        const string safeInf = """
            ; Note: This is NOT Class=Firmware
            [Version]
            Signature="$WINDOWS NT$"
            Class=Display
            ClassGuid={4d36e968-e325-11ce-bfc1-08002be10318}
            CatalogFile=display.cat
            """;

        SecurityPolicyGuard.EnsureInfContentIsNotFirmware(safeInf, "display.inf");
        IReadOnlyList<string> cats = SecurityPolicyGuard.ExtractDeclaredCatalogFiles(safeInf);
        Assert.Single(cats);
        Assert.Equal("display.cat", cats[0]);
    }

    [Theory]
    [InlineData("CatalogFile = ..\\..\\Windows\\System32\\CatRoot\\fake.cat")]
    [InlineData("CatalogFile.NTamd64 = C:\\Windows\\evil.cat")]
    [InlineData("CatalogFile = subdir/driver.cat")]
    [InlineData("CatalogFile = driver.cat:ads")]
    [InlineData("CatalogFile = driver.exe")]
    public void InfCatalogParser_RejectsPathTraversalAndUnsafeCatalogReferences(string catalogLine)
    {
        string inf = $"[Version]\nSignature=\"$WINDOWS NT$\"\nClass=Net\n{catalogLine}\n";
        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.ExtractDeclaredCatalogFiles(inf));
        Assert.Equal("SEC-DRV-006", ex.PolicyRule);
    }

    [Fact]
    public async Task DriverInstall_BlocksUnconfirmedAndNonInfExecutableInstallers()
    {
        string exePath = Path.Combine(_tempDir, "driver-setup.exe");
        await File.WriteAllTextAsync(exePath, "MZ fake installer");

        var commands = new FakeCommandRunner();
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, $"j-{Guid.NewGuid():N}.json"));
        var svc = new WindowsDriverDiscoveryService(
            commands,
            new FakeElevationService { IsElevated = true },
            new FakeWindowsUpdateDriverQuery(),
            journal);

        InstalledDriverInfo target = CreateNonFirmwareDriverInfo();

        DriverUpdateResult unconfirmed = await svc.InstallVerifiedDriverPackageAsync(target, exePath, _tempDir, userConfirmed: false);
        Assert.False(unconfirmed.Succeeded);
        Assert.Contains("approval", unconfirmed.Message, StringComparison.OrdinalIgnoreCase);

        DriverUpdateResult blockedExe = await svc.InstallVerifiedDriverPackageAsync(target, exePath, _tempDir, userConfirmed: true);
        Assert.False(blockedExe.Succeeded);
        Assert.Contains(".inf", blockedExe.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(commands.RecordedCalls);
    }

    [Fact]
    public async Task DriverInstall_BlocksForgedInfPairedWithRealSignedWindowsCatalog_AndVerifiesAuthenticDriverStorePair()
    {
        // Locate a real signed OEM/inbox driver pair (.inf + .cat) in Windows DriverStore (read-only)
        (string realInf, string realCat)? pair = FindRealDriverStoreInfCatPair();
        Assert.NotNull(pair);

        var commands = new FakeCommandRunner();
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, $"j-{Guid.NewGuid():N}.json"));
        var svc = new WindowsDriverDiscoveryService(
            commands,
            new FakeElevationService { IsElevated = true },
            new FakeWindowsUpdateDriverQuery(),
            journal);

        // 1. Authentic pair must verify both .cat Authenticode signature and cryptographic INF-to-CAT attestation
        DriverSignatureCheckResult catSig = await svc.VerifyPackageSignatureAsync(pair.Value.realCat);
        Assert.True(catSig.IsValidSignature, $"Expected valid signature on {pair.Value.realCat}: {catSig.StatusMessage}");
        Assert.True(catSig.IsTrustedForInstall);
        Assert.NotEqual("Unsigned", catSig.SignerSubject);
        Assert.True(
            WindowsDriverDiscoveryService.VerifyInfAttestedByCatalog(pair.Value.realInf, pair.Value.realCat),
            $"Expected authentic INF '{pair.Value.realInf}' to be attested by '{pair.Value.realCat}'.");

        // 2. Forged INF paired with a copied authentic signed .cat MUST be rejected!
        string attackDir = Path.Combine(_tempDir, "catalog-swap-attack");
        Directory.CreateDirectory(attackDir);
        string copiedCatName = Path.GetFileName(pair.Value.realCat);
        string copiedCatPath = Path.Combine(attackDir, copiedCatName);
        File.Copy(pair.Value.realCat, copiedCatPath, overwrite: true);

        string forgedInfPath = Path.Combine(attackDir, "forged.inf");
        await File.WriteAllTextAsync(forgedInfPath, $$"""
            [Version]
            Signature="$WINDOWS NT$"
            Class=Net
            ClassGuid={4d36e972-e325-11ce-bfc1-08002be10318}
            CatalogFile={{copiedCatName}}
            ; Malicious tampered payload
            """);

        DriverUpdateResult attackResult = await svc.InstallVerifiedDriverPackageAsync(
            CreateNonFirmwareDriverInfo(),
            forgedInfPath,
            _tempDir,
            userConfirmed: true);

        Assert.False(attackResult.Succeeded);
        Assert.Contains("not attested", attackResult.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(commands.RecordedCalls);
    }

    [Fact]
    public async Task DriverInstall_AbortsWhenMandatoryPreInstallBackupFails()
    {
        (string realInf, string realCat)? pair = FindRealDriverStoreInfCatPair();
        Assert.NotNull(pair);

        // Copy authentic signed pair to a clean directory so signature & catalog attestation succeed
        string validPkgDir = Path.Combine(_tempDir, "valid-signed-pkg");
        Directory.CreateDirectory(validPkgDir);
        string infCopy = Path.Combine(validPkgDir, Path.GetFileName(pair.Value.realInf));
        string catCopy = Path.Combine(validPkgDir, Path.GetFileName(pair.Value.realCat));
        File.Copy(pair.Value.realInf, infCopy, overwrite: true);
        File.Copy(pair.Value.realCat, catCopy, overwrite: true);

        var commands = new FakeCommandRunner
        {
            Handler = (_, args) =>
            {
                if (args.Contains("/export-driver"))
                {
                    return new CommandExecutionResult(1, string.Empty, "Simulated backup export failure");
                }
                return new CommandExecutionResult(0, "OK", string.Empty);
            }
        };

        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, $"j-{Guid.NewGuid():N}.json"));
        var svc = new WindowsDriverDiscoveryService(
            commands,
            new FakeElevationService { IsElevated = true },
            new FakeWindowsUpdateDriverQuery(),
            journal);

        DriverUpdateResult result = await svc.InstallVerifiedDriverPackageAsync(
            CreateNonFirmwareDriverInfo(infName: "oem12.inf"),
            infCopy,
            Path.Combine(_tempDir, "backups"),
            userConfirmed: true);

        Assert.False(result.Succeeded);
        Assert.Contains("mandatory pre-install driver backup failed", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(commands.RecordedCalls, c => c.Args.Contains("/add-driver"));
    }

    [Fact]
    public async Task DriverInstall_SucceedsAfterSignatureCatalogAndBackup_LogsJournal_AndRollsBack()
    {
        (string realInf, string realCat)? pair = FindRealDriverStoreInfCatPair();
        Assert.NotNull(pair);

        string validPkgDir = Path.Combine(_tempDir, "valid-e2e-pkg");
        Directory.CreateDirectory(validPkgDir);
        string infCopy = Path.Combine(validPkgDir, Path.GetFileName(pair.Value.realInf));
        string catCopy = Path.Combine(validPkgDir, Path.GetFileName(pair.Value.realCat));
        File.Copy(pair.Value.realInf, infCopy, overwrite: true);
        File.Copy(pair.Value.realCat, catCopy, overwrite: true);

        var commands = new FakeCommandRunner
        {
            Handler = (_, args) =>
            {
                if (args.Length >= 3 && args[0] == "/export-driver")
                {
                    // Simulate pnputil exporting the existing driver package to the backup folder
                    string exportDir = args[2];
                    Directory.CreateDirectory(exportDir);
                    File.WriteAllText(Path.Combine(exportDir, "oem12.inf"), "[Version]\nSignature=\"$WINDOWS NT$\"\nClass=Net\n");
                    return new CommandExecutionResult(0, "Exported driver package.", string.Empty);
                }

                return new CommandExecutionResult(0, "Driver package installed.", string.Empty);
            }
        };

        var registry = new InMemoryRegistryAccessor();
        var elevation = new FakeElevationService { IsElevated = true };
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "drv-e2e-j.json"));
        var drivers = new WindowsDriverDiscoveryService(commands, elevation, new FakeWindowsUpdateDriverQuery(), journal);
        var engine = new SafeOptimizationEngine(
            registry,
            journal,
            elevation,
            new FakeRestorePointService(),
            new WindowsStartupManagerService(registry, elevation, journal),
            new WindowsPowerBatteryService(commands, journal, elevation),
            drivers);

        DriverUpdateResult installRes = await drivers.InstallVerifiedDriverPackageAsync(
            CreateNonFirmwareDriverInfo(infName: "oem12.inf"),
            infCopy,
            Path.Combine(_tempDir, "drv-backups"),
            userConfirmed: true);

        Assert.True(installRes.Succeeded, installRes.Message);
        Assert.NotNull(installRes.BackupRecord);
        Assert.True(installRes.BackupRecord!.Success);

        // Verify DriverInstall entry recorded in journal with valid SHA-256 hash
        IReadOnlyList<TransactionJournalEntry> entries = await journal.GetEntriesAsync();
        TransactionJournalEntry installTx = Assert.Single(entries, e => e.ActionType == TransactionActionType.DriverInstall);
        Assert.True(journal.VerifyEntryIntegrity(installTx));

        // Roll back the DriverInstall transaction through SafeOptimizationEngine
        RollbackResult rb = await engine.RollbackTransactionAsync(installTx.TransactionId);
        Assert.True(rb.Succeeded, rb.Message);
        Assert.Equal(TransactionStatus.RolledBack, rb.UpdatedEntry!.Status);
        Assert.Contains(commands.RecordedCalls, c => c.Args.Contains(installRes.BackupRecord.ExportedInfPath!));
    }

    [Theory]
    [InlineData("-evil.inf")]
    [InlineData(@"..\evil.inf")]
    [InlineData("oem..12.inf")]
    [InlineData("notaninf.exe")]
    public async Task DriverBackup_RejectsUnsafeInfNames(string badInfName)
    {
        var commands = new FakeCommandRunner();
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, $"j-{Guid.NewGuid():N}.json"));
        var svc = new WindowsDriverDiscoveryService(
            commands,
            new FakeElevationService { IsElevated = true },
            new FakeWindowsUpdateDriverQuery(),
            journal);

        DriverBackupRecord rec = await svc.BackupDriverAsync(
            CreateNonFirmwareDriverInfo(infName: badInfName),
            Path.Combine(_tempDir, "backups"));

        Assert.False(rec.Success);
        Assert.Empty(commands.RecordedCalls);
    }

    [Theory]
    [InlineData("https://attacker@www.intel.com/drivers", "SEC-NET-005")]
    [InlineData("https://www.intel.com:8443/drivers", "SEC-NET-006")]
    [InlineData("https://www.intel.com./drivers", "SEC-NET-004")]
    [InlineData("http://www.nvidia.com/drivers", "SEC-NET-002")]
    [InlineData("https://127.0.0.1/driver.inf", "SEC-NET-003")]
    [InlineData("https://www.intel.com.attacker.example/driver", "SEC-NET-004")]
    [InlineData("https://driverpack.io/en", "SEC-NET-004")]
    [InlineData("https://www.intel.com/drivers\r\nHost: evil.com", "SEC-NET-001")]
    public void OfficialDriverUrl_BlocksAdversarialUrlBypasses(string url, string expectedRule)
    {
        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureOfficialDriverUrl(url));
        Assert.Equal(expectedRule, ex.PolicyRule);
    }

    // -------------------------------------------------------------------------
    // 3. Registry guard normalization bypasses, strict allowlist & lossless codec
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(@"SOFTWARE\\Policies\\Microsoft\\Windows Defender", "SomeVal", "SEC-REG-001")]
    [InlineData(@"\\\SOFTWARE\\Microsoft\\Windows Defender\\Real-Time Protection", "SomeVal", "SEC-REG-001")]
    [InlineData(@"SOFTWARE/Policies/Microsoft/Windows Defender", "SomeVal", "SEC-REG-001")]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Windows Defender", "SomeVal", "SEC-REG-001")]
    [InlineData(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "SomeVal", "SEC-REG-001")]
    [InlineData(@"SYSTEM\ControlSet001\Services\WinDefend", "Start", "SEC-REG-001")]
    [InlineData(@"SYSTEM\ControlSet002\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", "SEC-REG-001")]
    [InlineData(@"SYSTEM\ControlSet001\Services\SharedAccess\Parameters\FirewallPolicy\DomainProfile", "EnableFirewall", "SEC-REG-001")]
    [InlineData(@"SOFTWARE\WOW6432Node\Policies\Microsoft\Windows Defender", "SomeVal", "SEC-REG-001")]
    [InlineData(@"SOFTWARE\Microsoft\Windows Defender ", "SomeVal", "SEC-REG-001")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\FVE", "UseAdvancedStartup", "SEC-REG-001")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender SmartScreen", "ConfigureAppInstallControl", "SEC-REG-001")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppHost", "EnableWebContentEvaluation", "SEC-REG-001")]
    [InlineData(@"SYSTEM\CurrentControlSet\Control\Lsa", "RunAsPPL", "SEC-REG-001")]
    [InlineData(@"Software\Microsoft\GameBar", " DisableAntiSpyware ", "SEC-REG-002")]
    [InlineData(@"Software\Microsoft\GameBar", "EnableLUA ", "SEC-REG-002")]
    [InlineData(@"Software\Microsoft\GameBar", "TamperProtection", "SEC-REG-002")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "SecurityHealth", "SEC-REG-002")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "WindowsDefenderTray", "SEC-REG-002")]
    [InlineData(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\notepad.exe", "Debugger", "SEC-REG-003")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "ArbitraryPersistence", "SEC-REG-003")]
    [InlineData(@"SYSTEM\CurrentControlSet\Control\SafeBoot", "AlternateShell", "SEC-REG-003")]
    [InlineData(@"Software\\Microsoft\\GameBar", "AutoGameModeEnabled", "SEC-REG-004")]
    [InlineData(@"Software/Microsoft/GameBar", "AutoGameModeEnabled", "SEC-REG-004")]
    [InlineData(@"Software\Microsoft\..\GameBar", "AutoGameModeEnabled", "SEC-REG-004")]
    public void RegistryGuard_BlocksAllNormalizationBypassesSecurityKeysAndUnallowlistedPaths(
        string subKey,
        string valueName,
        string expectedPolicyRule)
    {
        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureRegistryWriteAllowed(subKey, valueName));
        Assert.Equal(expectedPolicyRule, ex.PolicyRule);
    }

    [Fact]
    public async Task RegistryRollback_LosslesslyRestoresBinaryMultiStringAndExpandStringPreStates()
    {
        var registry = new InMemoryRegistryAccessor();
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "codec-journal.json"));
        var elevation = new FakeElevationService { IsElevated = true };
        var commands = new FakeCommandRunner();
        var startup = new WindowsStartupManagerService(registry, elevation, journal);
        var power = new WindowsPowerBatteryService(commands, journal, elevation);
        var drivers = new WindowsDriverDiscoveryService(commands, elevation, new FakeWindowsUpdateDriverQuery(), journal);
        var engine = new SafeOptimizationEngine(registry, journal, elevation, new FakeRestorePointService(), startup, power, drivers);

        // Seed unusual pre-existing value kinds on allowlisted keys to verify lossless codec round-trip
        byte[] origBinary = [0xDE, 0xAD, 0xBE, 0xEF, 0x01];
        string[] origMulti = ["LineOne", "LineTwo=Value"];
        const string origExpand = @"%SystemRoot%\system32";

        const string policyKey = @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy";
        registry.Seed(RegistryHive.CurrentUser, policyKey, "01", origBinary, RegistryValueKind.Binary);
        registry.Seed(RegistryHive.CurrentUser, policyKey, "04", origMulti, RegistryValueKind.MultiString);
        registry.Seed(RegistryHive.CurrentUser, policyKey, "32", origExpand, RegistryValueKind.ExpandString);

        OptimizationApplyResult apply = await engine.ApplyAsync("opt-storage-sense-enable", TestProfiles.CreateLaptopWin11Profile(), userConfirmed: true);
        Assert.True(apply.Succeeded);

        RollbackResult rb = await engine.RollbackTransactionAsync(apply.JournalEntry!.TransactionId);
        Assert.True(rb.Succeeded);

        RegistryReadResult r01 = registry.ReadValue(RegistryHive.CurrentUser, policyKey, "01");
        Assert.Equal(RegistryValueKind.Binary, r01.Kind);
        Assert.Equal(origBinary, (byte[])r01.Value!);

        RegistryReadResult r04 = registry.ReadValue(RegistryHive.CurrentUser, policyKey, "04");
        Assert.Equal(RegistryValueKind.MultiString, r04.Kind);
        Assert.Equal(origMulti, (string[])r04.Value!);

        RegistryReadResult r32 = registry.ReadValue(RegistryHive.CurrentUser, policyKey, "32");
        Assert.Equal(RegistryValueKind.ExpandString, r32.Kind);
        Assert.Equal(origExpand, (string)r32.Value!);
    }

    // -------------------------------------------------------------------------
    // 4. File deletion, NTFS junction traversal, ADS, UNC & caller injection
    // -------------------------------------------------------------------------

    [Fact]
    public void CleanupPathGuard_BlocksIntermediateDirectoryJunctionTraversal()
    {
        string allowedTempRoot = Path.Combine(_tempDir, "allowed-temp");
        string outsideSecretDir = Path.Combine(_tempDir, "outside-secret-target");
        Directory.CreateDirectory(allowedTempRoot);
        Directory.CreateDirectory(outsideSecretDir);

        string secretFile = Path.Combine(outsideSecretDir, "important.txt");
        File.WriteAllText(secretFile, "do not delete");

        // Create a real NTFS directory junction inside allowedTempRoot pointing to outsideSecretDir
        string junctionPath = Path.Combine(allowedTempRoot, "sneaky-junction");
        CreateNtfsJunction(junctionPath, outsideSecretDir);
        _junctionsToRemove.Add(junctionPath);

        string candidateThroughJunction = Path.Combine(junctionPath, "important.txt");
        Assert.True(File.Exists(candidateThroughJunction));

        // Leaf file itself does NOT have ReparsePoint attribute — guard MUST walk intermediate dirs!
        Assert.Equal(0, (int)(File.GetAttributes(candidateThroughJunction) & FileAttributes.ReparsePoint));

        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureSafeCleanupPath(candidateThroughJunction, [allowedTempRoot]));
        Assert.Equal("SEC-FS-003", ex.PolicyRule);
    }

    [Theory]
    [InlineData(@"\\server\share\temp\file.tmp", "SEC-FS-004")]
    [InlineData(@"\\?\C:\Windows\Temp\file.tmp", "SEC-FS-004")]
    [InlineData(@"\\.\C:\Windows\Temp\file.tmp", "SEC-FS-004")]
    public void CleanupPathGuard_BlocksUncDeviceAndExtendedPaths(string badPath, string expectedRule)
    {
        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureSafeCleanupPath(badPath, [_tempDir]));
        Assert.Equal(expectedRule, ex.PolicyRule);
    }

    [Fact]
    public void CleanupPathGuard_BlocksAlternateDataStreamsSystemDirsAndPcStewardJournalDir()
    {
        string adsPath = Path.Combine(_tempDir, "file.tmp:hiddenStream");
        SecurityPolicyViolationException adsEx = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureSafeCleanupPath(adsPath, [_tempDir]));
        Assert.Equal("SEC-FS-004", adsEx.PolicyRule);

        string sys32File = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        SecurityPolicyViolationException sysEx = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureSafeCleanupPath(sys32File, [Environment.SystemDirectory]));
        Assert.Equal("SEC-FS-001", sysEx.PolicyRule);

        string pcStewardDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcSteward");
        string journalFile = Path.Combine(pcStewardDir, "journal.json");
        SecurityPolicyViolationException journalEx = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureSafeCleanupPath(journalFile, [pcStewardDir]));
        Assert.Equal("SEC-FS-001", journalEx.PolicyRule);
    }

    [Fact]
    public async Task StorageCleanup_RejectsUnconfirmedUnknownAndCallerInjectedPaths_AndHandlesLockedAndRecentFiles()
    {
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "cleanup-journal.json"));
        var elevation = new FakeElevationService { IsElevated = false };
        var storage = new WindowsStorageAnalyzerService(journal, elevation);

        // 1. Unconfirmed cleanup MUST do nothing
        string subTemp = Path.Combine(_tempDir, "safe-sub");
        Directory.CreateDirectory(subTemp);
        string oldSafeFile = Path.Combine(subTemp, "old-cache.tmp");
        string recentFile = Path.Combine(subTemp, "active-installer.tmp");
        string lockedFile = Path.Combine(subTemp, "locked-cache.tmp");
        File.WriteAllText(oldSafeFile, "old data");
        File.WriteAllText(recentFile, "fresh data");
        File.WriteAllText(lockedFile, "locked data");
        File.SetLastWriteTimeUtc(oldSafeFile, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(lockedFile, DateTime.UtcNow.AddHours(-2));

        var validCat = new CleanupCategory("user-temp", "User Temp", "Desc", [subTemp], 3, 30, false, true, "Safe", 0);

        CleanupExecutionResult unconfirmed = await storage.ExecuteConfirmedCleanupAsync([validCat], userConfirmed: false);
        Assert.Equal(0, unconfirmed.FilesDeleted);
        Assert.True(File.Exists(oldSafeFile));

        // 2. Caller-injected arbitrary non-temp directory disguised under "user-temp" MUST be blocked
        string system32 = Environment.SystemDirectory;
        var forgedTargetCat = new CleanupCategory("user-temp", "Forged", "Desc", [system32], 1, 10, false, true, "Fake", 0);
        var unknownCat = new CleanupCategory("malicious-custom", "Unknown", "Desc", [subTemp], 1, 10, false, true, "Fake", 0);
        var forgedWinTemp = new CleanupCategory("windows-temp", "WinTemp", "Desc", [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")], 1, 10, RequiresElevation: false, true, "Fake", 0);

        CleanupExecutionResult blockedRes = await storage.ExecuteConfirmedCleanupAsync(
            [forgedTargetCat, unknownCat, forgedWinTemp],
            userConfirmed: true);

        Assert.Equal(0, blockedRes.FilesDeleted);
        Assert.True(blockedRes.FilesSkippedByPolicy >= 2);
        Assert.Contains(blockedRes.Warnings, w => w.Contains("Administrator", StringComparison.OrdinalIgnoreCase));

        // 3. Valid confirmed cleanup deletes ONLY old unlocked file, skips recent & locked safely
        using (FileStream lockHandle = File.Open(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            CleanupExecutionResult exec = await storage.ExecuteConfirmedCleanupAsync([validCat], userConfirmed: true);
            Assert.Equal(1, exec.FilesDeleted);
            Assert.Equal(2, exec.FilesSkippedLocked); // 1 recent + 1 locked
            Assert.False(File.Exists(oldSafeFile));
            Assert.True(File.Exists(recentFile));
            Assert.True(File.Exists(lockedFile));
            Assert.NotNull(exec.JournalEntry);
            Assert.False(exec.JournalEntry!.IsReversible);
            Assert.Equal(TransactionStatus.NonReversibleCompleted, exec.JournalEntry.Status);
        }
    }

    // -------------------------------------------------------------------------
    // 5. Service & Startup protection invariants
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("MDCoreSvc")]
    [InlineData("Appinfo")]
    [InlineData("BDESVC")]
    [InlineData("TBS")]
    [InlineData("SgrmBroker")]
    [InlineData("WebThreatDefSvc")]
    [InlineData("WebThreatDefUserSvc")]
    [InlineData("WebThreatDefUserSvc_4a3b2")]
    [InlineData(" WinDefend ")]
    public void ServiceGuard_BlocksExpandedProtectedServicesAndPerUserInstances(string serviceName)
    {
        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureServiceModificationAllowed(serviceName));
        Assert.Equal("SEC-SVC-001", ex.PolicyRule);
    }

    [Fact]
    public async Task StartupManager_BlocksCraftedNonStartupKey_SecurityHealthValueName_AndSpoofedElevationFlag()
    {
        var registry = new InMemoryRegistryAccessor();
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "startup-sec-j.json"));
        var elevation = new FakeElevationService { IsElevated = false };
        var startup = new WindowsStartupManagerService(registry, elevation, journal);

        // 1. Disguised ValueName = SecurityHealth with benign Display Name
        var disguisedSec = new StartupEntry(
            "id1", "BenignApp", @"C:\Apps\foo.exe", "HKCU", "Current User", true, "Vendor", false, "",
            RequiresElevationToToggle: false, RegistryHive.CurrentUser.ToString(),
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
            ValueName: "SecurityHealth", IsScheduledTask: false);

        OptimizationApplyResult secRes = await startup.SetStartupEntryEnabledAsync(disguisedSec, enable: false, userConfirmed: true);
        Assert.False(secRes.Succeeded);
        Assert.Contains("security policy", secRes.Message, StringComparison.OrdinalIgnoreCase);

        // 2. Crafted ApprovedSubKeyPath targeting arbitrary key
        var badSubKey = disguisedSec with
        {
            ValueName = "SomeApp",
            ApprovedSubKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"
        };
        OptimizationApplyResult keyRes = await startup.SetStartupEntryEnabledAsync(badSubKey, enable: false, userConfirmed: true);
        Assert.False(keyRes.Succeeded);
        Assert.Contains("StartupApproved", keyRes.Message, StringComparison.OrdinalIgnoreCase);

        // 3. HKLM entry with spoofed RequiresElevationToToggle = false MUST still require elevation
        var spoofedHklm = disguisedSec with
        {
            ValueName = "SomeApp",
            RegistryHive = RegistryHive.LocalMachine.ToString(),
            RequiresElevationToToggle = false
        };
        OptimizationApplyResult elevRes = await startup.SetStartupEntryEnabledAsync(spoofedHklm, enable: false, userConfirmed: true);
        Assert.False(elevRes.Succeeded);
        Assert.True(elevRes.RequiresElevation);
    }

    // -------------------------------------------------------------------------
    // 6. Power scheme GUID & rollback integrity
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("{381b4222-f694-41f0-9685-ff5bb260df2e}")]
    [InlineData(" 381b4222-f694-41f0-9685-ff5bb260df2e ")]
    [InlineData("381b4222-f694-41f0-9685-ff5bb260df2e & calc.exe")]
    [InlineData("not-a-guid")]
    [InlineData("")]
    public void PowerSchemeGuid_RejectsNonCanonicalEmptyAndInjectionInputs(string badGuid)
    {
        Assert.False(SecurityPolicyGuard.IsSafePowerSchemeGuid(badGuid));
    }

    [Fact]
    public async Task PowerPlanSwitch_RefusesSwitchWhenPreStateCannotBeCaptured_AndDirectRollbackRejectsTampering()
    {
        var commands = new FakeCommandRunner
        {
            Handler = (_, args) => args.Contains("/list")
                ? new CommandExecutionResult(1, string.Empty, "access error")
                : new CommandExecutionResult(0, string.Empty, string.Empty)
        };
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "power-sec-j.json"));
        var power = new WindowsPowerBatteryService(commands, journal, new FakeElevationService { IsElevated = false });

        var plan = new PowerPlanInfo("381b4222-f694-41f0-9685-ff5bb260df2e", "Balanced", false, "", true, "");
        OptimizationApplyResult res = await power.SwitchPowerPlanAsync(plan, userConfirmed: true);
        Assert.False(res.Succeeded);
        Assert.DoesNotContain(commands.RecordedCalls, c => c.Args.Contains("/setactive"));

        // Direct RollbackPowerPlanAsync call with forged integrity hash must be rejected
        var forgedEntry = new TransactionJournalEntry(
            "tx-forged", DateTimeOffset.UtcNow, "power-plan", "Forged", OptimizationCategory.PowerAndBattery,
            TransactionActionType.PowerPlanSwitch, TransactionStatus.Applied, true, false, "Forged",
            [], [], new PowerPlanSnapshot("381b4222-f694-41f0-9685-ff5bb260df2e", "Balanced", "a1841308-3541-4fab-bc81-f71556f20b4a", "Saver"),
            null, null, null, false, null, null, "BADHASH");

        RollbackResult rb = await power.RollbackPowerPlanAsync(forgedEntry);
        Assert.False(rb.Succeeded);
        Assert.Contains("integrity", rb.Message, StringComparison.OrdinalIgnoreCase);
    }

    // -------------------------------------------------------------------------
    // 7. Rollback reliability: partial failure, journal failure, backup recovery, LIFO batch
    // -------------------------------------------------------------------------

    [Fact]
    public async Task OptimizationEngine_RevertsPartialWrites_WhenMidwayRegistryWriteFails()
    {
        var inner = new InMemoryRegistryAccessor();
        const string policyKey = @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy";
        inner.Seed(RegistryHive.CurrentUser, policyKey, "01", 0, RegistryValueKind.DWord);

        var faultingRegistry = new FaultInjectingRegistryAccessor(inner, failOnWriteNumber: 2);
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "partial-fail-j.json"));
        var elevation = new FakeElevationService { IsElevated = true };
        var commands = new FakeCommandRunner();
        var engine = new SafeOptimizationEngine(
            faultingRegistry,
            journal,
            elevation,
            new FakeRestorePointService(),
            new WindowsStartupManagerService(inner, elevation, journal),
            new WindowsPowerBatteryService(commands, journal, elevation),
            new WindowsDriverDiscoveryService(commands, elevation, new FakeWindowsUpdateDriverQuery(), journal));

        OptimizationApplyResult res = await engine.ApplyAsync("opt-storage-sense-enable", TestProfiles.CreateLaptopWin11Profile(), userConfirmed: true);
        Assert.False(res.Succeeded);
        Assert.Contains("reverted", res.Message, StringComparison.OrdinalIgnoreCase);

        // First write ("01" = 1) must have been reverted back to original value 0!
        Assert.Equal(0, inner.ReadValue(RegistryHive.CurrentUser, policyKey, "01").Value);
        Assert.Empty(await journal.GetEntriesAsync());
    }

    [Fact]
    public async Task OptimizationEngine_RevertsRegistryWrites_WhenJournalPersistenceFails()
    {
        var registry = new InMemoryRegistryAccessor();
        var failingJournal = new FaultInjectingJournalService();
        var elevation = new FakeElevationService { IsElevated = true };
        var commands = new FakeCommandRunner();
        var engine = new SafeOptimizationEngine(
            registry,
            failingJournal,
            elevation,
            new FakeRestorePointService(),
            new WindowsStartupManagerService(registry, elevation, failingJournal),
            new WindowsPowerBatteryService(commands, failingJournal, elevation),
            new WindowsDriverDiscoveryService(commands, elevation, new FakeWindowsUpdateDriverQuery(), failingJournal));

        await Assert.ThrowsAsync<IOException>(
            () => engine.ApplyAsync("opt-game-mode-enable", TestProfiles.CreateLaptopWin11Profile(), userConfirmed: true));

        // Registry write MUST have been rolled back when journal append failed
        RegistryReadResult after = registry.ReadValue(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
        Assert.False(after.Exists);
    }

    [Fact]
    public async Task OptimizationEngine_BatchRollback_UnwindsInReverseChronologicalOrder_AndSupportsRetryAfterFailure()
    {
        var registry = new InMemoryRegistryAccessor();
        string journalPath = Path.Combine(_tempDir, "batch-j.json");
        var journal = new JsonTransactionJournalService(journalPath);
        var elevation = new FakeElevationService { IsElevated = true };
        var commands = new FakeCommandRunner();
        var startup = new WindowsStartupManagerService(registry, elevation, journal);
        var power = new WindowsPowerBatteryService(commands, journal, elevation);
        var drivers = new WindowsDriverDiscoveryService(commands, elevation, new FakeWindowsUpdateDriverQuery(), journal);
        var privacy = new WindowsPrivacyService(registry, journal);
        var engine = new SafeOptimizationEngine(registry, journal, elevation, new FakeRestorePointService(), startup, power, drivers);
        HardwareProfile profile = TestProfiles.CreateLaptopWin11Profile();

        // Apply 2 overlapping edits to the same privacy key (default 1 -> 0 -> 1) plus a second optimization
        registry.Seed(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1, RegistryValueKind.DWord);
        OptimizationApplyResult tx1 = await privacy.SetPrivacyControlAsync("privacy-advertising-id", enablePrivacyProtection: true, userConfirmed: true);
        await Task.Delay(15);
        OptimizationApplyResult tx2 = await privacy.SetPrivacyControlAsync("privacy-advertising-id", enablePrivacyProtection: false, userConfirmed: true);
        await Task.Delay(15);
        OptimizationApplyResult tx3 = await engine.ApplyAsync("opt-explorer-transparency-off", profile, userConfirmed: true);

        Assert.True(tx1.Succeeded && tx2.Succeeded && tx3.Succeeded);

        // Pass IDs out-of-order; RollbackBatchAsync MUST unwind LIFO (tx3 -> tx2 -> tx1) restoring original value 1!
        IReadOnlyList<RollbackResult> batch = await engine.RollbackBatchAsync([
            tx1.JournalEntry!.TransactionId,
            tx3.JournalEntry!.TransactionId,
            tx2.JournalEntry!.TransactionId
        ]);

        Assert.Equal(3, batch.Count);
        Assert.All(batch, r => Assert.True(r.Succeeded, r.Message));
        Assert.Equal(1, registry.ReadValue(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled").Value);
        Assert.False(registry.ReadValue(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency").Exists);

        // Verify cross-instance reload and recovery from corrupted primary journal using .bak
        OptimizationApplyResult tx4 = await engine.ApplyAsync("opt-game-mode-enable", profile, userConfirmed: true);
        Assert.True(tx4.Succeeded);
        Assert.True(File.Exists(journalPath + ".bak"));

        // Simulate power-loss truncation on primary journal.json; reload from a brand new service instance
        await File.WriteAllTextAsync(journalPath, "{ truncated corrupt json");
        var reloadedJournal = new JsonTransactionJournalService(journalPath);
        IReadOnlyList<TransactionJournalEntry> recovered = await reloadedJournal.GetEntriesAsync();
        Assert.NotEmpty(recovered);
        Assert.All(recovered, e => Assert.True(reloadedJournal.VerifyEntryIntegrity(e)));
    }

    [Fact]
    public async Task OptimizationEngine_RollbackCanRetrySuccessfullyAfterTransientRollbackFailed()
    {
        var inner = new InMemoryRegistryAccessor();
        var faulting = new FaultInjectingRegistryAccessor(inner, failOnWriteNumber: -1);
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, "retry-rb-j.json"));
        var elevation = new FakeElevationService { IsElevated = true };
        var commands = new FakeCommandRunner();
        var engine = new SafeOptimizationEngine(
            faulting,
            journal,
            elevation,
            new FakeRestorePointService(),
            new WindowsStartupManagerService(inner, elevation, journal),
            new WindowsPowerBatteryService(commands, journal, elevation),
            new WindowsDriverDiscoveryService(commands, elevation, new FakeWindowsUpdateDriverQuery(), journal));

        OptimizationApplyResult applied = await engine.ApplyAsync("opt-game-mode-enable", TestProfiles.CreateLaptopWin11Profile(), userConfirmed: true);
        Assert.True(applied.Succeeded);

        // Trigger transient failure on DeleteValueIfExists during rollback #1
        faulting.FailDeletes = true;
        RollbackResult failedRb = await engine.RollbackTransactionAsync(applied.JournalEntry!.TransactionId);
        Assert.False(failedRb.Succeeded);
        TransactionJournalEntry afterFail = (await journal.GetEntriesAsync()).Single();
        Assert.Equal(TransactionStatus.RollbackFailed, afterFail.Status);

        // Clear transient fault and retry rollback — must recover and reach RolledBack!
        faulting.FailDeletes = false;
        RollbackResult retryRb = await engine.RollbackTransactionAsync(applied.JournalEntry.TransactionId);
        Assert.True(retryRb.Succeeded);
        Assert.Equal(TransactionStatus.RolledBack, retryRb.UpdatedEntry!.Status);
    }

    // -------------------------------------------------------------------------
    // 8. Static source & dependency security invariants
    // -------------------------------------------------------------------------

    [Fact]
    public void StaticCodeAudit_ZeroHiddenNetworkApis_System32DllImports_AndZeroProhibitedWmiIdentifiers()
    {
        string repoRoot = LocateRepositoryRoot();
        string coreSrc = Path.Combine(repoRoot, "src", "PcSteward.Core");
        string[] csFiles = Directory.GetFiles(coreSrc, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(csFiles);

        string[] bannedNetworkOrDriverTokens =
        [
            "HttpClient",
            "WebClient",
            "HttpWebRequest",
            "TcpClient",
            "UdpClient",
            "System.Net.Sockets",
            "WinRing0"
        ];

        string[] bannedSecurityWeakeningTokens =
        [
            "DisableAntiSpyware",
            "DisableRealtimeMonitoring",
            "Stop-Service WinDefend"
        ];

        var selectRegex = new Regex(@"SELECT\s+[^""]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        foreach (string file in csFiles)
        {
            string content = File.ReadAllText(file);
            string fileName = Path.GetFileName(file);

            foreach (string token in bannedNetworkOrDriverTokens)
            {
                Assert.DoesNotContain(token, content, StringComparison.Ordinal);
            }

            if (!fileName.Equals("SecurityPolicyGuard.cs", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string token in bannedSecurityWeakeningTokens)
                {
                    Assert.DoesNotContain(token, content, StringComparison.Ordinal);
                }
            }

            // Every [DllImport(...)] MUST be paired with [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("[DllImport(", StringComparison.Ordinal))
                {
                    string window = string.Join('\n', lines.Skip(Math.Max(0, i - 1)).Take(4));
                    Assert.Contains("DefaultDllImportSearchPaths(DllImportSearchPath.System32)", window, StringComparison.Ordinal);
                }
            }

            // Zero prohibited persistent hardware identifiers in WMI SELECT queries
            foreach (Match m in selectRegex.Matches(content))
            {
                string query = m.Value;
                foreach (string forbiddenId in SecurityPolicyGuard.ProhibitedIdentifierPropertyNames)
                {
                    Assert.DoesNotContain(forbiddenId, query, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Fact]
    public void DependencyAudit_AllPackagesArePinnedAndTrusted_AndZeroOpaqueBinariesInSource()
    {
        string repoRoot = LocateRepositoryRoot();
        string[] csprojFiles = Directory.GetFiles(repoRoot, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.NotEmpty(csprojFiles);

        string[] trustedPrefixes = ["Microsoft.", "System.", "CommunityToolkit.", "xunit"];
        foreach (string csproj in csprojFiles)
        {
            XDocument doc = XDocument.Load(csproj);
            foreach (XElement pkg in doc.Descendants("PackageReference"))
            {
                string id = pkg.Attribute("Include")?.Value ?? string.Empty;
                string version = pkg.Attribute("Version")?.Value ?? string.Empty;

                Assert.False(string.IsNullOrWhiteSpace(id));
                Assert.False(string.IsNullOrWhiteSpace(version), $"Package '{id}' in '{csproj}' must have a pinned Version.");
                Assert.DoesNotContain("*", version, StringComparison.Ordinal);
                Assert.DoesNotContain("[", version, StringComparison.Ordinal);
                Assert.True(
                    trustedPrefixes.Any(prefix => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)),
                    $"Untrusted or unexpected NuGet dependency '{id}' in '{csproj}'.");
            }
        }

        // Verify zero opaque native binaries or kernel drivers are checked into src/
        string srcRoot = Path.Combine(repoRoot, "src");
        string[] bannedExtensions = [".sys", ".dll", ".exe", ".bat", ".cmd", ".ps1", ".vbs"];
        string[] foundBinaries = Directory.GetFiles(srcRoot, "*.*", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        bannedExtensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
            .ToArray();

        Assert.Empty(foundBinaries);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static InstalledDriverInfo CreateNonFirmwareDriverInfo(
        string deviceClass = "Net",
        string deviceName = "Intel(R) Wi-Fi 6E AX211",
        string infName = "oem12.inf") =>
        new(
            DeviceId: @"PCI\VEN_8086&DEV_51F1\0",
            DeviceName: deviceName,
            DeviceClass: deviceClass,
            Manufacturer: "Intel",
            DriverProvider: "Intel",
            InstalledVersion: "23.40.0.4",
            DriverDate: new DateTime(2024, 5, 1),
            IsMicrosoftInboxTimestamp: false,
            InfName: infName,
            HardwareIds: [@"PCI\VEN_8086&DEV_51F1"],
            IsSigned: true,
            Signer: "Microsoft Windows Hardware Compatibility Publisher",
            IsFirmwareClass: false,
            RecommendedVersion: null,
            ReleaseSummary: "Test driver",
            VerifiedSourceName: "Intel",
            VerifiedSourceUrl: "https://www.intel.com/",
            VerificationStatus: DriverVerificationStatus.LocalInventoryOnly,
            CompatibilityStatus: DriverCompatibilityStatus.Compatible,
            InstallationRisk: DriverRiskLevel.Medium,
            RebootRequired: false,
            StatusExplanation: "Test");

    private static (string InfPath, string CatPath)? FindRealDriverStoreInfCatPair()
    {
        string repoDir = Path.Combine(Environment.SystemDirectory, "DriverStore", "FileRepository");
        if (!Directory.Exists(repoDir))
        {
            return null;
        }

        foreach (string subDir in Directory.EnumerateDirectories(repoDir))
        {
            try
            {
                string? inf = Directory.EnumerateFiles(subDir, "*.inf", SearchOption.TopDirectoryOnly).FirstOrDefault();
                if (inf is null)
                {
                    continue;
                }

                string content = File.ReadAllText(inf);
                try
                {
                    SecurityPolicyGuard.EnsureInfContentIsNotFirmware(content);
                }
                catch (SecurityPolicyViolationException)
                {
                    continue;
                }

                IReadOnlyList<string> catalogs = SecurityPolicyGuard.ExtractDeclaredCatalogFiles(content);
                foreach (string catName in catalogs)
                {
                    string catPath = Path.Combine(subDir, catName);
                    if (File.Exists(catPath))
                    {
                        return (inf, catPath);
                    }
                }
            }
            catch
            {
            }
        }

        return null;
    }

    private static void CreateNtfsJunction(string junctionPath, string targetDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(junctionPath);
        psi.ArgumentList.Add(targetDir);

        using Process proc = Process.Start(psi)!;
        proc.WaitForExit(10000);
        Assert.Equal(0, proc.ExitCode);
    }

    private static string LocateRepositoryRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "PcSteward.sln")))
            {
                return dir;
            }

            DirectoryInfo? parent = Directory.GetParent(dir);
            if (parent is null)
            {
                break;
            }

            dir = parent.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate PcSteward.sln from test base directory.");
    }

    private sealed class FaultInjectingRegistryAccessor : IRegistryAccessor
    {
        private readonly InMemoryRegistryAccessor _inner;
        private readonly int _failOnWriteNumber;
        private int _writeCount;

        public bool FailDeletes { get; set; }

        public FaultInjectingRegistryAccessor(InMemoryRegistryAccessor inner, int failOnWriteNumber)
        {
            _inner = inner;
            _failOnWriteNumber = failOnWriteNumber;
        }

        public RegistryReadResult ReadValue(RegistryHive hive, string subKeyPath, string valueName) =>
            _inner.ReadValue(hive, subKeyPath, valueName);

        public IReadOnlyDictionary<string, object?> EnumerateValues(RegistryHive hive, string subKeyPath) =>
            _inner.EnumerateValues(hive, subKeyPath);

        public void WriteValue(RegistryHive hive, string subKeyPath, string valueName, object value, RegistryValueKind kind)
        {
            _writeCount++;
            if (_failOnWriteNumber > 0 && _writeCount == _failOnWriteNumber)
            {
                throw new UnauthorizedAccessException("Simulated mid-transaction registry write failure.");
            }

            _inner.WriteValue(hive, subKeyPath, valueName, value, kind);
        }

        public void DeleteValueIfExists(RegistryHive hive, string subKeyPath, string valueName)
        {
            if (FailDeletes)
            {
                throw new UnauthorizedAccessException("Simulated transient delete failure.");
            }

            _inner.DeleteValueIfExists(hive, subKeyPath, valueName);
        }
    }

    private sealed class FaultInjectingJournalService : ITransactionJournalService
    {
        public string JournalFilePath => "fault://journal.json";

        public Task<IReadOnlyList<TransactionJournalEntry>> GetEntriesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TransactionJournalEntry>>([]);

        public Task<TransactionJournalEntry> AppendAsync(TransactionJournalEntry entry, CancellationToken cancellationToken = default) =>
            throw new IOException("Simulated disk full during journal write.");

        public Task<TransactionJournalEntry> UpdateStatusAsync(string transactionId, TransactionStatus newStatus, DateTimeOffset? rolledBackAtUtc = null, CancellationToken cancellationToken = default) =>
            throw new IOException("Simulated disk full during journal update.");

        public bool VerifyEntryIntegrity(TransactionJournalEntry entry) => false;
    }
}
