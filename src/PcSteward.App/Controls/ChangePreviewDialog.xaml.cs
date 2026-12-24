using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Services;
using PcSteward.Core.Models;

namespace PcSteward.App.Controls;

public sealed record ChangePreviewRequest(
    string Title,
    string Summary,
    RiskBadgeKind RiskKind,
    bool RequiresElevation,
    bool IsReversible,
    string ReversalExplanation,
    IReadOnlyList<SettingChangePreview> Changes,
    string? AdditionalDisclosure = null,
    bool ShowRestorePointOption = false,
    bool CreateRestorePointDefault = true,
    string PrimaryButtonLabel = "Approve & Apply",
    bool AllowApprove = true);

public sealed partial class ChangePreviewDialog : ContentDialog
{
    public ChangePreviewRequest Request { get; }

    public bool? CreateRestorePointNullable { get; set; }
    public bool CreateRestorePointChecked => CreateRestorePointNullable == true;

    public Visibility ElevationBadgeVisibility =>
        Request.RequiresElevation ? Visibility.Visible : Visibility.Collapsed;

    public bool ShowElevationWarning =>
        Request.RequiresElevation && !AppStateService.Instance.IsElevated;

    public string ReversibilityBadgeText =>
        Request.IsReversible ? "Reversible via History" : "Non-Reversible Action";

    public StatusBadgeVariant ReversibilityBadgeVariant =>
        Request.IsReversible ? StatusBadgeVariant.Verified : StatusBadgeVariant.Caution;

    public InfoBarSeverity ReversibilitySeverity =>
        Request.IsReversible ? InfoBarSeverity.Informational : InfoBarSeverity.Warning;

    public string ReversibilityBannerTitle =>
        Request.IsReversible
            ? "Snapshot recorded before applying"
            : "Non-reversible action — review carefully";

    public Visibility AdditionalDisclosureVisibility =>
        string.IsNullOrWhiteSpace(Request.AdditionalDisclosure) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility HasChangesVisibility =>
        Request.Changes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility RestorePointOptionVisibility =>
        Request.ShowRestorePointOption ? Visibility.Visible : Visibility.Collapsed;

    public ChangePreviewDialog(ChangePreviewRequest request)
    {
        Request = request;
        CreateRestorePointNullable = request.CreateRestorePointDefault;

        InitializeComponent();

        Title = request.Title;
        if (request.AllowApprove)
        {
            PrimaryButtonText = request.PrimaryButtonLabel;
            IsPrimaryButtonEnabled = true;
        }
        else
        {
            PrimaryButtonText = string.Empty;
            IsPrimaryButtonEnabled = false;
        }
    }
}
