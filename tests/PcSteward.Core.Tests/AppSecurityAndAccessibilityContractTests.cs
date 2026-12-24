using System.Text.RegularExpressions;
using System.Xml.Linq;
using PcSteward.Core.Models;
using PcSteward.Core.Security;
using PcSteward.Core.Services;
using Xunit;

namespace PcSteward.Core.Tests;

/// <summary>
/// Static and integration contract tests auditing the WinUI 3 frontend (src/PcSteward.App)
/// for security invariants, mandatory ChangePreviewDialog confirmation, URL validation,
/// zero telemetry/hidden network calls, High Contrast SystemColor tokens, DPI/manifest settings,
/// and Windows Narrator / UIA accessibility contracts.
/// </summary>
public sealed class AppSecurityAndAccessibilityContractTests : IDisposable
{
    private readonly string _tempDir;

    public AppSecurityAndAccessibilityContractTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "pc-steward-app-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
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

    private static readonly string[] RequiredViewNames =
    [
        "OverviewPage.xaml",
        "HardwarePage.xaml",
        "PerformancePage.xaml",
        "DriversPage.xaml",
        "StartupPage.xaml",
        "StoragePage.xaml",
        "PrivacyPage.xaml",
        "PowerBatteryPage.xaml",
        "HistoryPage.xaml",
        "SettingsPage.xaml"
    ];

    [Fact]
    public void AllTenViews_Exist_IncludePageHeaderWithLevel1Heading_AutomationProperties_AndZeroHardcodedHexColors()
    {
        string appRoot = LocateAppRoot();
        string pageHeaderPath = Path.Combine(appRoot, "Controls", "PageHeader.xaml");
        Assert.True(File.Exists(pageHeaderPath), "PageHeader.xaml must exist.");

        string pageHeaderXaml = File.ReadAllText(pageHeaderPath);
        Assert.Contains("AutomationProperties.HeadingLevel=\"Level1\"", pageHeaderXaml, StringComparison.Ordinal);

        var hexColorRegex = new Regex(@"#[0-9A-Fa-f]{6,8}\b", RegexOptions.Compiled);

        foreach (string viewFile in RequiredViewNames)
        {
            string fullPath = Path.Combine(appRoot, "Views", viewFile);
            Assert.True(File.Exists(fullPath), $"Required view '{viewFile}' is missing.");

            string xaml = File.ReadAllText(fullPath);
            Assert.Contains("<controls:PageHeader", xaml, StringComparison.Ordinal);
            Assert.Contains("AutomationProperties.", xaml, StringComparison.Ordinal);
            Assert.Contains("AutomationProperties.HeadingLevel=", xaml, StringComparison.Ordinal);
            Assert.DoesNotMatch(hexColorRegex, xaml);
        }

        // Also assert reusable Controls XAML never hardcodes hex colors (all flow through DesignTokens)
        foreach (string controlXaml in Directory.GetFiles(Path.Combine(appRoot, "Controls"), "*.xaml"))
        {
            string content = File.ReadAllText(controlXaml);
            Assert.DoesNotMatch(hexColorRegex, content);
        }
    }

    [Fact]
    public void DesignTokens_DefinesDefaultLightAndHighContrastDictionaries_WithSystemColorTokensOnlyInHighContrast()
    {
        string appRoot = LocateAppRoot();
        string tokensPath = Path.Combine(appRoot, "Themes", "DesignTokens.xaml");
        Assert.True(File.Exists(tokensPath), "DesignTokens.xaml must exist.");

        XDocument doc = XDocument.Load(tokensPath);
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement? themeDicts = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "ResourceDictionary.ThemeDictionaries");
        Assert.NotNull(themeDicts);

        List<XElement> dicts = themeDicts!.Elements().Where(e => e.Name.LocalName == "ResourceDictionary").ToList();
        XElement? defaultDict = dicts.FirstOrDefault(d => d.Attribute(xNs + "Key")?.Value == "Default");
        XElement? lightDict = dicts.FirstOrDefault(d => d.Attribute(xNs + "Key")?.Value == "Light");
        XElement? hcDict = dicts.FirstOrDefault(d => d.Attribute(xNs + "Key")?.Value == "HighContrast");

        Assert.NotNull(defaultDict);
        Assert.NotNull(lightDict);
        Assert.NotNull(hcDict);

        // Every SolidColorBrush in HighContrast MUST use {ThemeResource SystemColor...} and ZERO hardcoded hex colors
        List<XElement> hcBrushes = hcDict!.Elements().Where(e => e.Name.LocalName == "SolidColorBrush").ToList();
        Assert.NotEmpty(hcBrushes);

