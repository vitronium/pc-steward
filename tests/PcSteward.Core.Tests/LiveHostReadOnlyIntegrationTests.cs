using System.Text.Json;
using PcSteward.Core.Models;
using PcSteward.Core.Security;
using PcSteward.Core.Services;
using Xunit;

namespace PcSteward.Core.Tests;

/// <summary>
/// Read-only integration tests executed directly against the real Windows host OS
/// without requiring administrator permissions and without modifying system state.
/// </summary>
public sealed class LiveHostReadOnlyIntegrationTests
{
    [Fact]
    public async Task LiveHardwareScan_SucceedsAsStandardUser_AndOmitsSerialNumbers()
    {
        var scanner = new WindowsHardwareScannerService(new WindowsRegistryAccessor());
        HardwareProfile profile = await scanner.ScanAsync();

        Assert.NotNull(profile);
        Assert.True(profile.OperatingSystem.BuildNumber >= 17763);
        Assert.NotEmpty(profile.Cpu.Name);
        Assert.True(profile.Memory.TotalPhysicalBytes > 0);
        Assert.NotEmpty(profile.Displays);
        Assert.All(profile.Displays, d => Assert.True(d.CurrentWidth > 0 && d.CurrentHeight > 0));

        string serialized = JsonSerializer.Serialize(profile);
        foreach (string forbidden in SecurityPolicyGuard.ProhibitedIdentifierPropertyNames)
        {
            Assert.DoesNotContain($"\"{forbidden}\"", serialized, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task LiveDriverInventory_LocalOnly_MakesZeroNetworkCalls()
    {
        var audit = new NetworkAuditLog();
        var scanner = new WindowsHardwareScannerService(new WindowsRegistryAccessor());
        HardwareProfile profile = await scanner.ScanAsync();

        string tempJournal = Path.Combine(Path.GetTempPath(), $"pcsteward-live-j-{Guid.NewGuid():N}.json");
        try
        {
            var drvSvc = new WindowsDriverDiscoveryService(
                new WindowsSystemCommandRunner(),
                new WindowsElevationService(),
                new ComWindowsUpdateDriverQuery(audit),
                new JsonTransactionJournalService(tempJournal));

            IReadOnlyList<InstalledDriverInfo> drivers = await drvSvc.ScanInstalledDriversAsync(
                profile,
                queryWindowsUpdateOnline: false);

            Assert.NotEmpty(drivers);
            Assert.Empty(audit.GetEntries());
        }
        finally
        {
            if (File.Exists(tempJournal))
            {
                File.Delete(tempJournal);
            }
        }
    }

    [Fact]
    public async Task LivePowerAndStorageScans_RunReadOnlyWithoutElevation()
    {
        var reg = new WindowsRegistryAccessor();
        var scanner = new WindowsHardwareScannerService(reg);
        HardwareProfile profile = await scanner.ScanAsync();

        string tempJournal = Path.Combine(Path.GetTempPath(), $"pcsteward-live-ps-{Guid.NewGuid():N}.json");
        try
        {
            var journal = new JsonTransactionJournalService(tempJournal);
            var elevation = new WindowsElevationService();
            var powerSvc = new WindowsPowerBatteryService(new WindowsSystemCommandRunner(), journal, elevation);
            var storageSvc = new WindowsStorageAnalyzerService(journal, elevation);
            var startupSvc = new WindowsStartupManagerService(reg, elevation, journal);

            PowerBatterySnapshot power = await powerSvc.InspectPowerAndBatteryAsync(profile);
            CleanupScanResult storage = await storageSvc.ScanStorageAndTempAsync();
            IReadOnlyList<StartupEntry> startups = await startupSvc.ScanStartupEntriesAsync();

            Assert.NotEmpty(power.AvailablePlans);
            Assert.NotNull(power.ActivePowerPlan);
            Assert.NotEmpty(storage.Drives);
            Assert.NotEmpty(storage.Categories);
            Assert.NotNull(startups);
        }
        finally
        {
            if (File.Exists(tempJournal))
            {
                File.Delete(tempJournal);
            }
        }
    }
}
