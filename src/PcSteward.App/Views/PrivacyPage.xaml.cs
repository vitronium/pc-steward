using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PcSteward.App.Services;
using PcSteward.App.ViewModels;

namespace PcSteward.App.Views;

public sealed partial class PrivacyPage : Page
{
    public PrivacyViewModel ViewModel { get; } = new();

    public PrivacyPage()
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

    private async void OnTogglePrivacyClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is PrivacyControlItemViewModel item)
        {
            await ViewModel.TogglePrivacyControlAsync(item);
        }
    }

    private void OnDocumentationClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string url)
        {
            ViewModel.OpenDocumentation(url);
        }
    }
}