        foreach (XElement brush in hcBrushes)
        {
            string colorAttr = brush.Attribute("Color")?.Value ?? string.Empty;
            string keyAttr = brush.Attribute(xNs + "Key")?.Value ?? "Unknown";
            Assert.True(
                colorAttr.Contains("SystemColor", StringComparison.Ordinal) &&
                colorAttr.Contains("ThemeResource", StringComparison.Ordinal),
                $"HighContrast brush '{keyAttr}' must reference a Windows SystemColor ThemeResource, found '{colorAttr}'.");
            Assert.DoesNotContain("#", colorAttr, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MainWindowAndChangePreviewDialog_EnforceAccessibilityLandmarksLiveRegionAndSafeDefaultClose()
    {
        string appRoot = LocateAppRoot();
        string mainXaml = File.ReadAllText(Path.Combine(appRoot, "MainWindow.xaml"));
        Assert.Contains("AutomationProperties.LandmarkType=\"Navigation\"", mainXaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.LandmarkType=\"Main\"", mainXaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", mainXaml, StringComparison.Ordinal);
        Assert.Contains("<KeyboardAccelerator", mainXaml, StringComparison.Ordinal);

        string dialogXaml = File.ReadAllText(Path.Combine(appRoot, "Controls", "ChangePreviewDialog.xaml"));
        Assert.Contains("DefaultButton=\"Close\"", dialogXaml, StringComparison.Ordinal);
    }

    [Fact]
    public void AppManifest_EnforcesAsInvoker_PerMonitorV2Dpi_AndLongPathAware()
    {
        string appRoot = LocateAppRoot();
        string manifestPath = Path.Combine(appRoot, "app.manifest");
        Assert.True(File.Exists(manifestPath));

        XDocument doc = XDocument.Load(manifestPath);

        XElement? execLevel = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "requestedExecutionLevel");
        Assert.NotNull(execLevel);
        Assert.Equal("asInvoker", execLevel!.Attribute("level")?.Value);
        Assert.Equal("false", execLevel.Attribute("uiAccess")?.Value);

        XElement? dpiAwareness = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "dpiAwareness");
        Assert.NotNull(dpiAwareness);
        Assert.Equal("PerMonitorV2", dpiAwareness!.Value.Trim());

        XElement? longPath = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "longPathAware");
        Assert.NotNull(longPath);
        Assert.Equal("true", longPath!.Value.Trim());
    }

