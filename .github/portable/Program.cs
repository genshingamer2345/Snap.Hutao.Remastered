using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class Program
{
    private const string DialogTitle = "Snap Hutao Remastered Portable (1.0.0.261226) - Personal Study Only";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(nint window, string text, string caption, uint type);

    private static int Main(string[] args)
    {
        try
        {
            string folder = Path.GetDirectoryName(Environment.ProcessPath!)!;
            string app = Path.Combine(folder, "App");
            string executable = Path.Combine(app, "Snap.Hutao.Remastered.exe");
            string profile = Path.Combine(folder, "Snap.Hutao.Data");
            if (!File.Exists(executable) || !File.Exists(Path.Combine(app, "resources.pri")))
            {
                throw new FileNotFoundException(
                    "Application files or resources under the App folder were not found. Please extract the full archive before running.\n\nFor personal study and educational use only.",
                    executable);
            }

            List<string> forwardArgs = [];
            foreach (string arg in args)
            {
                if (!string.Equals(arg, "--skip-update-check", StringComparison.OrdinalIgnoreCase))
                {
                    forwardArgs.Add(arg);
                }
            }

            Directory.CreateDirectory(profile);
            ProcessStartInfo start = new(executable)
            {
                WorkingDirectory = app,
                UseShellExecute = false,
            };
            start.Environment["SNAP_HUTAO_PROFILE_ROOT"] = profile;
            foreach (string arg in forwardArgs)
            {
                start.ArgumentList.Add(arg);
            }

            using Process? child = Process.Start(start);
            if (child is null)
            {
                throw new InvalidOperationException("Failed to start Snap Hutao Remastered.");
            }

            return 0;
        }
        catch (Exception ex)
        {
            if (OperatingSystem.IsWindows())
            {
                MessageBoxW(0, ex.Message, DialogTitle, 0x10);
            }
            else
            {
                Console.Error.WriteLine(ex);
            }

            return 1;
        }
    }
}
