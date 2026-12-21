using Hadar.Core;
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
            try
            {
                Directory.CreateDirectory(FixEngine.DefaultDataDirectory);
                File.AppendAllText(Path.Combine(FixEngine.DefaultDataDirectory, "error.log"), $"{DateTime.Now:s} {args.Exception}\n");
            }
            catch { /* Do not mask the original unhandled exception. */ }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
