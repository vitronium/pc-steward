using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.Core.Models;
using PcSteward.Core.Security;
using PcSteward.Core.Services;
using Windows.UI.ViewManagement;

namespace PcSteward.App.Services;

public sealed partial class AppStateService : ObservableObject
{
    private UISettings? _uiSettings;
    private AccessibilitySettings? _accessibilitySettings;
    private readonly SemaphoreSlim _dialogSemaphore = new(1, 1);
    private readonly SemaphoreSlim _scanSemaphore = new(1, 1);

    private AppThemePreference? _sessionThemeOverride;

    public static AppStateService Instance { get; } = new();

    // Core services
    public INetworkAuditLog NetworkAuditLog { get; }
    public ISystemCommandRunner CommandRunner { get; }
    public IRegistryAccessor RegistryAccessor { get; }
    public IElevationService ElevationService { get; }
    public IRestorePointService RestorePointService { get; }
    public ISettingsService SettingsService { get; }
    public ITransactionJournalService JournalService { get; }
    public IHardwareScannerService HardwareScanner { get; }
    public IStartupManagerService StartupManager { get; }
    public IStorageAnalyzerService StorageAnalyzer { get; }
    public IPowerBatteryService PowerBatteryService { get; }
    public IPrivacyService PrivacyService { get; }
    public IDriverDiscoveryService DriverDiscoveryService { get; }
    public IOptimizationEngine OptimizationEngine { get; }
    public IMeasurementService MeasurementService { get; }

    // Window & UI threading hooks
    public XamlRoot? RootXamlRoot { get; set; }
    public nint WindowHandle { get; set; }
    public DispatcherQueue? UiDispatcher { get; set; }
    public CliLaunchOptions LaunchOptions { get; set; } = new(null, null, null);

    // Events
    public event Action<string, string, InfoBarSeverity, bool>? StatusAnnounced;
    public event Action<string>? NavigationRequested;
    public event Action? AppearanceChanged;
    public event Action? StateRefreshed;

    // Shared observable state
    [ObservableProperty]
    private AppSettingsModel _settings;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _scanProgressMessage = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _lastFullScanUtc;

    [ObservableProperty]
    private HardwareProfile? _hardwareProfile;

    [ObservableProperty]
    private PowerBatterySnapshot? _powerBatterySnapshot;

    [ObservableProperty]
    private CleanupScanResult? _storageScanResult;

    [ObservableProperty]
    private IReadOnlyList<StartupEntry> _startupEntries = [];

    [ObservableProperty]
    private IReadOnlyList<OptimizationEvaluation> _optimizationEvaluations = [];

    [ObservableProperty]
    private IReadOnlyList<InstalledDriverInfo> _drivers = [];

    [ObservableProperty]
    private bool _hasCheckedWindowsUpdateForDrivers;

    [ObservableProperty]
    private IReadOnlyList<PrivacySettingItem> _privacySettings = [];

    [ObservableProperty]
    private IReadOnlyList<TransactionJournalEntry> _journalEntries = [];

    [ObservableProperty]
    private IReadOnlyList<SystemSnapshot> _savedSnapshots = [];

    [ObservableProperty]
    private bool _isHighContrast;

    [ObservableProperty]
    private string _highContrastScheme = string.Empty;

    [ObservableProperty]
    private bool _windowsAnimationsEnabled = true;

    public bool IsElevated => ElevationService.IsElevated;
    public string SessionPrivilegeLabel => IsElevated ? "Administrator" : "Standard User";

    public bool IsReducedMotionActive =>
        Settings.ReducedMotionOverride ?? !WindowsAnimationsEnabled;

    public ElementTheme EffectiveTheme
    {
        get
        {
            // When Windows High Contrast is active, always let system High Contrast govern
            if (IsHighContrast)
            {
                return ElementTheme.Default;
            }

            AppThemePreference pref = _sessionThemeOverride ?? Settings.ThemePreference;
            return pref switch
            {
                AppThemePreference.Light => ElementTheme.Light,
                AppThemePreference.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default
            };
        }
    }

    public AppStateService()
    {
        NetworkAuditLog = new NetworkAuditLog();
        CommandRunner = new WindowsSystemCommandRunner();
        RegistryAccessor = new WindowsRegistryAccessor();
        ElevationService = new WindowsElevationService();
        RestorePointService = new WindowsRestorePointService(ElevationService);
        SettingsService = new JsonSettingsService();
        JournalService = new JsonTransactionJournalService();
        HardwareScanner = new WindowsHardwareScannerService(RegistryAccessor);
        StartupManager = new WindowsStartupManagerService(RegistryAccessor, ElevationService, JournalService);
        StorageAnalyzer = new WindowsStorageAnalyzerService(JournalService, ElevationService);
        PowerBatteryService = new WindowsPowerBatteryService(CommandRunner, JournalService, ElevationService);
        PrivacyService = new WindowsPrivacyService(RegistryAccessor, JournalService);

        var wuQuery = new ComWindowsUpdateDriverQuery(NetworkAuditLog);
        DriverDiscoveryService = new WindowsDriverDiscoveryService(CommandRunner, ElevationService, wuQuery, JournalService);

        OptimizationEngine = new SafeOptimizationEngine(
            RegistryAccessor,
            JournalService,
            ElevationService,
            RestorePointService,
            StartupManager,
            PowerBatteryService,
            DriverDiscoveryService);

        MeasurementService = new WindowsMeasurementService(JournalService);

        _settings = SettingsService.Load();

        RefreshAccessibilityEnvironment();
    }

