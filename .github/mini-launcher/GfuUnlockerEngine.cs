using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MiniGameLauncher;

internal readonly record struct FpsConfig(
    bool Enabled,
    int ForegroundFps,
    bool LimitBackground,
    int BackgroundFps);

/// <summary>
/// Standalone MIT-licensed 34736384/genshin-fps-unlock (v3.6.1) IPC and WH_GETMESSAGE attach engine.
/// Strictly FPS unlocking only (10-240 FPS); zero Snap.Hutao injection features.
/// </summary>
internal static class GfuUnlockerEngine
{
    public const int MinFps = 10;
    public const int MaxFps = 240;
    public const int DefaultForegroundFps = 120;
    public const int DefaultBackgroundFps = 10;

    private const string SharedMemoryName = @"Global\2DE95FDC-6AB7-4593-BFE6-760DD4AB422B";
    private const int SharedMemorySize = 4096;
    private const long StatusOffset = 0;      // byte (0=None, 1=Error, 2=Ready)
    private const long FramerateOffset = 4;   // int32
    private const long PowerSaveOffset = 8;   // bool
    private const long UseMobileUIOffset = 9; // bool

    private const byte IpcNone = 0;
    private const byte IpcError = 1;
    private const byte IpcReady = 2;

    private const int WH_GETMESSAGE = 3;
    private const uint WM_NULL = 0x0000;
    private const string UnityWindowClass = "UnityWndClass";
    private const string StubResourceName = "UnlockerStub.dll";
    private const string LicenseResourceName = "LICENSE-genshin-fps-unlock.txt";

    private static readonly string[] GameProcessNames = ["YuanShen", "GenshinImpact"];
    private static readonly TimeSpan AttachTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan StubTimeout = TimeSpan.FromSeconds(20);

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(nint hWnd, nint lprcUpdate, nint hrgnUpdate, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookExW(int idHook, nint lpfn, nint hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(nint hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessageW(uint idThread, uint msg, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryW(string lpFileName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(nint hModule);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern nint GetProcAddress(nint hModule, string procName);

    public static int ClampFps(int value) => Math.Clamp(value, MinFps, MaxFps);

    public static string ReadEmbeddedLicenseText()
    {
        Assembly asm = Assembly.GetExecutingAssembly();
        using Stream? stream = asm.GetManifestResourceStream(LicenseResourceName)
            ?? throw new FileNotFoundException($"Embedded resource '{LicenseResourceName}' is missing.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static string ExtractAndVerifyStub()
    {
        Assembly asm = Assembly.GetExecutingAssembly();
        byte[] embeddedBytes;
        using (Stream? stream = asm.GetManifestResourceStream(StubResourceName)
            ?? throw new FileNotFoundException($"Embedded resource '{StubResourceName}' is missing."))
        using (MemoryStream ms = new())
        {
            stream.CopyTo(ms);
            embeddedBytes = ms.ToArray();
        }

        if (!IsValidX64PeDll(embeddedBytes))
        {
            throw new InvalidDataException("Embedded UnlockerStub.dll failed x64 PE DLL verification.");
        }

        byte[] expectedHash = SHA256.HashData(embeddedBytes);

        string[] candidateDirs =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MiniGameLauncher", "gfu-3.6.1"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniGameLauncher", "gfu-3.6.1"),
        ];

        Exception? lastError = null;
        foreach (string dir in candidateDirs)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string stubPath = Path.Combine(dir, "UnlockerStub.dll");
                bool needsWrite = true;

                if (File.Exists(stubPath))
                {
                    byte[] existing = File.ReadAllBytes(stubPath);
                    if (existing.Length == embeddedBytes.Length &&
                        CryptographicOperations.FixedTimeEquals(SHA256.HashData(existing), expectedHash) &&
                        IsValidX64PeDll(existing))
                    {
                        needsWrite = false;
                    }
                }

                if (needsWrite)
                {
                    string tempPath = stubPath + ".tmp";
                    File.WriteAllBytes(tempPath, embeddedBytes);
                    File.Move(tempPath, stubPath, overwrite: true);
                }

                byte[] verified = File.ReadAllBytes(stubPath);
                if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(verified), expectedHash) ||
                    !IsValidX64PeDll(verified))
                {
                    throw new InvalidDataException($"Extracted UnlockerStub.dll failed verification at {stubPath}.");
                }

                return stubPath;
            }
            catch (UnauthorizedAccessException ex)
            {
                lastError = ex;
            }
            catch (IOException ex)
            {
                lastError = ex;
            }
        }

        throw new IOException("Unable to extract UnlockerStub.dll to ProgramData or LocalAppData.", lastError);
    }

    public static bool IsValidX64PeDll(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 512 || bytes[0] != 0x4D || bytes[1] != 0x5A)
        {
            return false;
        }

        int peOffset = BitConverter.ToInt32(bytes.Slice(0x3C, 4));
        if (peOffset < 0 || peOffset + 24 > bytes.Length)
        {
            return false;
        }

        uint signature = BitConverter.ToUInt32(bytes.Slice(peOffset, 4));
        ushort machine = BitConverter.ToUInt16(bytes.Slice(peOffset + 4, 2));
        ushort characteristics = BitConverter.ToUInt16(bytes.Slice(peOffset + 22, 2));
        return signature == 0x4550 && machine == 0x8664 && (characteristics & 0x2000) != 0;
    }

