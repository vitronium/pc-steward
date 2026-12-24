using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PcSteward.App.Services;
using PcSteward.App.ViewModels;

namespace PcSteward.App.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; } = new();

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.LoadFromState();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AppStateService.Instance.AppearanceChanged += OnAppearanceChanged;
        ViewModel.LoadFromState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        AppStateService.Instance.AppearanceChanged -= OnAppearanceChanged;
    }

    private void OnAppearanceChanged()
    {
        ViewModel.RefreshAccessibilityReadouts();
    }

    public bool InvertBool(bool value) => !value;
}
