using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.ViewModels;

public sealed class PrivacyControlItemViewModel
{
    public PrivacySettingItem Item { get; }

    public string Id => Item.Id;
    public string Title => Item.Title;
    public string Category => Item.Category;
    public string Description => Item.Description;
    public string RegistryPreview => Item.RegistryPreview;
    public bool IsPrivacyEnabled => Item.IsPrivacyPreservingEnabled;
    public string CurrentValueDisplay => Item.CurrentValueDisplay;
    public string RecommendedValueDisplay => Item.RecommendedValueDisplay;
    public string RiskNote => Item.RiskNote;
    public string DocumentationUrl => Item.DocumentationUrl;
    public string SupportedWindowsVersions => Item.SupportedWindowsVersions;

    public string SummaryWithCategory => $"{Category}  •  {Description}";
    public string StatusText => IsPrivacyEnabled ? "Privacy-Preserving" : "Windows Default";
    public StatusBadgeVariant StatusVariant => IsPrivacyEnabled ? StatusBadgeVariant.Verified : StatusBadgeVariant.Neutral;
    public string ActionButtonLabel => IsPrivacyEnabled ? "Restore Default..." : "Apply Privacy Setting...";

    public PrivacyControlItemViewModel(PrivacySettingItem item)
    {
        Item = item;
    }
}

public sealed class NetworkAuditDisplayItem
{
    public NetworkAuditEntry Entry { get; }

    public string TimestampDisplay => UiHelpers.FormatTimestampLocal(Entry.TimestampUtc);
    public string DestinationHost => Entry.DestinationHost;
    public string Purpose => Entry.Purpose;
    public string Outcome => Entry.Outcome;
    public string InitiatorLabel => Entry.UserInitiated ? "User-Initiated" : "Automatic";
    public StatusBadgeVariant InitiatorVariant => Entry.UserInitiated ? StatusBadgeVariant.Verified : StatusBadgeVariant.Caution;

    public NetworkAuditDisplayItem(NetworkAuditEntry entry)
    {
        Entry = entry;
    }
}

public sealed partial class PrivacyViewModel : ObservableObject
{
    private readonly AppStateService _state = AppStateService.Instance;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _privacySummary = string.Empty;
    [ObservableProperty] private string _networkAuditBadgeText = "0 External Requests";
    [ObservableProperty] private StatusBadgeVariant _networkAuditBadgeVariant = StatusBadgeVariant.Verified;

    public ObservableCollection<PrivacyControlItemViewModel> PrivacyControls { get; } = [];
    public ObservableCollection<NetworkAuditDisplayItem> NetworkAuditEntries { get; } = [];

    public Visibility EmptyAuditVisibility => NetworkAuditEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasAuditEntriesVisibility => NetworkAuditEntries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public PrivacyViewModel()
    {
        RefreshFromState();
    }

    public void RefreshFromState()
    {
        PrivacyControls.Clear();
        foreach (PrivacySettingItem item in _state.PrivacySettings)
        {
            PrivacyControls.Add(new PrivacyControlItemViewModel(item));
        }

        int enabled = PrivacyControls.Count(c => c.IsPrivacyEnabled);
        PrivacySummary = $"{enabled} of {PrivacyControls.Count} user-level Windows privacy controls currently set to privacy-preserving values.";

        RefreshNetworkAuditLog();
    }

    [RelayCommand]
    public void RefreshNetworkAuditLog()
    {
        NetworkAuditEntries.Clear();
        IReadOnlyList<NetworkAuditEntry> entries = _state.NetworkAuditLog.GetEntries();
        foreach (NetworkAuditEntry entry in entries.OrderByDescending(e => e.TimestampUtc))
        {
            NetworkAuditEntries.Add(new NetworkAuditDisplayItem(entry));
        }

        if (NetworkAuditEntries.Count == 0)
        {
            NetworkAuditBadgeText = "0 Requests Recorded (Offline Local Mode)";
            NetworkAuditBadgeVariant = StatusBadgeVariant.Verified;
        }
        else
        {
            NetworkAuditBadgeText = $"{NetworkAuditEntries.Count} User-Initiated Request(s)";
            NetworkAuditBadgeVariant = StatusBadgeVariant.Neutral;
        }

        OnPropertyChanged(nameof(EmptyAuditVisibility));
        OnPropertyChanged(nameof(HasAuditEntriesVisibility));
    }

    [RelayCommand]
    private void ClearNetworkAuditLog()
    {
        _state.NetworkAuditLog.Clear();
        RefreshNetworkAuditLog();
        _state.AnnounceStatus("Network audit log cleared", "Session external request log reset to 0 entries.", InfoBarSeverity.Informational);
    }

    public async Task TogglePrivacyControlAsync(PrivacyControlItemViewModel control)
    {
        bool enablePrivacy = !control.IsPrivacyEnabled;
        string actionLabel = enablePrivacy ? "Apply Privacy Control" : "Restore Windows Default";

        var preview = new ChangePreviewDialog(new ChangePreviewRequest(
            Title: $"{actionLabel}: {control.Title}",
            Summary: $"{control.Description}\n\nImpact note: {control.RiskNote}",
            RiskKind: RiskBadgeKind.LowRisk,
            RequiresElevation: false,
            IsReversible: true,
            ReversalExplanation: "Exact pre-change HKCU registry state is saved in Optimization History before applying. Does not alter Windows Defender, SmartScreen, Firewall, or Windows Update.",
            Changes:
            [
                new SettingChangePreview(
                    "HKCU Registry (User-Level)",
                    control.RegistryPreview,
                    control.Title,
                    control.CurrentValueDisplay,
                    enablePrivacy ? control.RecommendedValueDisplay : "1 (Windows default)",
                    IsReversible: true)
            ],
            AdditionalDisclosure: $"Supported OS: {control.SupportedWindowsVersions}\nDocumentation: {control.DocumentationUrl}",
            ShowRestorePointOption: false,
            PrimaryButtonLabel: $"Approve & {actionLabel}"));

        if (await _state.ShowDialogAsync(preview) != ContentDialogResult.Primary)
        {
            return;
        }

        IsBusy = true;
        try
        {
            OptimizationApplyResult res = await _state.PrivacyService.SetPrivacyControlAsync(
                control.Id,
                enablePrivacy,
                userConfirmed: true);

            await _state.RefreshPrivacyAsync();
            RefreshFromState();

            _state.AnnounceStatus(
                res.Succeeded ? "Privacy setting updated" : "Privacy update blocked",
                res.Message,
                res.Succeeded ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void OpenDocumentation(string url)
    {
        if (!UiHelpers.TryOpenVerifiedOfficialUrl(url, out string err))
        {
            _state.AnnounceStatus("Link blocked", err, InfoBarSeverity.Warning);
        }
        else if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            _state.NetworkAuditLog.Record(
                uri.Host,
                "User opened official Microsoft privacy documentation link",
                userInitiated: true,
                outcome: "Opened in default browser");
        }
    }
}
