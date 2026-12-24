using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.ViewModels;

public sealed class DriveUsageDisplayItem
{
    public DriveUsageInfo Info { get; }

    public string HeaderTitle => $"{Info.RootPath}  {Info.VolumeLabel}";
    public string MetaLine => $"{Info.FileSystem}  •  {(Info.IsSystemDrive ? "Windows System Drive" : "Fixed Volume")}";
    public double UsedPercent => Info.UsedPercent;
    public string UsageSummary => $"{UiHelpers.FormatBytes(Info.UsedBytes)} used of {UiHelpers.FormatBytes(Info.TotalBytes)} ({Info.UsedPercent:F1}%)  •  {UiHelpers.FormatBytes(Info.FreeBytes)} free";
    public string StatusText => Info.LowSpaceWarning ? "Low Free Space" : "Healthy Headroom";
    public StatusBadgeVariant StatusVariant => Info.LowSpaceWarning ? StatusBadgeVariant.Attention : StatusBadgeVariant.Verified;
    public string AccessibleUsageSummary => $"{HeaderTitle}: {UsageSummary}. Status: {StatusText}.";

    public DriveUsageDisplayItem(DriveUsageInfo info)
    {
        Info = info;
    }
}

public sealed partial class CleanupCategoryItemViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;

    public CleanupCategory Category { get; }

    [ObservableProperty]
    private bool? _isSelectedNullable;

    public bool IsSelected => IsSelectedNullable == true;

    public string Name => Category.Name;
    public string Description => Category.Description;
    public string SafetyNote => Category.SafetyNote;
    public bool RequiresAdmin => Category.RequiresElevation;
    public string SizeAndCountDisplay => $"{UiHelpers.FormatBytes(Category.TotalBytes)} across {Category.FileCount:N0} file(s)";
    public string TargetPathsDisplay => string.Join("\n", Category.TargetPaths);
    public string SkippedNote => Category.SkippedInaccessibleCount > 0
        ? $"{Category.SkippedInaccessibleCount:N0} inaccessible or reparse-point item(s) skipped during read-only scan."
        : "No inaccessible paths skipped during scan.";
    public Visibility AdminBadgeVisibility => Category.RequiresElevation ? Visibility.Visible : Visibility.Collapsed;
    public bool CanSelect => Category.FileCount > 0;

    public CleanupCategoryItemViewModel(CleanupCategory category, Action onSelectionChanged)
    {
        Category = category;
        _onSelectionChanged = onSelectionChanged;
        _isSelectedNullable = category.IsSelectedByDefault && category.FileCount > 0;
    }

    partial void OnIsSelectedNullableChanged(bool? value)
    {
        _onSelectionChanged();
    }
}

