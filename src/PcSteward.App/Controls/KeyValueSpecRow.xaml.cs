using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PcSteward.App.Controls;

public sealed partial class KeyValueSpecRow : UserControl
{
    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(KeyValueSpecRow), new PropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(string), typeof(KeyValueSpecRow), new PropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty SecondaryNoteProperty =
        DependencyProperty.Register(nameof(SecondaryNote), typeof(string), typeof(KeyValueSpecRow), new PropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty IsMonospaceProperty =
        DependencyProperty.Register(nameof(IsMonospace), typeof(bool), typeof(KeyValueSpecRow), new PropertyMetadata(false, OnMonospaceChanged));

    public static readonly DependencyProperty ShowDividerProperty =
        DependencyProperty.Register(nameof(ShowDivider), typeof(bool), typeof(KeyValueSpecRow), new PropertyMetadata(true, OnDividerChanged));

    public static readonly DependencyProperty BadgeTextProperty =
        DependencyProperty.Register(nameof(BadgeText), typeof(string), typeof(KeyValueSpecRow), new PropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty BadgeVariantProperty =
        DependencyProperty.Register(nameof(BadgeVariant), typeof(StatusBadgeVariant), typeof(KeyValueSpecRow), new PropertyMetadata(StatusBadgeVariant.Neutral));

    public static readonly DependencyProperty ShowBadgeProperty =
        DependencyProperty.Register(nameof(ShowBadge), typeof(bool), typeof(KeyValueSpecRow), new PropertyMetadata(false, OnContentChanged));

    public static readonly DependencyProperty SecondaryNoteVisibilityProperty =
        DependencyProperty.Register(nameof(SecondaryNoteVisibility), typeof(Visibility), typeof(KeyValueSpecRow), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty BadgeVisibilityProperty =
        DependencyProperty.Register(nameof(BadgeVisibility), typeof(Visibility), typeof(KeyValueSpecRow), new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty DividerThicknessProperty =
        DependencyProperty.Register(nameof(DividerThickness), typeof(Thickness), typeof(KeyValueSpecRow), new PropertyMetadata(new Thickness(0, 0, 0, 1)));

    public static readonly DependencyProperty ComputedAccessibleNameProperty =
        DependencyProperty.Register(nameof(ComputedAccessibleName), typeof(string), typeof(KeyValueSpecRow), new PropertyMetadata(string.Empty));

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Value
    {
        get => (string)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string SecondaryNote
    {
        get => (string)GetValue(SecondaryNoteProperty);
        set => SetValue(SecondaryNoteProperty, value);
    }

    public bool IsMonospace
    {
        get => (bool)GetValue(IsMonospaceProperty);
        set => SetValue(IsMonospaceProperty, value);
    }

    public bool ShowDivider
    {
        get => (bool)GetValue(ShowDividerProperty);
        set => SetValue(ShowDividerProperty, value);
    }

    public string BadgeText
    {
        get => (string)GetValue(BadgeTextProperty);
        set => SetValue(BadgeTextProperty, value);
    }

    public StatusBadgeVariant BadgeVariant
    {
        get => (StatusBadgeVariant)GetValue(BadgeVariantProperty);
        set => SetValue(BadgeVariantProperty, value);
    }

    public bool ShowBadge
    {
        get => (bool)GetValue(ShowBadgeProperty);
        set => SetValue(ShowBadgeProperty, value);
    }

    public Visibility SecondaryNoteVisibility
    {
        get => (Visibility)GetValue(SecondaryNoteVisibilityProperty);
        private set => SetValue(SecondaryNoteVisibilityProperty, value);
    }

    public Visibility BadgeVisibility
    {
        get => (Visibility)GetValue(BadgeVisibilityProperty);
        private set => SetValue(BadgeVisibilityProperty, value);
    }

    public Thickness DividerThickness
    {
        get => (Thickness)GetValue(DividerThicknessProperty);
        private set => SetValue(DividerThicknessProperty, value);
    }

    public string ComputedAccessibleName
    {
        get => (string)GetValue(ComputedAccessibleNameProperty);
        private set => SetValue(ComputedAccessibleNameProperty, value);
    }

    public KeyValueSpecRow()
    {
        InitializeComponent();
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is KeyValueSpecRow row)
        {
            row.SecondaryNoteVisibility = string.IsNullOrWhiteSpace(row.SecondaryNote)
                ? Visibility.Collapsed
                : Visibility.Visible;

            row.BadgeVisibility = row.ShowBadge && !string.IsNullOrWhiteSpace(row.BadgeText)
                ? Visibility.Visible
                : Visibility.Collapsed;

            string name = $"{row.Label}: {row.Value}";
            if (row.ShowBadge && !string.IsNullOrWhiteSpace(row.BadgeText))
            {
                name += $" ({row.BadgeText})";
            }
            if (!string.IsNullOrWhiteSpace(row.SecondaryNote))
            {
                name += $". {row.SecondaryNote}";
            }

            row.ComputedAccessibleName = name;
        }
    }

    private static void OnMonospaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is KeyValueSpecRow row)
        {
            if (row.IsMonospace)
            {
                row.ValueBlock.FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
                row.ValueBlock.FontSize = 12.5;
            }
            else
            {
                row.ValueBlock.ClearValue(TextBlock.FontFamilyProperty);
                row.ValueBlock.FontSize = 14;
            }
        }
    }

    private static void OnDividerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is KeyValueSpecRow row)
        {
            row.DividerThickness = row.ShowDivider ? new Thickness(0, 0, 0, 1) : new Thickness(0);
        }
    }

    private void OnRowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Reflow cleanly at narrow widths or 150%-225% display scaling
        if (e.NewSize.Width < 520)
        {
            LabelColumn.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(ValuePanel, 0);
            Grid.SetRow(ValuePanel, 1);
            Grid.SetColumnSpan(ValuePanel, 2);
        }
        else
        {
            LabelColumn.Width = new GridLength(230, GridUnitType.Pixel);
            Grid.SetColumn(ValuePanel, 1);
            Grid.SetRow(ValuePanel, 0);
            Grid.SetColumnSpan(ValuePanel, 1);
        }
    }
}
