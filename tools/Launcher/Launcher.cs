// The one file a user clicks. It only starts the program in App\.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("הדר")]
[assembly: AssemblyProduct("הדר")]
[assembly: AssemblyCompany("talmidhon")]
[assembly: AssemblyCopyright("talmidhon")]

static class Launcher
{
    [STAThread]
    static void Main()
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        var app = Path.Combine(folder, "App", "Hadar.exe");
        if (!File.Exists(app))
        {
            MessageBox.Show("חסרים קבצים. העתק את כל תיקיית Hadar.", "הדר", MessageBoxButtons.OK, MessageBoxIcon.Error,
                MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            return;
        }
        Process.Start(new ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = folder });
    }
}
