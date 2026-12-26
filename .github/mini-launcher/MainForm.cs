using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MiniGameLauncher;

internal sealed class MainForm : Form
{
    private readonly LauncherConfig config;
    private readonly TextBox txtGamePath;
    private readonly CheckBox chkUnlockFps;
    private readonly TrackBar trkTargetFps;
    private readonly NumericUpDown numTargetFps;
    private readonly CheckBox chkLimitBgFps;
    private readonly NumericUpDown numBgFps;
    private readonly CheckBox chkBorderless;
    private readonly Button btnLaunch;
    private readonly Button btnAttachStop;
    private readonly Label lblStatus;

    private CancellationTokenSource? unlockerCts;
    private bool isSyncingFps;
    private bool isUnlockerRunning;

    public MainForm()
    {
        config = LauncherConfig.Load();

        Text = "Mini Game Launcher 1.0.1";
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        ClientSize = new Size(440, 355);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = SystemColors.Window;

        try
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        }
        catch
        {
            // Keep default icon if extraction fails.
        }

        Panel noticeBanner = new()
        {
            Location = new Point(0, 0),
            Size = new Size(440, 30),
            BackColor = Color.FromArgb(242, 244, 247),
        };
        Label lblNotice = new()
        {
            Dock = DockStyle.Fill,
            Text = "For personal study and educational use only.",
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(75, 85, 99),
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point),
        };
        noticeBanner.Controls.Add(lblNotice);
        Controls.Add(noticeBanner);

        GroupBox grpGame = new()
        {
            Text = "Game Executable",
            Location = new Point(14, 42),
            Size = new Size(412, 64),
        };
        txtGamePath = new()
        {
            Location = new Point(12, 25),
            Size = new Size(242, 23),
            Text = config.GamePath,
        };
        Button btnBrowse = new()
        {
            Text = "Browse...",
            Location = new Point(260, 24),
            Size = new Size(72, 26),
        };
        btnBrowse.Click += OnBrowseClick;
        Button btnDetect = new()
        {
            Text = "Detect",
            Location = new Point(338, 24),
            Size = new Size(62, 26),
        };
        btnDetect.Click += OnDetectClick;
        grpGame.Controls.AddRange([txtGamePath, btnBrowse, btnDetect]);
        Controls.Add(grpGame);

        GroupBox grpFps = new()
        {
            Text = "FPS Unlocker (10–240 FPS · GFU v3.6.1 / MIT)",
            Location = new Point(14, 118),
            Size = new Size(412, 126),
        };
        chkUnlockFps = new()
        {
            Text = "Enable FPS Unlock",
            Location = new Point(12, 24),
            AutoSize = true,
            Checked = config.UnlockFps,
        };
        chkUnlockFps.CheckedChanged += (_, _) =>
        {
            UpdateFpsControlsEnabled();
            SaveCurrentConfig();
        };

        Label lblTarget = new()
        {
            Text = "Target FPS:",
            Location = new Point(12, 56),
            AutoSize = true,
        };
        trkTargetFps = new()
        {
            Minimum = GfuUnlockerEngine.MinFps,
            Maximum = GfuUnlockerEngine.MaxFps,
            Value = GfuUnlockerEngine.ClampFps(config.TargetFps),
            TickStyle = TickStyle.None,
            Location = new Point(84, 52),
            Size = new Size(248, 26),
        };
        numTargetFps = new()
        {
            Minimum = GfuUnlockerEngine.MinFps,
            Maximum = GfuUnlockerEngine.MaxFps,
            Value = GfuUnlockerEngine.ClampFps(config.TargetFps),
            Location = new Point(338, 53),
            Size = new Size(62, 23),
        };
        trkTargetFps.ValueChanged += (_, _) =>
        {
            if (isSyncingFps) return;
            isSyncingFps = true;
            numTargetFps.Value = trkTargetFps.Value;
            isSyncingFps = false;
            SaveCurrentConfig();
        };
        numTargetFps.ValueChanged += (_, _) =>
        {
            if (isSyncingFps) return;
            isSyncingFps = true;
            trkTargetFps.Value = (int)numTargetFps.Value;
            isSyncingFps = false;
            SaveCurrentConfig();
        };

        chkLimitBgFps = new()
        {
            Text = "Limit Background FPS:",
            Location = new Point(12, 90),
            AutoSize = true,
            Checked = config.LimitBackgroundFps,
        };
        numBgFps = new()
        {
            Minimum = GfuUnlockerEngine.MinFps,
            Maximum = GfuUnlockerEngine.MaxFps,
            Value = GfuUnlockerEngine.ClampFps(config.BackgroundFps),
            Location = new Point(168, 88),
            Size = new Size(62, 23),
        };
        chkLimitBgFps.CheckedChanged += (_, _) =>
        {
            UpdateFpsControlsEnabled();
            SaveCurrentConfig();
        };
        numBgFps.ValueChanged += (_, _) => SaveCurrentConfig();

        grpFps.Controls.AddRange([chkUnlockFps, lblTarget, trkTargetFps, numTargetFps, chkLimitBgFps, numBgFps]);
        Controls.Add(grpFps);

        chkBorderless = new()
        {
            Text = "Borderless (-popupwindow)",
            Location = new Point(16, 260),
            AutoSize = true,
            Checked = config.Borderless,
        };
        chkBorderless.CheckedChanged += (_, _) => SaveCurrentConfig();

        btnLaunch = new()
        {
            Text = "Launch Game",
            Location = new Point(214, 255),
            Size = new Size(106, 32),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point),
        };
        btnLaunch.Click += OnLaunchClick;

        btnAttachStop = new()
        {
            Text = "Attach",
            Location = new Point(328, 255),
            Size = new Size(98, 32),
        };
        btnAttachStop.Click += OnAttachStopClick;

        Controls.AddRange([chkBorderless, btnLaunch, btnAttachStop]);

        lblStatus = new()
        {
            Text = "Ready",
            Location = new Point(16, 298),
            Size = new Size(410, 20),
            ForeColor = Color.FromArgb(55, 65, 81),
            AutoEllipsis = true,
        };
        Controls.Add(lblStatus);

        Label separator = new()
        {
            BorderStyle = BorderStyle.Fixed3D,
            Location = new Point(14, 322),
            Size = new Size(412, 2),
        };
        Controls.Add(separator);

        Label lblFooter = new()
        {
            Text = "GFU v3.6.1 (MIT) · No Injection · Personal Study Only",
            Location = new Point(14, 330),
            Size = new Size(340, 18),
            ForeColor = SystemColors.GrayText,
            Font = new Font("Segoe UI", 8F, FontStyle.Regular, GraphicsUnit.Point),
        };
        Button btnLicense = new()
        {
            Text = "License",
            Location = new Point(360, 327),
            Size = new Size(66, 22),
            Font = new Font("Segoe UI", 8F, FontStyle.Regular, GraphicsUnit.Point),
        };
        btnLicense.Click += OnLicenseClick;
        Controls.AddRange([lblFooter, btnLicense]);

        UpdateFpsControlsEnabled();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        StopUnlocker();
        SaveCurrentConfig();
        base.OnFormClosing(e);
    }

    private void UpdateFpsControlsEnabled()
    {
        bool enabled = chkUnlockFps.Checked;
        trkTargetFps.Enabled = enabled;
        numTargetFps.Enabled = enabled;
        chkLimitBgFps.Enabled = enabled;
        numBgFps.Enabled = enabled && chkLimitBgFps.Checked;
    }

    private FpsConfig GetCurrentFpsConfig()
    {
        if (InvokeRequired)
        {
            return (FpsConfig)Invoke(GetCurrentFpsConfig);
        }

        return new FpsConfig(
            Enabled: chkUnlockFps.Checked,
            ForegroundFps: (int)numTargetFps.Value,
            LimitBackground: chkLimitBgFps.Checked,
            BackgroundFps: (int)numBgFps.Value);
    }

    private void SaveCurrentConfig()
    {
        config.GamePath = txtGamePath.Text.Trim();
        config.UnlockFps = chkUnlockFps.Checked;
        config.TargetFps = (int)numTargetFps.Value;
        config.LimitBackgroundFps = chkLimitBgFps.Checked;
        config.BackgroundFps = (int)numBgFps.Value;
        config.Borderless = chkBorderless.Checked;
        config.Save();
    }

    private void SetStatus(string text)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => SetStatus(text));
            return;
        }

        lblStatus.Text = text;
    }

    private void SetUnlockerRunning(bool running)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => SetUnlockerRunning(running));
            return;
        }

        isUnlockerRunning = running;
        btnAttachStop.Text = running ? "Stop" : "Attach";
    }

    private void OnBrowseClick(object? sender, EventArgs e)
    {
        using OpenFileDialog dialog = new()
        {
            Title = "Select Game Executable",
            Filter = "Game Executable (YuanShen.exe;GenshinImpact.exe)|YuanShen.exe;GenshinImpact.exe|Executable (*.exe)|*.exe",
            CheckFileExists = true,
        };

        if (File.Exists(txtGamePath.Text))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(txtGamePath.Text);
        }

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            txtGamePath.Text = dialog.FileName;
            SaveCurrentConfig();
            SetStatus("Game path updated.");
        }
    }

    private void OnDetectClick(object? sender, EventArgs e)
    {
        string? detected = LauncherConfig.AutoDetectGamePath();
        if (!string.IsNullOrEmpty(detected))
        {
            txtGamePath.Text = detected;
            SaveCurrentConfig();
            SetStatus("Game executable detected.");
        }
        else
        {
            SetStatus("Could not auto-detect game executable. Please browse manually.");
        }
    }

    private void OnLaunchClick(object? sender, EventArgs e)
    {
        string gamePath = txtGamePath.Text.Trim();
        if (string.IsNullOrWhiteSpace(gamePath) || !File.Exists(gamePath))
        {
            MessageBox.Show(
                this,
                "Please select a valid game executable (YuanShen.exe or GenshinImpact.exe).",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        SaveCurrentConfig();

        try
        {
            StopUnlocker();
            SetStatus("Launching game...");

            ProcessStartInfo startInfo = new()
            {
                FileName = gamePath,
                WorkingDirectory = Path.GetDirectoryName(gamePath)!,
                UseShellExecute = true,
                Arguments = chkBorderless.Checked ? "-popupwindow" : string.Empty,
            };

            using Process? started = Process.Start(startInfo);
            int? launchedPid = started?.Id;

            if (chkUnlockFps.Checked)
            {
                StartUnlocker(launchedPid);
            }
            else
            {
                SetStatus("Game launched (FPS unlock disabled).");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Launch failed: {ex.Message}");
            MessageBox.Show(
                this,
                $"Failed to launch game:\n{ex.Message}",
                Text,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnAttachStopClick(object? sender, EventArgs e)
    {
        if (isUnlockerRunning)
        {
            StopUnlocker();
            SetStatus("Stopped");
            return;
        }

        SaveCurrentConfig();
        StartUnlocker(launchedPid: null);
    }

    private void StartUnlocker(int? launchedPid)
    {
        StopUnlocker();
        CancellationTokenSource cts = new();
        unlockerCts = cts;
        SetUnlockerRunning(true);

        _ = GfuUnlockerEngine.RunAsync(launchedPid, GetCurrentFpsConfig, SetStatus, cts.Token)
            .ContinueWith(_ =>
            {
                if (ReferenceEquals(unlockerCts, cts))
                {
                    unlockerCts = null;
                    SetUnlockerRunning(false);
                }

                cts.Dispose();
            }, TaskScheduler.Default);
    }

    private void StopUnlocker()
    {
        CancellationTokenSource? cts = unlockerCts;
        unlockerCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by completion continuation.
            }
        }

        SetUnlockerRunning(false);
    }

    private void OnLicenseClick(object? sender, EventArgs e)
    {
        string licenseText;
        try
        {
            licenseText = GfuUnlockerEngine.ReadEmbeddedLicenseText();
        }
        catch (Exception ex)
        {
            licenseText = $"Unable to read embedded license: {ex.Message}";
        }

        using Form modal = new()
        {
            Text = "Notice & License",
            ClientSize = new Size(460, 320),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            Font = Font,
        };

        TextBox box = new()
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 8.5F, FontStyle.Regular, GraphicsUnit.Point),
            Text =
                "Mini Game Launcher 1.0.1\r\n" +
                "For personal study and educational use only.\r\n" +
                "Contains ONLY game launching and MIT-licensed 34736384/genshin-fps-unlock (v3.6.1).\r\n" +
                "No injection features are included.\r\n\r\n" +
                "------------------------------------------------------------\r\n" +
                "34736384/genshin-fps-unlock (v3.6.1) License:\r\n" +
                "------------------------------------------------------------\r\n\r\n" +
                licenseText.Replace("\r\n", "\n").Replace("\n", "\r\n"),
        };
        box.SelectionStart = 0;
        box.SelectionLength = 0;
        modal.Controls.Add(box);
        modal.ShowDialog(this);
    }
}
