using System.Text.Json;
using Microsoft.Win32;
using PcSteward.Core.Models;
using PcSteward.Core.Security;
using PcSteward.Core.Services;
using Xunit;

namespace PcSteward.Core.Tests;

public sealed class SecurityPolicyTests
{
    [Theory]
    [InlineData("WinDefend")]
    [InlineData("SecurityHealthService")]
    [InlineData("WdNisSvc")]
    [InlineData("mpssvc")]
    [InlineData("BFE")]
    [InlineData("wuauserv")]
    [InlineData("UsoSvc")]
    [InlineData("WaaSMedicSvc")]
    [InlineData("EventLog")]
    public void ProtectedWindowsSecurityServices_AreRejected(string serviceName)
    {
        SecurityPolicyViolationException ex = Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureServiceModificationAllowed(serviceName));

        Assert.Equal("SEC-SVC-001", ex.PolicyRule);
    }

    [Theory]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware")]
    [InlineData(@"SOFTWARE\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate")]
    [InlineData(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile", "EnableFirewall")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA")]
    [InlineData(@"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity")]
    [InlineData(@"SOFTWARE\CustomPath", "SmartScreenEnabled")]
    public void SecurityWeakeningRegistryWrites_AreBlocked(string path, string valueName)
    {
        var registry = new InMemoryRegistryAccessor();

        Assert.Throws<SecurityPolicyViolationException>(
            () => registry.WriteValue(RegistryHive.LocalMachine, path, valueName, 0, RegistryValueKind.DWord));
    }

    [Theory]
    [InlineData("https://www.intel.com/content/www/us/en/download-center/home.html")]
    [InlineData("https://www.amd.com/en/support/download/drivers.html")]
    [InlineData("https://www.nvidia.com/en-us/drivers/")]
    [InlineData("https://www.dell.com/support/home/en-us/products")]
    [InlineData("https://support.hp.com/us-en/drivers")]
    [InlineData("https://pcsupport.lenovo.com/us/en/products")]
    [InlineData("https://www.asus.com/support/download-center/")]
    [InlineData("https://www.acer.com/us-en/support/drivers-and-manuals")]
    [InlineData("https://www.msi.com/support/download")]
    [InlineData("https://catalog.update.microsoft.com/")]
    public void OfficialHttpsVendorUrls_AreAllowed(string url)
    {
        SecurityPolicyGuard.EnsureOfficialDriverUrl(url);
    }

    [Theory]
    [InlineData("http://www.intel.com/drivers")]
    [InlineData("https://driverbooster-free.example.com/download.exe")]
    [InlineData("https://192.168.1.50/driver.exe")]
    [InlineData("https://evil-intel.com.attacker.net/setup.exe")]
    public void UnverifiedOrInsecureDriverUrls_AreBlocked(string url)
    {
        Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureOfficialDriverUrl(url));
    }

    [Fact]
    public void CleanupPathGuard_RejectsPersonalDirectoriesAndOutsidePaths()
    {
        string allowedTemp = Path.Combine(Path.GetTempPath(), "pc-steward-test-root");
        string docsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "tax-return.pdf");
        string desktopPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "notes.txt");
        string traversalPath = Path.Combine(allowedTemp, "..", "..", "Windows", "System32", "cmd.exe");

        Assert.Throws<SecurityPolicyViolationException>(() => SecurityPolicyGuard.EnsureSafeCleanupPath(docsPath, [allowedTemp]));
        Assert.Throws<SecurityPolicyViolationException>(() => SecurityPolicyGuard.EnsureSafeCleanupPath(desktopPath, [allowedTemp]));
        Assert.Throws<SecurityPolicyViolationException>(() => SecurityPolicyGuard.EnsureSafeCleanupPath(traversalPath, [allowedTemp]));
    }

    [Fact]
    public void CleanupPathGuard_AllowsFileStrictlyInsideAllowedTempRoot()
    {
        string allowedTemp = Path.Combine(Path.GetTempPath(), "pc-steward-test-valid-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(allowedTemp);
        string safeFile = Path.Combine(allowedTemp, "cache.tmp");
        try
        {
            File.WriteAllText(safeFile, "temp");
            SecurityPolicyGuard.EnsureSafeCleanupPath(safeFile, [allowedTemp]);
        }
        finally
        {
            Directory.Delete(allowedTemp, recursive: true);
        }
    }

    [Theory]
    [InlineData("Firmware", "System Firmware")]
    [InlineData("SystemFirmware", "UEFI Device")]
    [InlineData("System", "UEFI Firmware Update")]
    public void FirmwareDriverClasses_AreBlockedByPolicy(string devClass, string devName)
    {
        Assert.Throws<SecurityPolicyViolationException>(
            () => SecurityPolicyGuard.EnsureNotFirmwareDriverClass(devClass, devName));
    }

    [Fact]
    public void HardwareProfile_Serialization_ContainsNoProhibitedIdentifierFields()
    {
        HardwareProfile profile = TestProfiles.CreateLaptopWin11Profile();
        string json = JsonSerializer.Serialize(profile);

        foreach (string forbidden in SecurityPolicyGuard.ProhibitedIdentifierPropertyNames)
        {
            Assert.DoesNotContain($"\"{forbidden}\"", json, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void NetworkAuditLog_StartsEmptyWithZeroBackgroundRequests()
    {
        var audit = new NetworkAuditLog();
        Assert.Empty(audit.GetEntries());
    }
}
