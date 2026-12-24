using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;
    private bool _suppressSave;

    public IReadOnlyList<string> ThemeOptions { get; } =
    [
        "Follow Windows System Preference",
        "Light Mode",
        "Dark Mode"
    ];

    public IReadOnlyList<string> ReducedMotionOptions { get; } =
    [
        "Follow Windows Animation Setting",
        "Always Reduce Motion (Disable Transitions)",
        "Allow Standard Fluent Transitions"
    ];

    [ObservableProperty] private int _selectedThemeIndex;
    [ObservableProperty] private int _selectedReducedMotionIndex;
    [ObservableProperty] private bool _allowExternalDriverLookups;
    [ObservableProperty] private bool _createRestorePointBeforeAdminChanges;
    [ObservableProperty] private string _driverBackupDirectory = string.Empty;

    [ObservableProperty] private string _highContrastStatusText = "Standard Contrast";
    [ObservableProperty] private StatusBadgeVariant _highContrastBadgeVariant = StatusBadgeVariant.Neutral;
    [ObservableProperty] private string _highContrastDetailNote = string.Empty;

    [ObservableProperty] private string _motionStatusSummary = string.Empty;
    [ObservableProperty] private string _settingsFilePath = string.Empty;
    [ObservableProperty] private string _journalFilePath = string.Empty;
    [ObservableProperty] private bool _isExporting;

    public SettingsViewModel()
    {
        SettingsFilePath = _state.SettingsService.SettingsFilePath;
        JournalFilePath = _state.JournalService.JournalFilePath;
        LoadFromState();
    }

    public void LoadFromState()
    {
        _suppressSave = true;
        try
        {
            AppSettingsModel s = _state.Settings;
            SelectedThemeIndex = s.ThemePreference switch
            {
                AppThemePreference.Light => 1,
                AppThemePreference.Dark => 2,
                _ => 0
            };

            SelectedReducedMotionIndex = s.ReducedMotionOverride switch
            {
                true => 1,
                false => 2,
                null => 0
            };

            AllowExternalDriverLookups = s.AllowExternalDriverLookups;
            CreateRestorePointBeforeAdminChanges = s.CreateRestorePointBeforeAdminChanges;
            DriverBackupDirectory = s.DriverBackupDirectory;

            RefreshAccessibilityReadouts();
        }
        finally
        {
            _suppressSave = false;
        }
    }

    public void RefreshAccessibilityReadouts()
    {
        if (_state.IsHighContrast)
        {
            string scheme = string.IsNullOrWhiteSpace(_state.HighContrastScheme)
                ? "System High Contrast"
                : _state.HighContrastScheme;
            HighContrastStatusText = $"High Contrast Active ({scheme})";
            HighContrastBadgeVariant = StatusBadgeVariant.Verified;
            HighContrastDetailNote = "Windows High Contrast mode is active. PC Steward automatically switches to SystemColor* theme dictionaries and overrides manual Light/Dark tints.";
        }
        else
        {
            HighContrastStatusText = "Standard Theme Active";
            HighContrastBadgeVariant = StatusBadgeVariant.Neutral;
            HighContrastDetailNote = "When Windows Contrast Themes (Aquatic, Desert, Dusk, Night Sky) are enabled in Settings -> Accessibility -> Contrast themes, PC Steward adapts automatically.";
        }

        string winState = _state.WindowsAnimationsEnabled ? "Windows animations ON" : "Windows animations OFF (Reduced Motion)";
        string effective = _state.IsReducedMotionActive ? "Reduced Motion ACTIVE (page transitions suppressed)" : "Standard minimal transitions active";
        MotionStatusSummary = $"{winState}  •  Effective app behavior: {effective}";
    }

    partial void OnSelectedThemeIndexChanged(int value)
    {
        if (_suppressSave) return;
        _state.Settings.ThemePreference = value switch
        {
            1 => AppThemePreference.Light,
            2 => AppThemePreference.Dark,
            _ => AppThemePreference.System
        };
        _state.SaveSettingsAndNotify();
        RefreshAccessibilityReadouts();
    }

    partial void OnSelectedReducedMotionIndexChanged(int value)
    {
        if (_suppressSave) return;
        _state.Settings.ReducedMotionOverride = value switch
        {
            1 => true,
            2 => false,
            _ => null
        };
        _state.SaveSettingsAndNotify();
        RefreshAccessibilityReadouts();
    }

    partial void OnAllowExternalDriverLookupsChanged(bool value)
    {
        if (_suppressSave) return;
        _state.Settings.AllowExternalDriverLookups = value;
        _state.SaveSettingsAndNotify();
        _state.AnnounceStatus(
            "External driver lookup preference updated",
            value
                ? "Opt-in Windows Update driver lookup enabled for future checks (still requires clicking Check Windows Update; zero background calls)."
                : "External driver lookups disabled by default (PC Steward will prompt before querying Windows Update).",
            InfoBarSeverity.Informational);
    }

    partial void OnCreateRestorePointBeforeAdminChangesChanged(bool value)
    {
        if (_suppressSave) return;
        _state.Settings.CreateRestorePointBeforeAdminChanges = value;
        _state.SaveSettingsAndNotify();
    }

    [RelayCommand]
    private async Task ChooseDriverBackupFolderAsync()
    {
        string? folder = await UiHelpers.PickFolderAsync(_state.WindowHandle);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        string trimmed = folder.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.IndexOf(':', startIndex: Math.Min(trimmed.Length, 2)) >= 0 ||
            (Directory.Exists(trimmed) && (File.GetAttributes(trimmed) & FileAttributes.ReparsePoint) != 0))
        {
            _state.AnnounceStatus(
                "Driver backup folder rejected",
                "Driver backups must be stored in a local, non-symlink directory (UNC paths and junction points are blocked by security policy).",
                InfoBarSeverity.Warning);
            return;
        }

        string normalized = Path.GetFullPath(trimmed);
        DriverBackupDirectory = normalized;
        _state.Settings.DriverBackupDirectory = normalized;
        _state.SaveSettingsAndNotify();
        _state.AnnounceStatus("Driver backup folder updated", $"Exported pnputil backups will be saved to '{normalized}'.", InfoBarSeverity.Success);
    }

    [RelayCommand]
    private void ResetDriverBackupFolder()
    {
        string defaultPath = new AppSettingsModel().DriverBackupDirectory;
        DriverBackupDirectory = defaultPath;
        _state.Settings.DriverBackupDirectory = defaultPath;
        _state.SaveSettingsAndNotify();
        _state.AnnounceStatus("Driver backup folder reset", $"Restored default folder '{defaultPath}'.", InfoBarSeverity.Informational);
    }

    [RelayCommand]
    private async Task ExportRedactedDiagnosticReportAsync()
    {
        if (_state.HardwareProfile is null || _state.PowerBatterySnapshot is null)
        {
            _state.AnnounceStatus("Scan required first", "Wait for the read-only system scan to finish before exporting a diagnostic report.", InfoBarSeverity.Warning);
            return;
        }

        string suggested = $"pc-steward-diagnostic-{DateTime.Now:yyyyMMdd-HHmm}.json";
        string? path = await UiHelpers.PickSaveFileAsync(_state.WindowHandle, suggested, "JSON Diagnostic Report", ".json");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        IsExporting = true;
        try
        {
            string saved = await _state.SettingsService.ExportRedactedDiagnosticReportAsync(
                _state.HardwareProfile,
                _state.PowerBatterySnapshot,
                _state.JournalEntries,
                path);

            _state.AnnounceStatus(
                "Redacted diagnostic report exported",
                $"Saved local JSON report to '{saved}'. No serial numbers, SMBIOS UUIDs, MAC addresses, or personal files were included.",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            _state.AnnounceStatus("Export failed", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    private void OpenNetworkAudit()
    {
        _state.RequestNavigation("privacy");
    }
}
