using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.ViewModels;

public sealed class JournalEntryItemViewModel
{
    public TransactionJournalEntry Entry { get; }
    public bool IsIntegrityValid { get; }

    public string TransactionId => Entry.TransactionId;
    public string Title => Entry.Title;
    public string Description => Entry.Description;
    public string TimestampDisplay => $"{UiHelpers.FormatTimestampLocal(Entry.TimestampUtc)} (UTC: {Entry.TimestampUtc:yyyy-MM-dd HH:mm:ss}Z)";
    public string CategoryAndAction => $"{Entry.Category}  •  {Entry.ActionType}  •  {(Entry.ElevationUsed ? "Administrator" : "Standard User")}";
    public string IntegrityBadgeText => IsIntegrityValid ? "SHA-256 Verified" : "Integrity Mismatch";
    public StatusBadgeVariant IntegrityBadgeVariant => IsIntegrityValid ? StatusBadgeVariant.Verified : StatusBadgeVariant.Blocked;

    public string StatusBadgeText => Entry.Status switch
    {
        TransactionStatus.Applied => "Applied",
        TransactionStatus.RolledBack => "Rolled Back",
        TransactionStatus.NonReversibleCompleted => "Non-Reversible",
        TransactionStatus.RollbackFailed => "Rollback Failed",
        _ => Entry.Status.ToString()
    };

    public StatusBadgeVariant StatusBadgeVariant => Entry.Status switch
    {
        TransactionStatus.Applied => StatusBadgeVariant.Verified,
        TransactionStatus.RolledBack => StatusBadgeVariant.Neutral,
        TransactionStatus.NonReversibleCompleted => StatusBadgeVariant.Caution,
        TransactionStatus.RollbackFailed => StatusBadgeVariant.Attention,
        _ => StatusBadgeVariant.Neutral
    };

    public bool CanUndo =>
        Entry.IsReversible &&
        Entry.Status is TransactionStatus.Applied or TransactionStatus.RollbackFailed &&
        IsIntegrityValid;

    public string UndoButtonLabel => Entry.Status == TransactionStatus.RolledBack
        ? "Rolled Back"
        : !Entry.IsReversible
            ? "Non-Reversible"
            : !IsIntegrityValid
                ? "Blocked (Hash)"
                : Entry.Status == TransactionStatus.RollbackFailed
                    ? "Retry Undo..."
                    : "Undo Change...";

    public string SnapshotDetailsText { get; }
    public string RestorePointInfo => Entry.RestorePointAttempted
        ? (Entry.RestorePointMessage ?? "Restore point attempted.")
        : "Not required for this action (individual snapshot recorded).";

    public string RolledBackInfo => Entry.RolledBackAtUtc is not null
        ? $"Reverted on {UiHelpers.FormatTimestampLocal(Entry.RolledBackAtUtc.Value)}"
        : "Not rolled back";

    public JournalEntryItemViewModel(TransactionJournalEntry entry, bool isIntegrityValid)
    {
        Entry = entry;
        IsIntegrityValid = isIntegrityValid;
        SnapshotDetailsText = BuildSnapshotDetails(entry);
    }

    private static string BuildSnapshotDetails(TransactionJournalEntry e)
    {
        var lines = new List<string>();
        foreach (RegistrySnapshot r in e.RegistrySnapshots)
        {
            string before = r.ExistedBefore ? $"{r.OriginalValueSerialized} ({r.OriginalValueKind})" : "Did not exist (Windows default)";
            lines.Add($"Registry: {r.Hive}\\{r.SubKeyPath}\\{r.ValueName}\n  Before: {before}\n  After:  {r.NewValueSerialized} ({r.NewValueKind})");
        }

        foreach (StartupSnapshot s in e.StartupSnapshots)
        {
            string before = s.ExistedInApprovedKey ? (s.WasEnabledBefore ? "Enabled" : "Disabled") : "Not set (Enabled default)";
            lines.Add($"StartupApproved: {s.Hive}\\{s.ApprovedSubKeyPath}\\{s.ValueName}\n  Before: {before}");
        }

        if (e.PowerPlanSnapshot is not null)
        {
            lines.Add($"Power Plan: '{e.PowerPlanSnapshot.OriginalSchemeName}' ({e.PowerPlanSnapshot.OriginalSchemeGuid}) -> '{e.PowerPlanSnapshot.NewSchemeName}' ({e.PowerPlanSnapshot.NewSchemeGuid})");
        }

        if (e.DriverBackupRecord is not null)
        {
            lines.Add($"Driver Backup: {e.DriverBackupRecord.DeviceName} ({e.DriverBackupRecord.InfName}, v{e.DriverBackupRecord.DriverVersion})\n  Path: {e.DriverBackupRecord.BackupDirectory}");
        }

        if (e.CleanupFilesRemoved is not null || e.CleanupBytesFreed is not null)
        {
            lines.Add($"Temp Cleanup: Removed {e.CleanupFilesRemoved ?? 0:N0} file(s), freed {UiHelpers.FormatBytes(e.CleanupBytesFreed ?? 0)} (non-reversible).");
        }

        if (lines.Count == 0)
        {
            lines.Add("No low-level snapshot payloads recorded.");
        }

        return string.Join("\n\n", lines);
    }
}

