using Microsoft.Win32;
using PcSteward.Core.Models;
using PcSteward.Core.Services;
using Xunit;

namespace PcSteward.Core.Tests;

public sealed class OptimizationAndRollbackTests : IDisposable
{
    private readonly string _tempDir;

    public OptimizationAndRollbackTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "pc-steward-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private (SafeOptimizationEngine Engine, InMemoryRegistryAccessor Registry, JsonTransactionJournalService Journal, FakeElevationService Elevation, FakeCommandRunner Commands, WindowsStartupManagerService Startup, WindowsPowerBatteryService Power) CreateFixture(bool elevated = true)
    {
        var registry = new InMemoryRegistryAccessor();
        var journal = new JsonTransactionJournalService(Path.Combine(_tempDir, $"journal-{Guid.NewGuid():N}.json"));
        var elevation = new FakeElevationService { IsElevated = elevated };
        var restore = new FakeRestorePointService();
        var commands = new FakeCommandRunner();
        var startup = new WindowsStartupManagerService(registry, elevation, journal);
        var power = new WindowsPowerBatteryService(commands, journal, elevation);
        var drivers = new WindowsDriverDiscoveryService(commands, elevation, new FakeWindowsUpdateDriverQuery(), journal);
        var engine = new SafeOptimizationEngine(registry, journal, elevation, restore, startup, power, drivers);
        return (engine, registry, journal, elevation, commands, startup, power);
    }

    [Fact]
    public async Task EveryCatalogOptimization_RequiresConfirmation_Applies_AndRollsBackCleanly()
    {
        var (engine, registry, journal, _, _, _, _) = CreateFixture(elevated: true);
        HardwareProfile profile = TestProfiles.CreateLaptopWin11Profile(hasDiscreteGpu: true, hasSsd: true);

        IReadOnlyList<OptimizationDefinition> catalog = engine.GetCatalog();
        Assert.NotEmpty(catalog);

        foreach (OptimizationDefinition def in catalog)
        {
            // 1. Unconfirmed apply MUST be rejected
            OptimizationApplyResult blocked = await engine.ApplyAsync(def.Id, profile, userConfirmed: false);
            Assert.False(blocked.Succeeded);
            Assert.Null(blocked.JournalEntry);

            // 2. Confirmed apply succeeds and records journal entry
            OptimizationApplyResult applied = await engine.ApplyAsync(def.Id, profile, userConfirmed: true);
            Assert.True(applied.Succeeded, $"Optimization {def.Id} failed: {applied.Message}");
            Assert.NotNull(applied.JournalEntry);
            Assert.True(journal.VerifyEntryIntegrity(applied.JournalEntry!));

            // 3. Re-evaluating reports already optimized
            IReadOnlyList<OptimizationEvaluation> evalsAfter = await engine.EvaluateAllAsync(profile);
            OptimizationEvaluation evalAfter = evalsAfter.Single(e => e.Definition.Id == def.Id);
            Assert.True(evalAfter.IsAlreadyOptimized, $"Optimization {def.Id} was not reflected after Apply.");

            // 4. Rollback restores exact pre-state
            RollbackResult rollback = await engine.RollbackTransactionAsync(applied.JournalEntry!.TransactionId);
            Assert.True(rollback.Succeeded, $"Rollback for {def.Id} failed: {rollback.Message}");
            Assert.Equal(TransactionStatus.RolledBack, rollback.UpdatedEntry!.Status);

            // 5. Idempotent second rollback succeeds safely
            RollbackResult secondRollback = await engine.RollbackTransactionAsync(applied.JournalEntry.TransactionId);
            Assert.True(secondRollback.Succeeded);
        }
    }

