using System.ComponentModel;
using System.Diagnostics;
using Hadar.Core;

namespace Hadar.App;

/// <summary>A short second run of Hadar with administrator rights. It accepts only the id of a built-in fix, never a path.</summary>
internal static class Administrator
{
    public const string Command = "--shared-shortcuts";
    private const int CancelledByUser = 1223;

    /// <summary>True when done, false when it failed, null when the user refused.</summary>
    public static async Task<bool?> StartAsync(Fix fix, bool on)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        start.ArgumentList.Add(Command);
        start.ArgumentList.Add(on ? "on" : "off");
        start.ArgumentList.Add(fix.Id);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Win32Exception ex) { return ex.NativeErrorCode == CancelledByUser ? null : false; }
    }

    public static int Run(string[] args)
    {
        if (args.Length != 3 || args[1] is not ("on" or "off")) return 2;
        var fix = FixCatalog.LoadEmbedded().FirstOrDefault(f => f.Id == args[2]);
        if (fix is null) return 2;
        try
        {
            new FixEngine(FixEngine.DefaultDataDirectory).SetShortcuts(fix, args[1] == "on", sharedOnly: true);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NoShortcutException or InvalidDataException) { return 1; }
    }
}