public sealed class SavedSnapshotDisplayItem
{
    public SystemSnapshot Snapshot { get; }

    public string Label => Snapshot.Label;
    public string TimestampDisplay => UiHelpers.FormatTimestampLocal(Snapshot.CapturedAtUtc);
    public string MetricsSummary =>
        $"Idle CPU: {(Snapshot.IdleCpuPercent is not null ? $"{Snapshot.IdleCpuPercent:F1}%" : "N/A")}  •  " +
        $"RAM Used: {Snapshot.MemoryUsedMb:N0} / {Snapshot.MemoryTotalMb:N0} MB  •  " +
        $"Free System Drive: {UiHelpers.FormatBytes(Snapshot.SystemDriveFreeBytes)}  •  " +
        $"Processes: {Snapshot.RunningProcessCount}";
    public string SecondarySummary =>
        $"Power Plan: {Snapshot.ActivePowerPlanName}  •  " +
        $"Boot Time: {(Snapshot.LastBootDurationSeconds is not null ? $"{Snapshot.LastBootDurationSeconds:F1} s" : "Not logged")}  •  " +
        $"Applied Journal Entries: {Snapshot.AppliedTransactionIds.Count}";

    public SavedSnapshotDisplayItem(SystemSnapshot snapshot)
    {
        Snapshot = snapshot;
    }
}

