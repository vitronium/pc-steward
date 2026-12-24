using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using PcSteward.App.Services;
using PcSteward.App.Views;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace PcSteward.App;

public sealed partial class MainWindow : Window
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };

    private readonly AppStateService _state = AppStateService.Instance;
    private readonly Dictionary<string, (Type PageType, NavigationViewItem NavItem)> _routes;
    private string _currentPageTag = "overview";
    private bool _initialized;

    public MainWindow()
    {
        InitializeComponent();

        _routes = new Dictionary<string, (Type, NavigationViewItem)>(StringComparer.OrdinalIgnoreCase)
        {
            ["overview"] = (typeof(OverviewPage), NavOverview),
            ["hardware"] = (typeof(HardwarePage), NavHardware),
            ["performance"] = (typeof(PerformancePage), NavPerformance),
            ["drivers"] = (typeof(DriversPage), NavDrivers),
            ["startup"] = (typeof(StartupPage), NavStartup),
            ["storage"] = (typeof(StoragePage), NavStorage),
            ["privacy"] = (typeof(PrivacyPage), NavPrivacy),
            ["power"] = (typeof(PowerBatteryPage), NavPower),
            ["history"] = (typeof(HistoryPage), NavHistory),
            ["settings"] = (typeof(SettingsPage), NavSettings)
        };

        ConfigureWindowChrome();

        _state.UiDispatcher = DispatcherQueue;
        _state.StatusAnnounced += OnStatusAnnounced;
        _state.NavigationRequested += NavigateToSection;
        _state.AppearanceChanged += ApplyThemeAndMotion;

        Activated += (_, _) =>
        {
            _state.RefreshAccessibilityEnvironment();
            ApplyThemeAndMotion();
        };
        RootGrid.ActualThemeChanged += (_, _) =>
        {
            _state.RefreshAccessibilityEnvironment();
        };

        Closed += OnWindowClosed;
    }

    private void ConfigureWindowChrome()
    {
        Title = "PC Steward";

        nint hwnd = WindowNative.GetWindowHandle(this);
        _state.WindowHandle = hwnd;

        WindowId windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        AppWindow appWindow = AppWindow.GetFromWindowId(windowId);

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "pc-steward.ico");
        if (File.Exists(iconPath))
        {
            appWindow.SetIcon(iconPath);
        }

        // Clean default window dimensions constrained to display work area
        DisplayArea? displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Nearest);
        int targetW = 1280;
        int targetH = 840;
        if (displayArea is not null)
        {
            targetW = Math.Min(targetW, Math.Max(800, displayArea.WorkArea.Width - 60));
            targetH = Math.Min(targetH, Math.Max(600, displayArea.WorkArea.Height - 60));
        }

        appWindow.Resize(new SizeInt32(targetW, targetH));
    }

    private async void OnRootGridLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        _state.RootXamlRoot = RootGrid.XamlRoot;
        ApplyThemeAndMotion();

        CliLaunchOptions cli = _state.LaunchOptions;
        string startTag = !string.IsNullOrWhiteSpace(cli.InitialPage) && _routes.ContainsKey(cli.InitialPage)
            ? cli.InitialPage
            : "overview";

        NavigateToSection(startTag);

        if (!string.IsNullOrWhiteSpace(cli.VerifyReportPath))
        {
            await RunAutomatedVerificationAndExitAsync(cli.VerifyReportPath);
            return;
        }

        // Standard startup: run strictly read-only local scan asynchronously
        await _state.RunFullReadOnlyScanAsync();
    }

    private void ApplyThemeAndMotion()
    {
        RootGrid.RequestedTheme = _state.EffectiveTheme;
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is NavigationViewItem item && item.Tag is string tag)
        {
            NavigateToSection(tag);
        }
    }

    public void NavigateToSection(string pageTag)
    {
        if (!_routes.TryGetValue(pageTag, out var route))
        {
            route = _routes["overview"];
            pageTag = "overview";
        }

        _currentPageTag = pageTag;

        if (!ReferenceEquals(MainNavigationView.SelectedItem, route.NavItem))
        {
            MainNavigationView.SelectedItem = route.NavItem;
        }

        if (ContentFrame.CurrentSourcePageType != route.PageType)
        {
            NavigationTransitionInfo transition = _state.IsReducedMotionActive
                ? new SuppressNavigationTransitionInfo()
                : new EntranceNavigationTransitionInfo();

            ContentFrame.Navigate(route.PageType, null, transition);
        }
    }

    private void OnStatusAnnounced(string title, string message, InfoBarSeverity severity, bool showElevateAction)
    {
        GlobalStatusInfoBar.Title = title;
        GlobalStatusInfoBar.Message = message;
        GlobalStatusInfoBar.Severity = severity;
        GlobalElevateButton.Visibility = showElevateAction && !_state.IsElevated
            ? Visibility.Visible
            : Visibility.Collapsed;
        GlobalStatusInfoBar.IsOpen = true;

        // Explicitly raise UIA LiveRegionChanged event so Windows Narrator announces status immediately
        AutomationPeer? peer = FrameworkElementAutomationPeer.FromElement(GlobalStatusInfoBar);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OnGlobalElevateClick(object sender, RoutedEventArgs e)
    {
        _state.TryRelaunchElevated(_currentPageTag);
    }

    private void OnNavShortcutInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        string? target = sender.Key switch
        {
            VirtualKey.Number1 => "overview",
            VirtualKey.Number2 => "hardware",
            VirtualKey.Number3 => "performance",
            VirtualKey.Number4 => "drivers",
            VirtualKey.Number5 => "startup",
            VirtualKey.Number6 => "storage",
            VirtualKey.Number7 => "privacy",
            VirtualKey.Number8 => "power",
            VirtualKey.Number9 => "history",
            VirtualKey.Number0 => "settings",
            _ => null
        };

        if (target is not null)
        {
            NavigateToSection(target);
            args.Handled = true;
        }
    }

    private async void OnRefreshShortcutInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await _state.RunFullReadOnlyScanAsync();
        _state.AnnounceStatus("System scan refreshed", "Completed local read-only refresh (F5).", InfoBarSeverity.Informational);
    }

    private async Task RunAutomatedVerificationAndExitAsync(string reportJsonPath)
    {
        var pageReports = new List<object>();
        string[] orderedSections =
        [
            "overview",
            "hardware",
            "performance",
            "drivers",
            "startup",
            "storage",
            "privacy",
            "power",
            "history",
            "settings"
        ];

        try
        {
            await _state.RunFullReadOnlyScanAsync();

            foreach (string section in orderedSections)
            {
                NavigateToSection(section);
                await Task.Delay(220);
                ContentFrame.UpdateLayout();

                Page? currentPage = ContentFrame.Content as Page;
                pageReports.Add(new
                {
                    section,
                    pageType = currentPage?.GetType().Name ?? "None",
                    rendered = currentPage is not null && currentPage.ActualWidth > 0 && currentPage.ActualHeight > 0,
                    actualWidth = Math.Round(currentPage?.ActualWidth ?? 0, 1),
                    actualHeight = Math.Round(currentPage?.ActualHeight ?? 0, 1)
                });
            }
        }
        catch (Exception ex)
        {
            App.CapturedUnhandledExceptions.Add($"VerifyHarness: {ex.GetType().Name}: {ex.Message}");
        }

        var report = new
        {
            verifiedAtUtc = DateTimeOffset.UtcNow,
            application = "PC Steward 1.0.0",
            passed = App.CapturedUnhandledExceptions.Count == 0 && pageReports.Count == 10,
            unhandledExceptions = App.CapturedUnhandledExceptions,
            accessibilityAndAppearance = new
            {
                effectiveTheme = _state.EffectiveTheme.ToString(),
                isHighContrast = _state.IsHighContrast,
                windowsAnimationsEnabled = _state.WindowsAnimationsEnabled,
                isReducedMotionActive = _state.IsReducedMotionActive,
                sessionPrivilege = _state.SessionPrivilegeLabel
            },
            liveReadOnlyMetrics = new
            {
                osCaption = _state.HardwareProfile?.OperatingSystem.Caption,
                osBuild = _state.HardwareProfile?.OperatingSystem.BuildNumber,
                osCompatibility = _state.HardwareProfile?.OperatingSystem.CompatibilityStatus,
                cpuName = _state.HardwareProfile?.Cpu.Name,
                gpuCount = _state.HardwareProfile?.Gpus.Count ?? 0,
                displayCount = _state.HardwareProfile?.Displays.Count ?? 0,
                storageDeviceCount = _state.HardwareProfile?.StorageDevices.Count ?? 0,
                fixedVolumeCount = _state.StorageScanResult?.Drives.Count ?? 0,
                cleanupCategoryCount = _state.StorageScanResult?.Categories.Count ?? 0,
                startupEntryCount = _state.StartupEntries.Count,
                driverCount = _state.Drivers.Count,
                optimizationCount = _state.OptimizationEvaluations.Count,
                privacyControlCount = _state.PrivacySettings.Count,
                powerPlanCount = _state.PowerBatterySnapshot?.AvailablePlans.Count ?? 0,
                journalEntryCount = _state.JournalEntries.Count,
                savedSnapshotCount = _state.SavedSnapshots.Count,
                networkRequestsMadeByDefault = _state.NetworkAuditLog.GetEntries().Count
            },
            pagesVisited = pageReports
        };

        try
        {
            if (UiHelpers.TryValidateSafeReportPath(reportJsonPath, out string safeReportPath))
            {
                string? dir = Path.GetDirectoryName(safeReportPath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonSerializer.Serialize(report, ReportJsonOptions);
                await File.WriteAllTextAsync(safeReportPath, json);
            }
        }
        catch
        {
            // Ignore file error on exit
        }

        int exitCode = App.CapturedUnhandledExceptions.Count == 0 ? 0 : 1;
        Environment.Exit(exitCode);
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _state.StatusAnnounced -= OnStatusAnnounced;
        _state.NavigationRequested -= NavigateToSection;
        _state.AppearanceChanged -= ApplyThemeAndMotion;
    }
}
