using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PcSteward.App.Services;

namespace PcSteward.App.Controls;

public sealed partial class PageHeader : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(
            nameof(Title),
            typeof(string),
            typeof(PageHeader),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(
            nameof(Subtitle),
            typeof(string),
            typeof(PageHeader),
            new PropertyMetadata(string.Empty, OnSubtitleChanged));

    public static readonly DependencyProperty ActionContentProperty =
        DependencyProperty.Register(
            nameof(ActionContent),
            typeof(object),
            typeof(PageHeader),
            new PropertyMetadata(null));

    public static readonly DependencyProperty ShowPrivilegeBadgeProperty =
        DependencyProperty.Register(
            nameof(ShowPrivilegeBadge),
            typeof(bool),
            typeof(PageHeader),
            new PropertyMetadata(true, OnShowPrivilegeChanged));

    public static readonly DependencyProperty SubtitleVisibilityProperty =
        DependencyProperty.Register(
            nameof(SubtitleVisibility),
            typeof(Visibility),
            typeof(PageHeader),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty PrivilegeBadgeVisibilityProperty =
        DependencyProperty.Register(
            nameof(PrivilegeBadgeVisibility),
            typeof(Visibility),
            typeof(PageHeader),
            new PropertyMetadata(Visibility.Visible));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public object? ActionContent
    {
        get => GetValue(ActionContentProperty);
        set => SetValue(ActionContentProperty, value);
    }

    public bool ShowPrivilegeBadge
    {
        get => (bool)GetValue(ShowPrivilegeBadgeProperty);
        set => SetValue(ShowPrivilegeBadgeProperty, value);
    }

    public Visibility SubtitleVisibility
    {
        get => (Visibility)GetValue(SubtitleVisibilityProperty);
        private set => SetValue(SubtitleVisibilityProperty, value);
    }

    public Visibility PrivilegeBadgeVisibility
    {
        get => (Visibility)GetValue(PrivilegeBadgeVisibilityProperty);
        private set => SetValue(PrivilegeBadgeVisibilityProperty, value);
    }

    public string PrivilegeText => AppStateService.Instance.IsElevated
        ? "Administrator Session"
        : "Standard User Session";

    public StatusBadgeVariant PrivilegeVariant => AppStateService.Instance.IsElevated
        ? StatusBadgeVariant.Caution
        : StatusBadgeVariant.Neutral;

    public string PrivilegeNote => AppStateService.Instance.IsElevated
        ? "Machine-wide actions enabled (every change still requires preview & approval)"
        : "Read-only inspection and user-level controls active; UAC only requested if needed";

    public PageHeader()
    {
        InitializeComponent();
    }

    private static void OnSubtitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageHeader header)
        {
            header.SubtitleVisibility = string.IsNullOrWhiteSpace(header.Subtitle)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }

    private static void OnShowPrivilegeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PageHeader header)
        {
            header.PrivilegeBadgeVisibility = header.ShowPrivilegeBadge
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void OnHeaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 760)
        {
            Grid.SetColumn(ActionHost, 0);
            Grid.SetRow(ActionHost, 1);
            ActionHost.HorizontalAlignment = HorizontalAlignment.Left;
            ActionHost.Margin = new Thickness(0, 12, 0, 0);
        }
        else
        {
            Grid.SetColumn(ActionHost, 1);
            Grid.SetRow(ActionHost, 0);
            ActionHost.HorizontalAlignment = HorizontalAlignment.Right;
            ActionHost.Margin = new Thickness(0);
        }
    }
}