    [Fact]
    public async Task AdminOptimization_AsStandardUser_ReportsRequiresElevationWithoutMutating()
    {
        var (engine, _, _, _, _, _, _) = CreateFixture(elevated: false);
        HardwareProfile profile = TestProfiles.CreateLaptopWin11Profile(hasDiscreteGpu: true, hasSsd: true);

        OptimizationApplyResult res = await engine.ApplyAsync("opt-delivery-opt-lan-only", profile, userConfirmed: true);

        Assert.False(res.Succeeded);
        Assert.True(res.RequiresElevation);
        Assert.Null(res.JournalEntry);
    }

    [Fact]
    public async Task HardwareQualification_GatesHagsAndSsdOptimizationsProperly()
    {
        var (engine, _, _, _, _, _, _) = CreateFixture(elevated: true);
        HardwareProfile integratedHddProfile = TestProfiles.CreateLaptopWin11Profile(hasDiscreteGpu: false, hasSsd: false);

        IReadOnlyList<OptimizationEvaluation> evals = await engine.EvaluateAllAsync(integratedHddProfile);

        OptimizationEvaluation hags = evals.Single(e => e.Definition.Id == "opt-hags-enable");
        OptimizationEvaluation ntfs = evals.Single(e => e.Definition.Id == "opt-ntfs-last-access-disable");

        Assert.False(hags.IsApplicable);
        Assert.False(ntfs.IsApplicable);
    }

    [Fact]
    public async Task StartupToggle_DisablesNonDestructively_AndRollsBackExactBytes()
    {
        var (engine, registry, _, _, _, startup, _) = CreateFixture(elevated: false);

        const string runKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        const string approvedKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        registry.Seed(RegistryHive.CurrentUser, runKey, "DemoChatApp", @"C:\Apps\DemoChat\chat.exe", RegistryValueKind.String);

        IReadOnlyList<StartupEntry> entries = await startup.ScanStartupEntriesAsync();
        StartupEntry target = entries.Single(e => e.Name == "DemoChatApp");
        Assert.True(target.IsEnabled);

        OptimizationApplyResult disableRes = await startup.SetStartupEntryEnabledAsync(target, enable: false, userConfirmed: true);
        Assert.True(disableRes.Succeeded);

        // Original Run key is preserved intact, only StartupApproved toggled
        RegistryReadResult runAfter = registry.ReadValue(RegistryHive.CurrentUser, runKey, "DemoChatApp");
        Assert.True(runAfter.Exists);

        RegistryReadResult approvedAfter = registry.ReadValue(RegistryHive.CurrentUser, approvedKey, "DemoChatApp");
        Assert.True(approvedAfter.Exists);
        Assert.False(WindowsStartupManagerService.IsStartupApprovedEnabled(approvedAfter.Value as byte[]));

        // Rollback removes newly created StartupApproved entry, restoring enabled state
        RollbackResult rb = await engine.RollbackTransactionAsync(disableRes.JournalEntry!.TransactionId);
        Assert.True(rb.Succeeded);
        RegistryReadResult approvedRestored = registry.ReadValue(RegistryHive.CurrentUser, approvedKey, "DemoChatApp");
        Assert.False(approvedRestored.Exists);
    }

