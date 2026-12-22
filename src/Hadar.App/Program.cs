using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Hadar.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Use();
        // The helper copy of the program that swaps the program folder during an update.
        if (args.FirstOrDefault() == "--apply-update")
        {
            Environment.ExitCode = new PortableUpdate(global::Hadar.Core.AppIdentity.App).ApplyAsync(args).GetAwaiter().GetResult();
            return;
        }
        // The administrator copy that changes the shortcuts shared by all users, then ends.
        if (args.FirstOrDefault() == Administrator.Command)
        {
            Environment.ExitCode = Administrator.Run(args);
            return;
        }
        using var instance = new Mutex(true, "Local\\Hadar.App" + Environment.GetEnvironmentVariable("HADAR_INSTANCE"), out var ownsInstance);
        if (!ownsInstance) return;
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(parameters =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }
}
