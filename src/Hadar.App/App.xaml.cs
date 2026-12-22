using Microsoft.UI.Xaml;

namespace Hadar.App;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) =>
        {
            // Write never throws, so the original exception is not masked.
            MainWindow.Log.Write("תקלה לא צפויה", args.Exception);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
