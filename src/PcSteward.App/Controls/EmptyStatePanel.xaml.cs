using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PcSteward.App.Controls;

public sealed partial class EmptyStatePanel : UserControl
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(EmptyStatePanel), new PropertyMetadata("\uE946"));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(EmptyStatePanel), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(EmptyStatePanel), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty IsLoadingProperty =
        DependencyProperty.Register(nameof(IsLoading), typeof(bool), typeof(EmptyStatePanel), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty ActionTextProperty =
        DependencyProperty.Register(nameof(ActionText), typeof(string), typeof(EmptyStatePanel), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty ShowActionProperty =
        DependencyProperty.Register(nameof(ShowAction), typeof(bool), typeof(EmptyStatePanel), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty LoadingVisibilityProperty =
        DependencyProperty.Register(nameof(LoadingVisibility), typeof(Visibility), typeof(EmptyStatePanel), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty IconVisibilityProperty =
        DependencyProperty.Register(nameof(IconVisibility), typeof(Visibility), typeof(EmptyStatePanel), new PropertyMetadata(Visibility.Visible));

    public static readonly DependencyProperty DescriptionVisibilityProperty =
        DependencyProperty.Register(nameof(DescriptionVisibility), typeof(Visibility), typeof(EmptyStatePanel), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty ActionVisibilityProperty =
        DependencyProperty.Register(nameof(ActionVisibility), typeof(Visibility), typeof(EmptyStatePanel), new PropertyMetadata(Visibility.Collapsed));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    public bool IsLoading { get => (bool)GetValue(IsLoadingProperty); set => SetValue(IsLoadingProperty, value); }
    public string ActionText { get => (string)GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }
    public bool ShowAction { get => (bool)GetValue(ShowActionProperty); set => SetValue(ShowActionProperty, value); }

    public Visibility LoadingVisibility { get => (Visibility)GetValue(LoadingVisibilityProperty); private set => SetValue(LoadingVisibilityProperty, value); }
    public Visibility IconVisibility { get => (Visibility)GetValue(IconVisibilityProperty); private set => SetValue(IconVisibilityProperty, value); }
    public Visibility DescriptionVisibility { get => (Visibility)GetValue(DescriptionVisibilityProperty); private set => SetValue(DescriptionVisibilityProperty, value); }
    public Visibility ActionVisibility { get => (Visibility)GetValue(ActionVisibilityProperty); private set => SetValue(ActionVisibilityProperty, value); }

    public event RoutedEventHandler? ActionClick;

    public EmptyStatePanel()
    {
        InitializeComponent();
        UpdateVisuals();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is EmptyStatePanel panel)
        {
            panel.UpdateVisuals();
        }
    }

    private void UpdateVisuals()
    {
        LoadingVisibility = IsLoading ? Visibility.Visible : Visibility.Collapsed;
        IconVisibility = IsLoading ? Visibility.Collapsed : Visibility.Visible;
        DescriptionVisibility = string.IsNullOrWhiteSpace(Description) ? Visibility.Collapsed : Visibility.Visible;
        ActionVisibility = !IsLoading && ShowAction && !string.IsNullOrWhiteSpace(ActionText) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnActionButtonClick(object sender, RoutedEventArgs e)
    {
        ActionClick?.Invoke(this, e);
    }
}
