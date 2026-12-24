using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PcSteward.App.Controls;

public sealed partial class SettingActionRow : UserControl
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(SettingActionRow), new PropertyMetadata("\uE90F", OnVisualChanged));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingActionRow), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SummaryProperty =
        DependencyProperty.Register(nameof(Summary), typeof(string), typeof(SettingActionRow), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty StatusTextProperty =
        DependencyProperty.Register(nameof(StatusText), typeof(string), typeof(SettingActionRow), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty StatusVariantProperty =
        DependencyProperty.Register(nameof(StatusVariant), typeof(StatusBadgeVariant), typeof(SettingActionRow), new PropertyMetadata(StatusBadgeVariant.Neutral));

    public static readonly DependencyProperty ShowStatusBadgeProperty =
        DependencyProperty.Register(nameof(ShowStatusBadge), typeof(bool), typeof(SettingActionRow), new PropertyMetadata(true, OnVisualChanged));

    public static readonly DependencyProperty RiskKindProperty =
        DependencyProperty.Register(nameof(RiskKind), typeof(RiskBadgeKind), typeof(SettingActionRow), new PropertyMetadata(RiskBadgeKind.LowRisk));

    public static readonly DependencyProperty ShowRiskBadgeProperty =
        DependencyProperty.Register(nameof(ShowRiskBadge), typeof(bool), typeof(SettingActionRow), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty RequiresAdminProperty =
        DependencyProperty.Register(nameof(RequiresAdmin), typeof(bool), typeof(SettingActionRow), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty ActionContentProperty =
        DependencyProperty.Register(nameof(ActionContent), typeof(object), typeof(SettingActionRow), new PropertyMetadata(null));

    public static readonly DependencyProperty DetailsContentProperty =
        DependencyProperty.Register(nameof(DetailsContent), typeof(object), typeof(SettingActionRow), new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty DetailsHeaderProperty =
        DependencyProperty.Register(nameof(DetailsHeader), typeof(string), typeof(SettingActionRow), new PropertyMetadata("Inspect technical details, risks, and rollback policy"));

    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(SettingActionRow), new PropertyMetadata(false));

    public static readonly DependencyProperty IconVisibilityProperty =
        DependencyProperty.Register(nameof(IconVisibility), typeof(Visibility), typeof(SettingActionRow), new PropertyMetadata(Visibility.Visible));

    public static readonly DependencyProperty SummaryVisibilityProperty =
        DependencyProperty.Register(nameof(SummaryVisibility), typeof(Visibility), typeof(SettingActionRow), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty StatusBadgeVisibilityProperty =
        DependencyProperty.Register(nameof(StatusBadgeVisibility), typeof(Visibility), typeof(SettingActionRow), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty RiskBadgeVisibilityProperty =
        DependencyProperty.Register(nameof(RiskBadgeVisibility), typeof(Visibility), typeof(SettingActionRow), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty AdminBadgeVisibilityProperty =
        DependencyProperty.Register(nameof(AdminBadgeVisibility), typeof(Visibility), typeof(SettingActionRow), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty DetailsVisibilityProperty =
        DependencyProperty.Register(nameof(DetailsVisibility), typeof(Visibility), typeof(SettingActionRow), new PropertyMetadata(Visibility.Collapsed));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Summary { get => (string)GetValue(SummaryProperty); set => SetValue(SummaryProperty, value); }
    public string StatusText { get => (string)GetValue(StatusTextProperty); set => SetValue(StatusTextProperty, value); }
    public StatusBadgeVariant StatusVariant { get => (StatusBadgeVariant)GetValue(StatusVariantProperty); set => SetValue(StatusVariantProperty, value); }
    public bool ShowStatusBadge { get => (bool)GetValue(ShowStatusBadgeProperty); set => SetValue(ShowStatusBadgeProperty, value); }
    public RiskBadgeKind RiskKind { get => (RiskBadgeKind)GetValue(RiskKindProperty); set => SetValue(RiskKindProperty, value); }
    public bool ShowRiskBadge { get => (bool)GetValue(ShowRiskBadgeProperty); set => SetValue(ShowRiskBadgeProperty, value); }
    public bool RequiresAdmin { get => (bool)GetValue(RequiresAdminProperty); set => SetValue(RequiresAdminProperty, value); }
    public object? ActionContent { get => GetValue(ActionContentProperty); set => SetValue(ActionContentProperty, value); }
    public object? DetailsContent { get => GetValue(DetailsContentProperty); set => SetValue(DetailsContentProperty, value); }
    public string DetailsHeader { get => (string)GetValue(DetailsHeaderProperty); set => SetValue(DetailsHeaderProperty, value); }
    public bool IsExpanded { get => (bool)GetValue(IsExpandedProperty); set => SetValue(IsExpandedProperty, value); }

    public Visibility IconVisibility { get => (Visibility)GetValue(IconVisibilityProperty); private set => SetValue(IconVisibilityProperty, value); }
    public Visibility SummaryVisibility { get => (Visibility)GetValue(SummaryVisibilityProperty); private set => SetValue(SummaryVisibilityProperty, value); }
    public Visibility StatusBadgeVisibility { get => (Visibility)GetValue(StatusBadgeVisibilityProperty); private set => SetValue(StatusBadgeVisibilityProperty, value); }
    public Visibility RiskBadgeVisibility { get => (Visibility)GetValue(RiskBadgeVisibilityProperty); private set => SetValue(RiskBadgeVisibilityProperty, value); }
    public Visibility AdminBadgeVisibility { get => (Visibility)GetValue(AdminBadgeVisibilityProperty); private set => SetValue(AdminBadgeVisibilityProperty, value); }
    public Visibility DetailsVisibility { get => (Visibility)GetValue(DetailsVisibilityProperty); private set => SetValue(DetailsVisibilityProperty, value); }

    public SettingActionRow()
    {
        InitializeComponent();
        UpdateVisibilities();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SettingActionRow row)
        {
            row.UpdateVisibilities();
        }
    }

    private void UpdateVisibilities()
    {
        IconVisibility = string.IsNullOrWhiteSpace(Glyph) ? Visibility.Collapsed : Visibility.Visible;
        SummaryVisibility = string.IsNullOrWhiteSpace(Summary) ? Visibility.Collapsed : Visibility.Visible;
        StatusBadgeVisibility = ShowStatusBadge && !string.IsNullOrWhiteSpace(StatusText) ? Visibility.Visible : Visibility.Collapsed;
        RiskBadgeVisibility = ShowRiskBadge ? Visibility.Visible : Visibility.Collapsed;
        AdminBadgeVisibility = RequiresAdmin ? Visibility.Visible : Visibility.Collapsed;
        DetailsVisibility = DetailsContent is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 640)
        {
            Grid.SetColumn(ActionHost, 1);
            Grid.SetRow(ActionHost, 1);
            Grid.SetColumnSpan(ActionHost, 2);
            ActionHost.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            Grid.SetColumn(ActionHost, 2);
            Grid.SetRow(ActionHost, 0);
            Grid.SetColumnSpan(ActionHost, 1);
            ActionHost.HorizontalAlignment = HorizontalAlignment.Right;
        }
    }
}