public sealed partial class StorageViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _totalReclaimableSummary = "Scanning allowlisted temporary folders...";
    [ObservableProperty] private string _selectedSummary = "0 categories selected (0.0 B)";
    [ObservableProperty] private bool _hasSelectedCategories;

    public ObservableCollection<DriveUsageDisplayItem> Drives { get; } = [];
    public ObservableCollection<CleanupCategoryItemViewModel> Categories { get; } = [];

    public Visibility DrivesEmptyVisibility => Drives.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public StorageViewModel()
    {
        RefreshFromState();
    }

    public void RefreshFromState()
    {
        CleanupScanResult? scan = _state.StorageScanResult;
        Drives.Clear();
        Categories.Clear();

        if (scan is null)
        {
            TotalReclaimableSummary = "Storage scan pending...";
            UpdateSelectedSummary();
            OnPropertyChanged(nameof(DrivesEmptyVisibility));
            return;
        }

        foreach (DriveUsageInfo drive in scan.Drives)
        {
            Drives.Add(new DriveUsageDisplayItem(drive));
        }

        foreach (CleanupCategory cat in scan.Categories)
        {
            Categories.Add(new CleanupCategoryItemViewModel(cat, UpdateSelectedSummary));
        }

        TotalReclaimableSummary =
            $"Scanned {UiHelpers.FormatTimestampLocal(scan.ScannedAtUtc)}  •  " +
            $"{UiHelpers.FormatBytes(scan.TotalReclaimableBytes)} found across {scan.Categories.Count} allowlisted temporary categories";

        UpdateSelectedSummary();
        OnPropertyChanged(nameof(DrivesEmptyVisibility));
    }

    private void UpdateSelectedSummary()
    {
        List<CleanupCategoryItemViewModel> selected = Categories.Where(c => c.IsSelected).ToList();
        long bytes = selected.Sum(c => c.Category.TotalBytes);
        int files = selected.Sum(c => c.Category.FileCount);

        HasSelectedCategories = selected.Count > 0;
        SelectedSummary = selected.Count > 0
            ? $"{selected.Count} category(ies) selected  •  {files:N0} file(s)  •  ~{UiHelpers.FormatBytes(bytes)} reclaimable"
            : "No temporary categories selected";
    }

    [RelayCommand]
    private async Task RescanStorageAsync()
    {
        IsBusy = true;
        try
        {
            await _state.RefreshStorageAsync();
            RefreshFromState();
            _state.AnnounceStatus("Storage scan complete", TotalReclaimableSummary, InfoBarSeverity.Informational);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ReviewAndCleanSelectedAsync()
    {
        List<CleanupCategory> selected = Categories.Where(c => c.IsSelected).Select(c => c.Category).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        bool needsAdmin = selected.Any(c => c.RequiresElevation);
        long totalBytes = selected.Sum(c => c.TotalBytes);
        int totalFiles = selected.Sum(c => c.FileCount);

        List<SettingChangePreview> previews = selected.Select(cat => new SettingChangePreview(
            "Allowlisted Temp Cleanup",
            string.Join("; ", cat.TargetPaths),
            cat.Name,
            $"{cat.FileCount:N0} file(s) ({UiHelpers.FormatBytes(cat.TotalBytes)})",
            "Delete eligible temp files (>5 min old; skip locked/symlinks)",
            IsReversible: false)).ToList();

        var dialog = new ChangePreviewDialog(new ChangePreviewRequest(
            Title: "Confirm Safe Temporary File Cleanup",
            Summary: $"About to clean {selected.Count} allowlisted temporary category(ies) totaling ~{UiHelpers.FormatBytes(totalBytes)} ({totalFiles:N0} files). Personal folders are never scanned or deleted.",
            RiskKind: RiskBadgeKind.LowRisk,
            RequiresElevation: needsAdmin,
            IsReversible: false,
            ReversalExplanation: "Non-reversible: deleted temporary cache files cannot be recreated by Undo (applications and Windows regenerate required caches automatically). Summary is recorded in Optimization History.",
            Changes: previews,
            AdditionalDisclosure: "SecurityPolicyGuard enforces strict allowlist boundaries: Documents, Desktop, Pictures, Music, Videos, Downloads, OneDrive, AppData\\Roaming, symbolic links, and files modified within the last 5 minutes are skipped unconditionally.",
            ShowRestorePointOption: false,
            PrimaryButtonLabel: "Confirm & Clean Selected"));

        if (await _state.ShowDialogAsync(dialog) != ContentDialogResult.Primary)
        {
            return;
        }

        IsBusy = true;
        try
        {
            CleanupExecutionResult res = await _state.StorageAnalyzer.ExecuteConfirmedCleanupAsync(
                selected,
                userConfirmed: true);

            await _state.RefreshStorageAsync();
            RefreshFromState();

            string msg = $"Removed {res.FilesDeleted:N0} temporary file(s) ({UiHelpers.FormatBytes(res.BytesFreed)} freed). Skipped {res.FilesSkippedLocked:N0} active/recent file(s).";
            if (res.Warnings.Count > 0)
            {
                msg += " " + string.Join(" ", res.Warnings.Take(2));
            }

            _state.AnnounceStatus(
                "Temporary cleanup completed",
                msg,
                res.Warnings.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success,
                showElevateAction: needsAdmin && !_state.IsElevated);
        }
        catch (Exception ex)
        {
            _state.AnnounceStatus("Cleanup error", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