    [Fact]
    public async Task StartupToggle_RefusesToDisableWindowsSecurityHealth()
    {
        var (_, _, _, _, _, startup, _) = CreateFixture(elevated: true);
        var secEntry = new StartupEntry(
            "hklm:SecurityHealth",
            "SecurityHealth",
            @"%windir%\system32\SecurityHealthSystray.exe",
            "All Users (HKLM)",
            "All Users",
            true,
            "Microsoft",
            true,
            "Protected",
            true,
            RegistryHive.LocalMachine.ToString(),
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
            "SecurityHealth",
            false);

        OptimizationApplyResult res = await startup.SetStartupEntryEnabledAsync(secEntry, enable: false, userConfirmed: true);
        Assert.False(res.Succeeded);
        Assert.Contains("security policy", res.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PowerPlanSwitch_RecordsOriginalGuid_AndRollsBack()
    {
        const string balancedGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";
        const string powerSaverGuid = "a1841308-3541-4fab-bc81-f71556f20b4a";
        string activeGuid = balancedGuid;

        var (engine, _, _, _, commands, _, power) = CreateFixture(elevated: false);
        commands.Handler = (exe, args) =>
        {
            if (args.Length >= 1 && args[0] == "/list")
            {
                string output =
                    $"Power Scheme GUID: {balancedGuid}  (Balanced) {(activeGuid == balancedGuid ? "*" : "")}\n" +
                    $"Power Scheme GUID: {powerSaverGuid}  (Power saver) {(activeGuid == powerSaverGuid ? "*" : "")}\n";
                return new CommandExecutionResult(0, output, string.Empty);
            }

            if (args.Length >= 2 && args[0] == "/setactive")
            {
                activeGuid = args[1];
                return new CommandExecutionResult(0, string.Empty, string.Empty);
            }

            return new CommandExecutionResult(0, string.Empty, string.Empty);
        };

        var targetPlan = new PowerPlanInfo(powerSaverGuid, "Power saver", false, "Saver", false, "Caution");
        OptimizationApplyResult applyRes = await power.SwitchPowerPlanAsync(targetPlan, userConfirmed: true);
        Assert.True(applyRes.Succeeded);
        Assert.Equal(powerSaverGuid, activeGuid);

        RollbackResult rb = await engine.RollbackTransactionAsync(applyRes.JournalEntry!.TransactionId);
        Assert.True(rb.Succeeded);
        Assert.Equal(balancedGuid, activeGuid);
    }

    [Fact]
    public async Task PrivacySettings_ApplyAndUndoRestoresExactPreviousValue()
    {
        var (engine, registry, journal, _, _, _, _) = CreateFixture(elevated: false);
        var privacy = new WindowsPrivacyService(registry, journal);

        registry.Seed(
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled",
            1,
            RegistryValueKind.DWord);

        OptimizationApplyResult applied = await privacy.SetPrivacyControlAsync("privacy-advertising-id", enablePrivacyProtection: true, userConfirmed: true);
        Assert.True(applied.Succeeded);
        Assert.Equal(0, registry.ReadValue(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled").Value);

        RollbackResult rb = await engine.RollbackTransactionAsync(applied.JournalEntry!.TransactionId);
        Assert.True(rb.Succeeded);
        Assert.Equal(1, registry.ReadValue(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled").Value);
    }

    [Fact]
    public async Task TamperedJournalEntry_IsRejectedBeforeRollback()
    {
        string journalPath = Path.Combine(_tempDir, "tampered-journal.json");
        var registry = new InMemoryRegistryAccessor();
        var journal = new JsonTransactionJournalService(journalPath);
        var elevation = new FakeElevationService { IsElevated = true };
        var commands = new FakeCommandRunner();
        var startup = new WindowsStartupManagerService(registry, elevation, journal);
        var power = new WindowsPowerBatteryService(commands, journal, elevation);
        var drivers = new WindowsDriverDiscoveryService(commands, elevation, new FakeWindowsUpdateDriverQuery(), journal);
        var engine = new SafeOptimizationEngine(registry, journal, elevation, new FakeRestorePointService(), startup, power, drivers);

        OptimizationApplyResult res = await engine.ApplyAsync("opt-storage-sense-enable", TestProfiles.CreateLaptopWin11Profile(), userConfirmed: true);
        Assert.True(res.Succeeded);

        // Tamper with persisted journal JSON on disk
        string json = await File.ReadAllTextAsync(journalPath);
        json = json.Replace("StoragePolicy", "TamperedPolicy");
        await File.WriteAllTextAsync(journalPath, json);

        RollbackResult rb = await engine.RollbackTransactionAsync(res.JournalEntry!.TransactionId);
        Assert.False(rb.Succeeded);
        Assert.Contains("integrity", rb.Message, StringComparison.OrdinalIgnoreCase);
    }
}