    public void ApplySessionThemeOverride(AppThemePreference? themeOverride)
    {
        _sessionThemeOverride = themeOverride;
        NotifyAppearanceChanged();
    }

    public void SaveSettingsAndNotify()
    {
        _sessionThemeOverride = null;
        SettingsService.Save(Settings);
        NotifyAppearanceChanged();
    }

    public void AnnounceStatus(
        string title,
        string message,
        InfoBarSeverity severity = InfoBarSeverity.Informational,
        bool showElevateAction = false)
    {
        RunOnUiThread(() => StatusAnnounced?.Invoke(title, message, severity, showElevateAction));
    }

    public void RequestNavigation(string pageTag)
    {
        RunOnUiThread(() => NavigationRequested?.Invoke(pageTag));
    }

    private static readonly HashSet<string> ValidPageTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "overview", "hardware", "performance", "drivers", "startup",
        "storage", "privacy", "power", "history", "settings"
    };

    public bool TryRelaunchElevated(string? currentPageTag = null)
    {
        string? safeTag = !string.IsNullOrWhiteSpace(currentPageTag) && ValidPageTags.Contains(currentPageTag.Trim())
            ? currentPageTag.Trim().ToLowerInvariant()
            : null;
        string? args = safeTag is null ? null : $"--page {safeTag}";
        bool started = ElevationService.TryRelaunchElevated(args);
        if (!started)
        {
            AnnounceStatus(
                "Elevation cancelled",
                "PC Steward remains in Standard User mode. Read-only inspection and user-level controls remain available.",
                InfoBarSeverity.Informational);
        }

        return started;
    }

    public async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (RootXamlRoot is null)
        {
            return ContentDialogResult.None;
        }

        await _dialogSemaphore.WaitAsync();
        try
        {
            dialog.XamlRoot = RootXamlRoot;
            dialog.RequestedTheme = EffectiveTheme;
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogSemaphore.Release();
        }
    }

    public async Task RunFullReadOnlyScanAsync(CancellationToken cancellationToken = default)
    {
        if (!await _scanSemaphore.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            RunOnUiThread(() =>
            {
                IsScanning = true;
                ScanProgressMessage = "Running local read-only hardware and system scan...";
            });

            // Step 1: Hardware profile first (other services depend on it)
            HardwareProfile profile = await HardwareScanner.ScanAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // Step 2: Run independent read-only scans concurrently (zero network calls!)
            Task<PowerBatterySnapshot> powerTask = PowerBatteryService.InspectPowerAndBatteryAsync(profile, cancellationToken);
            Task<CleanupScanResult> storageTask = StorageAnalyzer.ScanStorageAndTempAsync(cancellationToken);
            Task<IReadOnlyList<StartupEntry>> startupTask = StartupManager.ScanStartupEntriesAsync(cancellationToken);
            Task<IReadOnlyList<OptimizationEvaluation>> optTask = OptimizationEngine.EvaluateAllAsync(profile, cancellationToken);
            Task<IReadOnlyList<InstalledDriverInfo>> driverTask = DriverDiscoveryService.ScanInstalledDriversAsync(profile, queryWindowsUpdateOnline: false, cancellationToken);
            Task<IReadOnlyList<TransactionJournalEntry>> journalTask = JournalService.GetEntriesAsync(cancellationToken);
            Task<IReadOnlyList<SystemSnapshot>> snapshotTask = MeasurementService.GetSavedSnapshotsAsync(cancellationToken);
            IReadOnlyList<PrivacySettingItem> privacy = PrivacyService.GetPrivacySettings();

            await Task.WhenAll(powerTask, storageTask, startupTask, optTask, driverTask, journalTask, snapshotTask).ConfigureAwait(false);

            DateTimeOffset completedAt = DateTimeOffset.UtcNow;

            var tcs = new TaskCompletionSource();
            RunOnUiThread(() =>
            {
                HardwareProfile = profile;
                PowerBatterySnapshot = powerTask.Result;
                StorageScanResult = storageTask.Result;
                StartupEntries = startupTask.Result;
                OptimizationEvaluations = optTask.Result;
                Drivers = driverTask.Result;
                HasCheckedWindowsUpdateForDrivers = false;
                PrivacySettings = privacy;
                JournalEntries = journalTask.Result;
                SavedSnapshots = snapshotTask.Result;
                LastFullScanUtc = completedAt;
                IsScanning = false;
                ScanProgressMessage = string.Empty;
                StateRefreshed?.Invoke();
                tcs.TrySetResult();
            });
            await tcs.Task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            RunOnUiThread(() =>
            {
                IsScanning = false;
                ScanProgressMessage = string.Empty;
            });
        }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                IsScanning = false;
                ScanProgressMessage = string.Empty;
            });
            AnnounceStatus("Scan encountered an issue", ex.Message, InfoBarSeverity.Warning);
        }
        finally
        {
            _scanSemaphore.Release();
        }
    }

    public async Task RefreshOptimizationsAsync(CancellationToken cancellationToken = default)
    {
        if (HardwareProfile is null)
        {
            return;
        }

        IReadOnlyList<OptimizationEvaluation> evals = await OptimizationEngine.EvaluateAllAsync(HardwareProfile, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TransactionJournalEntry> journal = await JournalService.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        RunOnUiThread(() =>
        {
            OptimizationEvaluations = evals;
            JournalEntries = journal;
            StateRefreshed?.Invoke();
        });
    }

    public async Task RefreshStartupAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<StartupEntry> entries = await StartupManager.ScanStartupEntriesAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TransactionJournalEntry> journal = await JournalService.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        RunOnUiThread(() =>
        {
            StartupEntries = entries;
            JournalEntries = journal;
            StateRefreshed?.Invoke();
        });
    }

    public async Task RefreshStorageAsync(CancellationToken cancellationToken = default)
    {
        CleanupScanResult result = await StorageAnalyzer.ScanStorageAndTempAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TransactionJournalEntry> journal = await JournalService.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        RunOnUiThread(() =>
        {
            StorageScanResult = result;
            JournalEntries = journal;
            StateRefreshed?.Invoke();
        });
    }

    public async Task RefreshPowerBatteryAsync(CancellationToken cancellationToken = default)
    {
        if (HardwareProfile is null)
        {
            return;
        }

        PowerBatterySnapshot snap = await PowerBatteryService.InspectPowerAndBatteryAsync(HardwareProfile, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TransactionJournalEntry> journal = await JournalService.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        RunOnUiThread(() =>
        {
            PowerBatterySnapshot = snap;
            JournalEntries = journal;
            StateRefreshed?.Invoke();
        });
    }

    public async Task RefreshPrivacyAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PrivacySettingItem> items = PrivacyService.GetPrivacySettings();
        IReadOnlyList<TransactionJournalEntry> journal = await JournalService.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        RunOnUiThread(() =>
        {
            PrivacySettings = items;
            JournalEntries = journal;
            StateRefreshed?.Invoke();
        });
    }

    public async Task ScanDriversAsync(bool queryWindowsUpdateOnline, CancellationToken cancellationToken = default)
    {
        if (HardwareProfile is null)
        {
            return;
        }

        IReadOnlyList<InstalledDriverInfo> list = await DriverDiscoveryService
            .ScanInstalledDriversAsync(HardwareProfile, queryWindowsUpdateOnline, cancellationToken)
            .ConfigureAwait(false);

        RunOnUiThread(() =>
        {
            Drivers = list;
            HasCheckedWindowsUpdateForDrivers = queryWindowsUpdateOnline;
            StateRefreshed?.Invoke();
        });
    }

    public async Task RefreshJournalAndSnapshotsAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<TransactionJournalEntry> journal = await JournalService.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<SystemSnapshot> snapshots = await MeasurementService.GetSavedSnapshotsAsync(cancellationToken).ConfigureAwait(false);
        RunOnUiThread(() =>
        {
            JournalEntries = journal;
            SavedSnapshots = snapshots;
            StateRefreshed?.Invoke();
        });
    }

    public void RefreshAccessibilityEnvironment()
    {
        bool prevHc = IsHighContrast;
        string prevScheme = HighContrastScheme;
        bool prevAnim = WindowsAnimationsEnabled;

        try
        {
            _accessibilitySettings ??= new AccessibilitySettings();
            IsHighContrast = _accessibilitySettings.HighContrast;
            HighContrastScheme = _accessibilitySettings.HighContrastScheme ?? string.Empty;
        }
        catch
        {
            IsHighContrast = false;
            HighContrastScheme = string.Empty;
        }

        try
        {
            _uiSettings ??= new UISettings();
            WindowsAnimationsEnabled = _uiSettings.AnimationsEnabled;
        }
        catch
        {
            WindowsAnimationsEnabled = true;
        }

        if (prevHc != IsHighContrast ||
            !string.Equals(prevScheme, HighContrastScheme, StringComparison.Ordinal) ||
            prevAnim != WindowsAnimationsEnabled)
        {
            NotifyAppearanceChanged();
        }
    }

    private void NotifyAppearanceChanged()
    {
        RunOnUiThread(() =>
        {
            OnPropertyChanged(nameof(EffectiveTheme));
            OnPropertyChanged(nameof(IsReducedMotionActive));
            AppearanceChanged?.Invoke();
        });
    }

    public void RunOnUiThread(Action action)
    {
        if (UiDispatcher is null || UiDispatcher.HasThreadAccess)
        {
            action();
        }
        else
        {
            UiDispatcher.TryEnqueue(() => action());
        }
    }
}
