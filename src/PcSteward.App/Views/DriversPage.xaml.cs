using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PcSteward.App.Services;
using PcSteward.App.ViewModels;

namespace PcSteward.App.Views;

public sealed partial class DriversPage : Page
{
    public DriversViewModel ViewModel { get; } = new();

    public DriversPage()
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

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width < 940)
        {
            ListColumn.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(DetailCard, 0);
            Grid.SetRow(DetailCard, 1);
            Grid.SetColumnSpan(DetailCard, 2);
            Grid.SetColumnSpan(ListCard, 2);
        }
        else
        {
            ListColumn.Width = new GridLength(410, GridUnitType.Pixel);
            Grid.SetColumn(DetailCard, 1);
            Grid.SetRow(DetailCard, 0);
            Grid.SetColumnSpan(DetailCard, 1);
            Grid.SetColumnSpan(ListCard, 1);
        }
    }

    public bool InvertBool(bool value) => !value;
    public Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
