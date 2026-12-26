using System.Windows.Forms;

namespace MiniGameLauncher;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool smokeTest = false;
        foreach (string arg in args)
        {
            if (string.Equals(arg, "--smoke-test", StringComparison.OrdinalIgnoreCase))
            {
                smokeTest = true;
            }
        }

        ApplicationConfiguration.Initialize();

        if (smokeTest)
        {
            return RunSmokeTest();
        }

        Application.Run(new MainForm());
        return 0;
    }

    private static int RunSmokeTest()
    {
        try
        {
            string stubPath = GfuUnlockerEngine.ExtractAndVerifyStub();
            if (!File.Exists(stubPath) || !GfuUnlockerEngine.IsValidX64PeDll(File.ReadAllBytes(stubPath)))
            {
                Console.Error.WriteLine($"Smoke test failed: invalid stub at {stubPath}");
                return 2;
            }

            string license = GfuUnlockerEngine.ReadEmbeddedLicenseText();
            if (string.IsNullOrWhiteSpace(license))
            {
                Console.Error.WriteLine("Smoke test failed: embedded license text is empty.");
                return 3;
            }

            bool handleWasVisible = false;
            using MainForm form = new();
            using System.Windows.Forms.Timer timer = new() { Interval = 2000 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                handleWasVisible = form.IsHandleCreated && form.Visible;
                form.Close();
            };
            form.Shown += (_, _) => timer.Start();

            Application.Run(form);

            if (!handleWasVisible)
            {
                Console.Error.WriteLine("Smoke test failed: main form did not become visible.");
                return 4;
            }

            Console.WriteLine($"PASS: MiniGameLauncher smoke test OK (stub={stubPath})");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Smoke test exception: {ex}");
            return 1;
        }
    }
}
