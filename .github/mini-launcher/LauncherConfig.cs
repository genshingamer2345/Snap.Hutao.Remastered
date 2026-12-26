using System.Text;
using Microsoft.Win32;

namespace MiniGameLauncher;

internal sealed class LauncherConfig
{
    public string GamePath { get; set; } = string.Empty;
    public bool UnlockFps { get; set; } = true;
    public int TargetFps { get; set; } = GfuUnlockerEngine.DefaultForegroundFps;
    public bool LimitBackgroundFps { get; set; }
    public int BackgroundFps { get; set; } = GfuUnlockerEngine.DefaultBackgroundFps;
    public bool Borderless { get; set; }

    public static string ConfigPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MiniGameLauncher",
        "settings.cfg");

    public static LauncherConfig Load()
    {
        LauncherConfig cfg = new();
        try
        {
            if (File.Exists(ConfigPath))
            {
                foreach (string line in File.ReadAllLines(ConfigPath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string key = line[..eq].Trim();
                    string value = line[(eq + 1)..].Trim();
                    switch (key)
                    {
                        case "gamePath":
                            cfg.GamePath = value;
                            break;
                        case "unlockFps":
                            if (bool.TryParse(value, out bool unlock)) cfg.UnlockFps = unlock;
                            break;
                        case "targetFps":
                            if (int.TryParse(value, out int target)) cfg.TargetFps = GfuUnlockerEngine.ClampFps(target);
                            break;
                        case "limitBackgroundFps":
                            if (bool.TryParse(value, out bool limitBg)) cfg.LimitBackgroundFps = limitBg;
                            break;
                        case "backgroundFps":
                            if (int.TryParse(value, out int bg)) cfg.BackgroundFps = GfuUnlockerEngine.ClampFps(bg);
                            break;
                        case "borderless":
                            if (bool.TryParse(value, out bool borderless)) cfg.Borderless = borderless;
                            break;
                    }
                }
            }
        }
        catch
        {
            // Keep defaults if config file cannot be read.
        }

        cfg.TargetFps = GfuUnlockerEngine.ClampFps(cfg.TargetFps);
        cfg.BackgroundFps = GfuUnlockerEngine.ClampFps(cfg.BackgroundFps);

        if (string.IsNullOrWhiteSpace(cfg.GamePath) || !File.Exists(cfg.GamePath))
        {
            string? detected = AutoDetectGamePath();
            if (!string.IsNullOrEmpty(detected))
            {
                cfg.GamePath = detected;
            }
        }

        return cfg;
    }

    public void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string content =
                $"gamePath={GamePath}{Environment.NewLine}" +
                $"unlockFps={UnlockFps}{Environment.NewLine}" +
                $"targetFps={GfuUnlockerEngine.ClampFps(TargetFps)}{Environment.NewLine}" +
                $"limitBackgroundFps={LimitBackgroundFps}{Environment.NewLine}" +
                $"backgroundFps={GfuUnlockerEngine.ClampFps(BackgroundFps)}{Environment.NewLine}" +
                $"borderless={Borderless}{Environment.NewLine}";

            File.WriteAllText(ConfigPath, content, new UTF8Encoding(false));
        }
        catch
        {
            // Non-fatal settings persistence error.
        }
    }

    public static string? AutoDetectGamePath()
    {
        string[] uninstallKeys =
        [
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\原神",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Genshin Impact",
        ];

        foreach (string subKey in uninstallKeys)
        {
            string? found = TryFindExeInRegistryKey(Registry.LocalMachine, subKey);
            if (found is not null)
            {
                return found;
            }
        }

        string[] hypKeys =
        [
            @"SOFTWARE\miHoYo\HYP",
            @"SOFTWARE\Cognosphere\HYP",
        ];

        foreach (string rootSubKey in hypKeys)
        {
            try
            {
                using RegistryKey? hypRoot = Registry.CurrentUser.OpenSubKey(rootSubKey);
                if (hypRoot is null)
                {
                    continue;
                }

                string? found = ScanHypRegistryTree(hypRoot, 0);
                if (found is not null)
                {
                    return found;
                }
            }
            catch
            {
                // Ignore inaccessible registry keys.
            }
        }

        string[] relativeCandidates =
        [
            @"Program Files\Genshin Impact\Genshin Impact game\GenshinImpact.exe",
            @"Program Files\Genshin Impact\Genshin Impact Game\GenshinImpact.exe",
            @"Program Files\HoYoPlay\games\Genshin Impact game\YuanShen.exe",
            @"Program Files\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
            @"Program Files\miHoYo Launcher\games\Genshin Impact Game\YuanShen.exe",
            @"Genshin Impact\Genshin Impact game\GenshinImpact.exe",
            @"Genshin Impact\Genshin Impact Game\YuanShen.exe",
            @"HoYoPlay\games\Genshin Impact game\YuanShen.exe",
            @"HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
        ];

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable))
            {
                continue;
            }

            foreach (string rel in relativeCandidates)
            {
                string candidate = Path.Combine(drive.RootDirectory.FullName, rel);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string? TryFindExeInRegistryKey(RegistryKey hive, string subKey)
    {
        try
        {
            using RegistryKey? key = hive.OpenSubKey(subKey);
            if (key is null)
            {
                return null;
            }

            string? installPath = key.GetValue("InstallPath") as string
                ?? key.GetValue("InstallLocation") as string;
            return TryResolveGameExeFromDirectory(installPath);
        }
        catch
        {
            return null;
        }
    }

    private static string? ScanHypRegistryTree(RegistryKey key, int depth)
    {
        if (depth > 4)
        {
            return null;
        }

        string? direct = TryResolveGameExeFromDirectory(key.GetValue("GameInstallPath") as string);
        if (direct is not null)
        {
            return direct;
        }

        foreach (string childName in key.GetSubKeyNames())
        {
            try
            {
                using RegistryKey? child = key.OpenSubKey(childName);
                if (child is not null)
                {
                    string? found = ScanHypRegistryTree(child, depth + 1);
                    if (found is not null)
                    {
                        return found;
                    }
                }
            }
            catch
            {
                // Ignore inaccessible subkey.
            }
        }

        return null;
    }

    private static string? TryResolveGameExeFromDirectory(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir))
        {
            return null;
        }

        string[] candidates =
        [
            Path.Combine(dir, "YuanShen.exe"),
            Path.Combine(dir, "GenshinImpact.exe"),
            Path.Combine(dir, "Genshin Impact game", "YuanShen.exe"),
            Path.Combine(dir, "Genshin Impact game", "GenshinImpact.exe"),
            Path.Combine(dir, "Genshin Impact Game", "YuanShen.exe"),
            Path.Combine(dir, "Genshin Impact Game", "GenshinImpact.exe"),
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
