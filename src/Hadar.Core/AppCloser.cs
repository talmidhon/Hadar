using System.Diagnostics;

namespace Hadar.Core;

/// <summary>Closes programs the polite way (as if the user pressed the window's close button).</summary>
public static class AppCloser
{
    /// <returns>True when none of the programs is running anymore.</returns>
    public static async Task<bool> CloseAsync(IEnumerable<string> names, TimeSpan timeout)
    {
        var processes = names.SelectMany(Process.GetProcessesByName).ToList();
        foreach (var process in processes)
        {
            try { process.CloseMainWindow(); }
            catch (InvalidOperationException) { /* Already gone. */ }
        }

        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            await Task.WhenAll(processes.Select(p => p.WaitForExitAsync(cancel.Token)));
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
        return true;
    }
}