    public static Task RunAsync(
        int? launchedPid,
        Func<FpsConfig> configProvider,
        Action<string> onStatus,
        CancellationToken ct)
    {
        return Task.Run(() => RunCore(launchedPid, configProvider, onStatus, ct), ct);
    }

    private static void RunCore(
        int? launchedPid,
        Func<FpsConfig> configProvider,
        Action<string> onStatus,
        CancellationToken ct)
    {
        nint hStub = 0;
        MemoryMappedFile? mmf = null;
        MemoryMappedViewAccessor? accessor = null;

        try
        {
            string stubPath = ExtractAndVerifyStub();
            onStatus("Waiting for game process...");

            using Process? gameProcess = WaitForGameProcess(launchedPid, AttachTimeout, ct);
            if (ct.IsCancellationRequested)
            {
                onStatus("Stopped");
                return;
            }

            if (gameProcess is null)
            {
                onStatus("Error: Game process not found before timeout.");
                return;
            }

            onStatus($"Waiting for game window (PID {gameProcess.Id})...");
            nint gameWindow = WaitForDrawingUnityWindow(gameProcess, AttachTimeout, ct);
            if (ct.IsCancellationRequested)
            {
                onStatus("Stopped");
                return;
            }

            if (gameWindow == 0)
            {
                onStatus(gameProcess.HasExited ? "Game exited" : "Error: Game window not ready before timeout.");
                return;
            }

            mmf = MemoryMappedFile.CreateOrOpen(SharedMemoryName, SharedMemorySize, MemoryMappedFileAccess.ReadWrite);
            accessor = mmf.CreateViewAccessor();

            int initialFps = ComputeEffectiveFps(configProvider(), gameProcess.Id);
            accessor.Write(FramerateOffset, initialFps);
            accessor.Write(PowerSaveOffset, false);
            accessor.Write(UseMobileUIOffset, false);

            if (accessor.ReadByte(StatusOffset) != IpcReady)
            {
                onStatus("Attaching GFU v3.6.1...");
                accessor.Write(StatusOffset, IpcNone);

                hStub = LoadLibraryW(stubPath);
                if (hStub == 0)
                {
                    onStatus($"Error: LoadLibraryW failed ({Marshal.GetLastWin32Error()}).");
                    return;
                }

                nint wndProc = GetProcAddress(hStub, "WndProc");
                uint threadId = GetWindowThreadProcessId(gameWindow, out _);
                if (wndProc == 0 || threadId == 0)
                {
                    onStatus("Error: Failed to resolve WndProc or game thread.");
                    return;
                }

                nint hook = SetWindowsHookExW(WH_GETMESSAGE, wndProc, hStub, threadId);
                if (hook == 0)
                {
                    onStatus($"Error: SetWindowsHookExW failed ({Marshal.GetLastWin32Error()}).");
                    return;
                }

                try
                {
                    _ = PostThreadMessageW(threadId, WM_NULL, 0, 0);
                    Stopwatch sw = Stopwatch.StartNew();
                    while (!ct.IsCancellationRequested)
                    {
                        byte ipcStatus = accessor.ReadByte(StatusOffset);
                        if (ipcStatus == IpcReady)
                        {
                            break;
                        }

                        if (ipcStatus == IpcError)
                        {
                            onStatus("Error: UnlockerStub reported an error.");
                            return;
                        }

                        if (gameProcess.HasExited)
                        {
                            onStatus("Game exited");
                            return;
                        }

                        if (sw.Elapsed > StubTimeout)
                        {
                            onStatus("Error: Timed out waiting for UnlockerStub.");
                            return;
                        }

                        Thread.Sleep(250);
                    }
                }
                finally
                {
                    _ = UnhookWindowsHookEx(hook);
                }
            }

            if (ct.IsCancellationRequested)
            {
                onStatus("Stopped");
                return;
            }

            int lastReportedFps = -1;
            while (!gameProcess.HasExited && !ct.IsCancellationRequested)
            {
                int effectiveFps = ComputeEffectiveFps(configProvider(), gameProcess.Id);
                accessor.Write(FramerateOffset, effectiveFps);
                accessor.Write(PowerSaveOffset, false);
                accessor.Write(UseMobileUIOffset, false);

                if (effectiveFps != lastReportedFps)
                {
                    lastReportedFps = effectiveFps;
                    onStatus($"Active ({effectiveFps} FPS)");
                }

                Thread.Sleep(62);
            }

            accessor.Write(FramerateOffset, 60);
            accessor.Write(PowerSaveOffset, false);
            accessor.Write(UseMobileUIOffset, false);
            accessor.Write(StatusOffset, IpcNone);
            onStatus(gameProcess.HasExited ? "Game exited" : "Stopped");
        }
        catch (OperationCanceledException)
        {
            onStatus("Stopped");
        }
        catch (Exception ex)
        {
            onStatus($"Error: {ex.Message}");
        }
        finally
        {
            accessor?.Dispose();
            mmf?.Dispose();
            if (hStub != 0)
            {
                _ = FreeLibrary(hStub);
            }
        }
    }

