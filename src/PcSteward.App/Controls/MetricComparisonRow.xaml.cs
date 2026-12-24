using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PcSteward.App.Controls;

public sealed partial class MetricComparisonRow : UserControl
{
    public static readonly DependencyProperty MetricNameProperty =
        DependencyProperty.Register(nameof(MetricName), typeof(string), typeof(MetricComparisonRow), new PropertyMetadata(string.Empty, OnDataChanged));

    public static readonly DependencyProperty BeforeValueProperty =
        DependencyProperty.Register(nameof(BeforeValue), typeof(string), typeof(MetricComparisonRow), new PropertyMetadata(string.Empty, OnDataChanged));

    public static readonly DependencyProperty AfterValueProperty =
        DependencyProperty.Register(nameof(AfterValue), typeof(string), typeof(MetricComparisonRow), new PropertyMetadata(string.Empty, OnDataChanged));

    public static readonly DependencyProperty DeltaValueProperty =
        DependencyProperty.Register(nameof(DeltaValue), typeof(string), typeof(MetricComparisonRow), new PropertyMetadata(string.Empty, OnDataChanged));

    public static readonly DependencyProperty InterpretationNoteProperty =
        DependencyProperty.Register(nameof(InterpretationNote), typeof(string), typeof(MetricComparisonRow), new PropertyMetadata(string.Empty, OnDataChanged));

    public static readonly DependencyProperty IsConfigurationFactOnlyProperty =
        DependencyProperty.Register(nameof(IsConfigurationFactOnly), typeof(bool), typeof(MetricComparisonRow), new PropertyMetadata(false, OnDataChanged));

    public static readonly DependencyProperty MetricKindLabelProperty =
        DependencyProperty.Register(nameof(MetricKindLabel), typeof(string), typeof(MetricComparisonRow), new PropertyMetadata("Measured Metric"));

    public static readonly DependencyProperty MetricKindVariantProperty =
        DependencyProperty.Register(nameof(MetricKindVariant), typeof(StatusBadgeVariant), typeof(MetricComparisonRow), new PropertyMetadata(StatusBadgeVariant.Verified));

    public static readonly DependencyProperty ComputedAccessibleNameProperty =
        DependencyProperty.Register(nameof(ComputedAccessibleName), typeof(string), typeof(MetricComparisonRow), new PropertyMetadata(string.Empty));

    public string MetricName { get => (string)GetValue(MetricNameProperty); set => SetValue(MetricNameProperty, value); }
    public string BeforeValue { get => (string)GetValue(BeforeValueProperty); set => SetValue(BeforeValueProperty, value); }
    public string AfterValue { get => (string)GetValue(AfterValueProperty); set => SetValue(AfterValueProperty, value); }
    public string DeltaValue { get => (string)GetValue(DeltaValueProperty); set => SetValue(DeltaValueProperty, value); }
    public string InterpretationNote { get => (string)GetValue(InterpretationNoteProperty); set => SetValue(InterpretationNoteProperty, value); }
    public bool IsConfigurationFactOnly { get => (bool)GetValue(IsConfigurationFactOnlyProperty); set => SetValue(IsConfigurationFactOnlyProperty, value); }

    public string MetricKindLabel { get => (string)GetValue(MetricKindLabelProperty); private set => SetValue(MetricKindLabelProperty, value); }
    public StatusBadgeVariant MetricKindVariant { get => (StatusBadgeVariant)GetValue(MetricKindVariantProperty); private set => SetValue(MetricKindVariantProperty, value); }
    public string ComputedAccessibleName { get => (string)GetValue(ComputedAccessibleNameProperty); private set => SetValue(ComputedAccessibleNameProperty, value); }

    public MetricComparisonRow()
    {
        InitializeComponent();
        UpdateComputed();
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MetricComparisonRow row)
        {
            row.UpdateComputed();
        }
    }

    private void UpdateComputed()
    {
        MetricKindLabel = IsConfigurationFactOnly ? "Configuration Fact" : "Measured Metric";
        MetricKindVariant = IsConfigurationFactOnly ? StatusBadgeVariant.Neutral : StatusBadgeVariant.Verified;
        ComputedAccessibleName = $"{MetricName} ({MetricKindLabel}). Before: {BeforeValue}. After: {AfterValue}. Delta: {DeltaValue}. {InterpretationNote}";
    }

    private void OnRowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 680)
        {
            Grid.SetColumn(ValuesGrid, 0);
            Grid.SetRow(ValuesGrid, 1);
            Grid.SetColumnSpan(ValuesGrid, 2);
        }
        else
        {
            Grid.SetColumn(ValuesGrid, 1);
            Grid.SetRow(ValuesGrid, 0);
            Grid.SetColumnSpan(ValuesGrid, 1);
        }
    }
}