    [Fact]
    public void AppSourceFiles_ContainZeroForbiddenSecurityPatterns_ZeroRing0Drivers_AndZeroHiddenNetworkApis()
    {
        string appRoot = LocateAppRoot();
        string[] files = Directory.GetFiles(appRoot, "*.*", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        (p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        Assert.NotEmpty(files);

        string[] forbiddenPatterns =
        [
            "DisableAntiSpyware",
            "DisableRealtimeMonitoring",
            "Stop-Service WinDefend",
            "WinRing0",
            "HttpClient",
            "WebClient",
            "HttpWebRequest",
            "TcpClient",
            "UdpClient",
            "System.Net.Sockets",
            "NavigateUri=",
            "LaunchUriAsync"
        ];

        foreach (string file in files)
        {
            string content = File.ReadAllText(file);
            foreach (string pattern in forbiddenPatterns)
            {
                Assert.DoesNotContain(pattern, content, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void AllExternalProcessLaunchesInApp_AreValidatedStrictlyThroughSecurityPolicyGuard()
    {
        string appRoot = LocateAppRoot();
        string[] csFiles = Directory.GetFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var matches = new List<(string File, int Line)>();
        foreach (string file in csFiles)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("Process.Start", StringComparison.Ordinal))
                {
                    matches.Add((file, i + 1));

                    // Must be strictly in UiHelpers.cs immediately preceded by EnsureOfficialDriverUrl
                    Assert.EndsWith("UiHelpers.cs", file, StringComparison.OrdinalIgnoreCase);
                    string preceding = string.Join('\n', lines.Skip(Math.Max(0, i - 4)).Take(5));
                    Assert.Contains("SecurityPolicyGuard.EnsureOfficialDriverUrl", preceding, StringComparison.Ordinal);
                }
            }
        }

        Assert.Single(matches);
    }

    [Fact]
    public void EveryMutatingCoreOperationInApp_IsPrecededByChangePreviewDialogConfirmation()
    {
        string appRoot = LocateAppRoot();
        string[] csFiles = Directory.GetFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        string[] mutatingCoreCalls =
        [
            "OptimizationEngine.ApplyAsync(",
            "StartupManager.SetStartupEntryEnabledAsync(",
            "StorageAnalyzer.ExecuteConfirmedCleanupAsync(",
            "PowerBatteryService.SwitchPowerPlanAsync(",
            "PrivacyService.SetPrivacyControlAsync(",
            "DriverDiscoveryService.InstallVerifiedDriverPackageAsync(",
            "OptimizationEngine.RollbackTransactionAsync(",
            "OptimizationEngine.RollbackBatchAsync("
        ];

        var verifiedTargets = new HashSet<string>(StringComparer.Ordinal);

        foreach (string file in csFiles)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string currentAndPrev = i > 0
                    ? lines[i - 1].TrimEnd() + lines[i].TrimStart()
                    : lines[i];

                foreach (string call in mutatingCoreCalls)
                {
                    if (!lines[i].Contains(call, StringComparison.Ordinal) &&
                        !currentAndPrev.Contains(call, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    verifiedTargets.Add(call);

                    // Inspect the preceding method body window (up to 70 lines above the call)
                    int startLine = Math.Max(0, i - 70);
                    string precedingBlock = string.Join('\n', lines.Skip(startLine).Take(i - startLine));

                    Assert.True(
                        precedingBlock.Contains("ChangePreviewDialog", StringComparison.Ordinal) &&
                        precedingBlock.Contains("ShowDialogAsync", StringComparison.Ordinal) &&
                        precedingBlock.Contains("ContentDialogResult.Primary", StringComparison.Ordinal),
                        $"Mutating call '{call}' at {Path.GetFileName(file)}:{i + 1} MUST be gated by ChangePreviewDialog + ShowDialogAsync + ContentDialogResult.Primary check.");
                }
            }
        }

        // Verify all 8 mutating call sites exist and were audited
        foreach (string expectedCall in mutatingCoreCalls)
        {
            Assert.True(verifiedTargets.Contains(expectedCall), $"Expected mutating call site '{expectedCall}' was not found in PcSteward.App.");
        }
    }

    [Fact]
    public void AppStartupAndCliVerification_EnforceOfflineDefaultScan_AndSafeReportPathValidation()
    {
        string appRoot = LocateAppRoot();

        // 1. Default startup read-only scan MUST pass queryWindowsUpdateOnline: false
        string appStateSrc = File.ReadAllText(Path.Combine(appRoot, "Services", "AppStateService.cs"));
        Assert.Contains("ScanInstalledDriversAsync(profile, queryWindowsUpdateOnline: false", appStateSrc, StringComparison.Ordinal);

        // 2. MainWindow --verify-and-exit MUST validate path through TryValidateSafeReportPath
        string mainWindowSrc = File.ReadAllText(Path.Combine(appRoot, "MainWindow.xaml.cs"));
        Assert.Contains("UiHelpers.TryValidateSafeReportPath", mainWindowSrc, StringComparison.Ordinal);

        // 3. DriversViewModel local .inf preview MUST run firmware, declared catalog, and cryptographic INF attestation checks
        string driversVmSrc = File.ReadAllText(Path.Combine(appRoot, "ViewModels", "DriversViewModel.cs"));
        Assert.Contains("SecurityPolicyGuard.ValidateLocalPackagePath", driversVmSrc, StringComparison.Ordinal);
        Assert.Contains("SecurityPolicyGuard.EnsureInfFileIsNotFirmware", driversVmSrc, StringComparison.Ordinal);
        Assert.Contains("SecurityPolicyGuard.ExtractDeclaredCatalogFiles", driversVmSrc, StringComparison.Ordinal);
        Assert.Contains("WindowsDriverDiscoveryService.VerifyInfAttestedByCatalog", driversVmSrc, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportedRedactedDiagnosticReport_ContainsZeroPersistentHardwareIdentifiers()
    {
        string outputPath = Path.Combine(_tempDir, "redacted-report.json");
        var settingsSvc = new JsonSettingsService(Path.Combine(_tempDir, "settings.json"));
        HardwareProfile profile = TestProfiles.CreateLaptopWin11Profile();
        var powerSnap = new PowerBatterySnapshot(
            IsLaptop: true,
            Battery: profile.Battery,
            ActivePowerPlan: new PowerPlanInfo("381b4222-f694-41f0-9685-ff5bb260df2e", "Balanced", true, "Balanced", true, "None"),
            AvailablePlans: [],
            IsModernStandbyLikely: true,
            Thermal: new ThermalDiagnostic(100, 95, 48.0, false, "Standard API", "No Ring-0 drivers"),
            Recommendations: ["Looks good."]);

        string savedPath = await settingsSvc.ExportRedactedDiagnosticReportAsync(profile, powerSnap, [], outputPath);
        Assert.True(File.Exists(savedPath));

        string json = await File.ReadAllTextAsync(savedPath);
        Assert.Contains("Local redacted report", json, StringComparison.OrdinalIgnoreCase);

        foreach (string forbidden in SecurityPolicyGuard.ProhibitedIdentifierPropertyNames)
        {
            Assert.DoesNotContain($"\"{forbidden}\"", json, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string LocateAppRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "PcSteward.sln")))
            {
                return Path.Combine(dir, "src", "PcSteward.App");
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
}