    private static int ComputeEffectiveFps(FpsConfig config, int gamePid)
    {
        if (!config.Enabled)
        {
            return 60;
        }

        if (config.LimitBackground)
        {
            nint fg = GetForegroundWindow();
            if (fg != 0)
            {
                _ = GetWindowThreadProcessId(fg, out uint fgPid);
                if (fgPid != 0 && fgPid != (uint)gamePid)
                {
                    return ClampFps(config.BackgroundFps);
                }
            }
        }

        return ClampFps(config.ForegroundFps);
    }

    private static Process? WaitForGameProcess(int? targetPid, TimeSpan timeout, CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout && !ct.IsCancellationRequested)
        {
            if (targetPid is > 0)
            {
                try
                {
                    Process p = Process.GetProcessById(targetPid.Value);
                    if (!p.HasExited && IsGameProcessName(p.ProcessName))
                    {
                        return p;
                    }

                    p.Dispose();
                }
                catch (ArgumentException)
                {
                    // Process may have restarted under another PID.
                }
                catch (InvalidOperationException)
                {
                    // Process exited.
                }
            }

            foreach (string name in GameProcessNames)
            {
                Process[] matches = Process.GetProcessesByName(name);
                for (int i = 1; i < matches.Length; i++)
                {
                    matches[i].Dispose();
                }

                if (matches.Length > 0)
                {
                    return matches[0];
                }
            }

            Thread.Sleep(500);
        }

        return null;
    }

    private static bool IsGameProcessName(string name)
    {
        foreach (string candidate in GameProcessNames)
        {
            if (string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static nint WaitForDrawingUnityWindow(Process gameProcess, TimeSpan timeout, CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout && !ct.IsCancellationRequested)
        {
            if (gameProcess.HasExited)
            {
                return 0;
            }

            nint hwnd = FindUnityWindow(gameProcess.Id);
            if (IsWindowDrawing(hwnd))
            {
                return hwnd;
            }

            Thread.Sleep(1000);
        }

        return 0;
    }

    private static nint FindUnityWindow(int processId)
    {
        nint found = 0;
        StringBuilder className = new(256);
        _ = EnumWindows((hWnd, lParam) =>
        {
            _ = GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid != (uint)processId)
            {
                return true;
            }

            _ = className.Clear();
            _ = GetClassNameW(hWnd, className, className.Capacity);
            if (className.ToString() != UnityWindowClass)
            {
                return true;
            }

            found = hWnd;
            return false;
        }, 0);
        return found;
    }

    private static bool IsWindowDrawing(nint hWnd)
    {
        if (hWnd == 0 || !IsWindowVisible(hWnd))
        {
            return false;
        }

        _ = RedrawWindow(hWnd, 0, 0, 0x122);
        _ = UpdateWindow(hWnd);

        nint hdc = GetDC(hWnd);
        if (hdc == 0)
        {
            return false;
        }

        _ = ReleaseDC(hWnd, hdc);
        return true;
    }
}