public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _journalSummary = string.Empty;
    [ObservableProperty] private string _journalPath = string.Empty;
    [ObservableProperty] private bool _hasReversibleEntries;

    public ObservableCollection<JournalEntryItemViewModel> Entries { get; } = [];
    public ObservableCollection<SavedSnapshotDisplayItem> SavedSnapshots { get; } = [];

    public Visibility JournalEmptyVisibility => Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SnapshotsEmptyVisibility => SavedSnapshots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public HistoryViewModel()
    {
        JournalPath = FormatDisplayPath(_state.JournalService.JournalFilePath);
        RefreshFromState();
    }

    private static string FormatDisplayPath(string fullPath)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData) &&
            fullPath.StartsWith(localAppData, StringComparison.OrdinalIgnoreCase))
        {
            return "%LocalAppData%" + fullPath[localAppData.Length..];
        }

        return fullPath;
    }

    public void RefreshFromState()
    {
        Entries.Clear();
        foreach (TransactionJournalEntry e in _state.JournalEntries)
        {
            bool valid = _state.JournalService.VerifyEntryIntegrity(e);
            Entries.Add(new JournalEntryItemViewModel(e, valid));
        }

        int activeReversible = Entries.Count(x => x.CanUndo);
        int rolledBack = Entries.Count(x => x.Entry.Status == TransactionStatus.RolledBack);
        HasReversibleEntries = activeReversible > 0;
        JournalSummary = $"{Entries.Count} total journal entry(ies)  •  {activeReversible} active reversible  •  {rolledBack} rolled back";

        SavedSnapshots.Clear();
        foreach (SystemSnapshot s in _state.SavedSnapshots)
        {
            SavedSnapshots.Add(new SavedSnapshotDisplayItem(s));
        }

        OnPropertyChanged(nameof(JournalEmptyVisibility));
        OnPropertyChanged(nameof(SnapshotsEmptyVisibility));
    }

    [RelayCommand]
    private async Task RefreshHistoryAsync()
    {
        IsBusy = true;
        try
        {
            await _state.RefreshJournalAndSnapshotsAsync();
            RefreshFromState();
            _state.AnnounceStatus("History refreshed", JournalSummary, InfoBarSeverity.Informational);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task UndoSingleEntryAsync(JournalEntryItemViewModel item)
    {
        if (!item.CanUndo)
        {
            return;
        }

        var preview = new ChangePreviewDialog(new ChangePreviewRequest(
            Title: $"Undo Change: {item.Title}",
            Summary: "Restores the exact pre-change Windows configuration captured in the integrity-verified transaction journal.",
            RiskKind: RiskBadgeKind.LowRisk,
            RequiresElevation: item.Entry.ElevationUsed,
            IsReversible: true,
            ReversalExplanation: "The original pre-change snapshot will be written back and this journal entry will be marked Rolled Back.",
            Changes:
            [
                new SettingChangePreview(
                    item.Entry.ActionType.ToString(),
                    item.Entry.OptimizationId,
                    item.Title,
                    "Applied state",
                    "Restore original pre-change snapshot",
                    IsReversible: true)
            ],
            AdditionalDisclosure: item.SnapshotDetailsText,
            ShowRestorePointOption: false,
            PrimaryButtonLabel: item.Entry.ElevationUsed && !_state.IsElevated ? "Requires Administrator" : "Approve & Undo",
            AllowApprove: !item.Entry.ElevationUsed || _state.IsElevated));

        if (await _state.ShowDialogAsync(preview) != ContentDialogResult.Primary)
        {
            return;
        }

        IsBusy = true;
        try
        {
            RollbackResult res = await _state.OptimizationEngine.RollbackTransactionAsync(item.TransactionId);
            await RefreshAllDependentStateAsync();

            if (res.Succeeded)
            {
                _state.AnnounceStatus("Change rolled back", res.Message, InfoBarSeverity.Success);
            }
            else if (res.RequiresElevation)
            {
                _state.AnnounceStatus("Administrator permission required", res.Message, InfoBarSeverity.Warning, showElevateAction: true);
            }
            else
            {
                _state.AnnounceStatus("Rollback could not complete", res.Message, InfoBarSeverity.Warning);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UndoAllReversibleAsync()
    {
        List<JournalEntryItemViewModel> reversible = Entries.Where(x => x.CanUndo).ToList();
        if (reversible.Count == 0)
        {
            return;
        }

        bool anyNeedsAdmin = reversible.Any(x => x.Entry.ElevationUsed);
        List<SettingChangePreview> previews = reversible.Select(x => new SettingChangePreview(
            x.Entry.ActionType.ToString(),
            x.TimestampDisplay,
            x.Title,
            "Applied",
            "Revert to exact original pre-change state",
            IsReversible: true)).ToList();

        var preview = new ChangePreviewDialog(new ChangePreviewRequest(
            Title: $"Undo All {reversible.Count} Reversible Changes",
            Summary: "Reverts all active reversible PC Steward changes in reverse chronological order using their SHA-256 verified journal snapshots.",
            RiskKind: RiskBadgeKind.LowRisk,
            RequiresElevation: anyNeedsAdmin,
            IsReversible: true,
            ReversalExplanation: "Each transaction is reverted individually; any transaction requiring Administrator permission in a Standard User session will be reported honestly.",
            Changes: previews,
            ShowRestorePointOption: false,
            PrimaryButtonLabel: $"Undo All ({reversible.Count})"));

        if (await _state.ShowDialogAsync(preview) != ContentDialogResult.Primary)
        {
            return;
        }

        IsBusy = true;
        try
        {
            IReadOnlyList<RollbackResult> results = await _state.OptimizationEngine
                .RollbackBatchAsync(reversible.Select(x => x.TransactionId));

            int succeeded = results.Count(r => r.Succeeded);
            int failed = results.Count(r => !r.Succeeded);
            bool needAdmin = results.Any(r => r.RequiresElevation);

            await RefreshAllDependentStateAsync();

            _state.AnnounceStatus(
                "Batch rollback complete",
                failed == 0
                    ? $"Successfully rolled back all {succeeded} reversible change(s)."
                    : $"Rolled back {succeeded} change(s); {failed} could not be reverted{(needAdmin ? " (Administrator permission required for machine-wide items)" : string.Empty)}.",
                failed == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                showElevateAction: needAdmin && !_state.IsElevated);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAllDependentStateAsync()
    {
        await _state.RefreshOptimizationsAsync();
        await _state.RefreshStartupAsync();
        await _state.RefreshPrivacyAsync();
        await _state.RefreshPowerBatteryAsync();
        await _state.RefreshJournalAndSnapshotsAsync();
        RefreshFromState();
    }

    [RelayCommand]
    private void OpenPerformanceMeasurement()
    {
        _state.RequestNavigation("performance");
    }
}
