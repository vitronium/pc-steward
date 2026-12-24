using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PcSteward.App.Services;
using PcSteward.App.ViewModels;

namespace PcSteward.App.Views;

public sealed partial class StartupPage : Page
{
    public StartupViewModel ViewModel { get; } = new();

    public StartupPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.RefreshFromState();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AppStateService.Instance.StateRefreshed += OnStateRefreshed;
        ViewModel.RefreshFromState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        AppStateService.Instance.StateRefreshed -= OnStateRefreshed;
    }

    private void OnStateRefreshed()
    {
        ViewModel.RefreshFromState();
    }

    private async void OnToggleStartupClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is StartupItemViewModel item)
        {
            await ViewModel.ToggleStartupItemAsync(item);
        }
    }

    public bool InvertBool(bool value) => !value;
}
