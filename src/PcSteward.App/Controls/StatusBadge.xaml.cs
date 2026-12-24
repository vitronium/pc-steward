using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PcSteward.App.Controls;

public enum StatusBadgeVariant
{
    Neutral = 0,
    Verified = 1,
    Caution = 2,
    Attention = 3,
    Blocked = 4
}

public sealed partial class StatusBadge : UserControl
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(
            nameof(Text),
            typeof(string),
            typeof(StatusBadge),
            new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty VariantProperty =
        DependencyProperty.Register(
            nameof(Variant),
            typeof(StatusBadgeVariant),
            typeof(StatusBadge),
            new PropertyMetadata(StatusBadgeVariant.Neutral, OnVisualPropertyChanged));

    public static readonly DependencyProperty AccessiblePrefixProperty =
        DependencyProperty.Register(
            nameof(AccessiblePrefix),
            typeof(string),
            typeof(StatusBadge),
            new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty ComputedAccessibleNameProperty =
        DependencyProperty.Register(
            nameof(ComputedAccessibleName),
            typeof(string),
            typeof(StatusBadge),
            new PropertyMetadata(string.Empty));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public StatusBadgeVariant Variant
    {
        get => (StatusBadgeVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public string AccessiblePrefix
    {
        get => (string)GetValue(AccessiblePrefixProperty);
        set => SetValue(AccessiblePrefixProperty, value);
    }

    public string ComputedAccessibleName
    {
        get => (string)GetValue(ComputedAccessibleNameProperty);
        private set => SetValue(ComputedAccessibleNameProperty, value);
    }

    public StatusBadge()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateState();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusBadge badge)
        {
            badge.UpdateState();
        }
    }

    private void UpdateState()
    {
        string stateName = Variant switch
        {
            StatusBadgeVariant.Verified => "Verified",
            StatusBadgeVariant.Caution => "Caution",
            StatusBadgeVariant.Attention => "Attention",
            StatusBadgeVariant.Blocked => "Blocked",
            _ => "Neutral"
        };

        VisualStateManager.GoToState(this, stateName, useTransitions: false);

        string prefix = !string.IsNullOrWhiteSpace(AccessiblePrefix)
            ? AccessiblePrefix
            : Variant switch
            {
                StatusBadgeVariant.Verified => "Verified status",
                StatusBadgeVariant.Caution => "Caution status",
                StatusBadgeVariant.Attention => "Attention required",
                StatusBadgeVariant.Blocked => "Blocked by policy",
                _ => "Status"
            };

        ComputedAccessibleName = string.IsNullOrWhiteSpace(Text) ? prefix : $"{prefix}: {Text}";
    }
}
