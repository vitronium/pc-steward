using Microsoft.UI.Xaml;
using PcSteward.App.Services;

namespace PcSteward.App;

public sealed partial class App : Application
{
    public static List<string> CapturedUnhandledExceptions { get; } = [];

    private Window? _mainWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnAppUnhandledException;
    }

    private void OnAppUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        CapturedUnhandledExceptions.Add($"{e.Exception?.GetType().Name}: {e.Message}");
        // During automated verification mode, prevent silent crash so report records the exact failure
        if (!string.IsNullOrWhiteSpace(AppStateService.Instance.LaunchOptions.VerifyReportPath))
        {
            e.Handled = true;
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        string[] rawArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        CliLaunchOptions cli = UiHelpers.ParseCliArguments(rawArgs);
        AppStateService.Instance.LaunchOptions = cli;

        if (cli.ThemeOverride is not null)
        {
            AppStateService.Instance.ApplySessionThemeOverride(cli.ThemeOverride);
        }

        _mainWindow = new MainWindow();
        _mainWindow.Activate();
    }
}
