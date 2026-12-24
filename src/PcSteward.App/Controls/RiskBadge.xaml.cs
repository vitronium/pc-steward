using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PcSteward.App.Controls;

public enum RiskBadgeKind
{
    LowRisk = 0,
    MediumRisk = 1,
    FirmwareExcluded = 2,
    AdminRequired = 3
}

public sealed partial class RiskBadge : UserControl
{
    public static readonly DependencyProperty KindProperty =
        DependencyProperty.Register(
            nameof(Kind),
            typeof(RiskBadgeKind),
            typeof(RiskBadge),
            new PropertyMetadata(RiskBadgeKind.LowRisk, OnPropertyChanged));

    public static readonly DependencyProperty CustomLabelProperty =
        DependencyProperty.Register(
            nameof(CustomLabel),
            typeof(string),
            typeof(RiskBadge),
            new PropertyMetadata(string.Empty, OnPropertyChanged));

    public static readonly DependencyProperty DisplayTextProperty =
        DependencyProperty.Register(
            nameof(DisplayText),
            typeof(string),
            typeof(RiskBadge),
            new PropertyMetadata("Low Risk"));

    public static readonly DependencyProperty ComputedAccessibleNameProperty =
        DependencyProperty.Register(
            nameof(ComputedAccessibleName),
            typeof(string),
            typeof(RiskBadge),
            new PropertyMetadata("Risk level: Low Risk"));

    public RiskBadgeKind Kind
    {
        get => (RiskBadgeKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string CustomLabel
    {
        get => (string)GetValue(CustomLabelProperty);
        set => SetValue(CustomLabelProperty, value);
    }

    public string DisplayText
    {
        get => (string)GetValue(DisplayTextProperty);
        private set => SetValue(DisplayTextProperty, value);
    }

    public string ComputedAccessibleName
    {
        get => (string)GetValue(ComputedAccessibleNameProperty);
        private set => SetValue(ComputedAccessibleNameProperty, value);
    }

    public RiskBadge()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateState();
    }

    private static void OnPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RiskBadge badge)
        {
            badge.UpdateState();
        }
    }

    private void UpdateState()
    {
        (string stateName, string defaultLabel, string a11yContext) = Kind switch
        {
            RiskBadgeKind.MediumRisk => ("MediumRisk", "Medium Risk", "Risk classification: Medium Risk"),
            RiskBadgeKind.FirmwareExcluded => ("FirmwareExcluded", "Firmware Excluded", "Safety policy: Firmware Excluded"),
            RiskBadgeKind.AdminRequired => ("AdminRequired", "Admin Required", "Permission required: Administrator"),
            _ => ("LowRisk", "Low Risk", "Risk classification: Low Risk")
        };

        VisualStateManager.GoToState(this, stateName, useTransitions: false);
        DisplayText = string.IsNullOrWhiteSpace(CustomLabel) ? defaultLabel : CustomLabel;
        ComputedAccessibleName = string.IsNullOrWhiteSpace(CustomLabel) ? a11yContext : $"{a11yContext} ({CustomLabel})";
    }
}
