using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.ViewModels;

public sealed class StartupItemViewModel
{
    public StartupEntry Entry { get; }

    public string Name => Entry.Name;
    public string Command => Entry.Command;
    public string LocationLabel => Entry.LocationLabel;
    public string Scope => Entry.Scope;
    public string Publisher => Entry.Publisher;
    public string AssessmentNote => Entry.AssessmentNote;
    public bool RequiresAdmin => Entry.RequiresElevationToToggle;
    public bool IsEnabled => Entry.IsEnabled;

    public bool IsProtectedSecurity =>
        MatchesSecurityIdentifier(Entry.Name) ||
        MatchesSecurityIdentifier(Entry.ValueName) ||
        MatchesSecurityIdentifier(Entry.Command);

    private static bool MatchesSecurityIdentifier(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        (text.Contains("SecurityHealth", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("SecurityHealthSystray", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("WindowsDefender", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("MsMpEng", StringComparison.OrdinalIgnoreCase));

    public bool IsFolderShortcut => Entry.RegistryHive.Equals("Folder", StringComparison.OrdinalIgnoreCase);

    public bool CanToggle => !IsProtectedSecurity && !IsFolderShortcut;

    public string SummaryLine => $"{Publisher}  •  {LocationLabel}  •  {AssessmentNote}";

    public string StatusText => IsProtectedSecurity
        ? "Protected Security"
        : IsFolderShortcut
            ? "Startup Folder (Read-Only)"
            : IsEnabled
                ? "Enabled at Sign-In"
                : "Disabled";

    public StatusBadgeVariant StatusVariant => IsProtectedSecurity
        ? StatusBadgeVariant.Blocked
        : IsEnabled
            ? StatusBadgeVariant.Verified
            : StatusBadgeVariant.Neutral;

    public string ToggleButtonText => IsProtectedSecurity
        ? "Protected"
        : IsFolderShortcut
            ? "Read-Only"
            : IsEnabled
                ? "Disable..."
                : "Enable...";

    public string RegistryLocationDisplay => IsFolderShortcut
        ? Entry.ApprovedSubKeyPath
        : $@"{Entry.RegistryHive}\{Entry.ApprovedSubKeyPath}\{Entry.ValueName}";

    public StartupItemViewModel(StartupEntry entry)
    {
        Entry = entry;
    }
}

public sealed partial class StartupViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;
    private List<StartupItemViewModel> _allEntries = [];

    public IReadOnlyList<string> FilterOptions { get; } =
    [
        "All Entries",
        "Enabled",
        "Disabled",
        "Current User (HKCU)",
        "All Users (HKLM)",
        "Startup Folder"
    ];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _selectedFilter = "All Entries";
    [ObservableProperty] private string _summaryText = string.Empty;
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<StartupItemViewModel> FilteredEntries { get; } = [];
    public Visibility EmptyVisibility => FilteredEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public StartupViewModel()
    {
        RefreshFromState();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnSelectedFilterChanged(string value) => ApplyFilter();

    public void RefreshFromState()
    {
        _allEntries = _state.StartupEntries.Select(e => new StartupItemViewModel(e)).ToList();
        int enabledCount = _allEntries.Count(e => e.IsEnabled);
        int disabledCount = _allEntries.Count(e => !e.IsEnabled);
        SummaryText = $"{_allEntries.Count} startup entries found  •  {enabledCount} enabled  •  {disabledCount} disabled";
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string q = SearchText.Trim();
        IEnumerable<StartupItemViewModel> seq = _allEntries;

        seq = SelectedFilter switch
        {
            "Enabled" => seq.Where(x => x.IsEnabled),
            "Disabled" => seq.Where(x => !x.IsEnabled),
            "Current User (HKCU)" => seq.Where(x => x.Entry.RegistryHive.Equals("CurrentUser", StringComparison.OrdinalIgnoreCase)),
            "All Users (HKLM)" => seq.Where(x => x.Entry.RegistryHive.Equals("LocalMachine", StringComparison.OrdinalIgnoreCase)),
            "Startup Folder" => seq.Where(x => x.IsFolderShortcut),
            _ => seq
        };

        if (!string.IsNullOrWhiteSpace(q))
        {
            seq = seq.Where(x =>
                x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                x.Command.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        FilteredEntries.Clear();
        foreach (StartupItemViewModel item in seq)
        {
            FilteredEntries.Add(item);
        }

        OnPropertyChanged(nameof(EmptyVisibility));
    }

    [RelayCommand]
    private async Task RefreshStartupAsync()
    {
        IsBusy = true;
        try
        {
            await _state.RefreshStartupAsync();
            RefreshFromState();
            _state.AnnounceStatus("Startup list refreshed", SummaryText, InfoBarSeverity.Informational);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ToggleStartupItemAsync(StartupItemViewModel item)
    {
        if (!item.CanToggle)
        {
            return;
        }

        bool targetEnable = !item.IsEnabled;
        string actionVerb = targetEnable ? "Enable" : "Disable";

        var preview = new ChangePreviewDialog(new ChangePreviewRequest(
            Title: $"{actionVerb} Startup App: {item.Name}",
            Summary: $"Updates Windows Task Manager's StartupApproved flag for '{item.Name}' ({item.LocationLabel}). The original Run registry entry is preserved intact.",
            RiskKind: RiskBadgeKind.LowRisk,
            RequiresElevation: item.RequiresAdmin,
            IsReversible: true,
            ReversalExplanation: "Exact pre-change StartupApproved bytes are recorded in Optimization History so you can revert with one click.",
            Changes:
            [
                new SettingChangePreview(
                    "Task Manager StartupApproved",
                    $@"{item.Entry.RegistryHive}\{item.Entry.ApprovedSubKeyPath}",
                    item.Entry.ValueName,
                    item.IsEnabled ? "Enabled at sign-in" : "Disabled",
                    targetEnable ? "Enabled at sign-in (0x02)" : "Disabled (0x03)",
                    IsReversible: true)
            ],
            AdditionalDisclosure: $"Publisher: {item.Publisher}\nCommand: {item.Command}\nNote: {item.AssessmentNote}",
            ShowRestorePointOption: false,
            PrimaryButtonLabel: item.RequiresAdmin && !_state.IsElevated ? "Requires Administrator" : $"Approve & {actionVerb}",
            AllowApprove: !item.RequiresAdmin || _state.IsElevated));

        if (await _state.ShowDialogAsync(preview) != ContentDialogResult.Primary)
        {
            return;
        }

        IsBusy = true;
        try
        {
            OptimizationApplyResult res = await _state.StartupManager.SetStartupEntryEnabledAsync(
                item.Entry,
                targetEnable,
                userConfirmed: true);

            await _state.RefreshStartupAsync();
            RefreshFromState();

            if (res.Succeeded)
            {
                _state.AnnounceStatus($"Startup item {(targetEnable ? "enabled" : "disabled")}", res.Message, InfoBarSeverity.Success);
            }
            else if (res.RequiresElevation)
            {
                _state.AnnounceStatus("Administrator permission required", res.Message, InfoBarSeverity.Warning, showElevateAction: true);
            }
            else
            {
                _state.AnnounceStatus("Startup change blocked", res.Message, InfoBarSeverity.Warning);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
