using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Serilog;

namespace HyperTool.Services;

/// <summary>Handles session messages on the thread that owns the WinUI window, including in the tray.</summary>
public static class WindowsSessionEnd
{
    private const uint QueryEndSession = 0x0011, EndSession = 0x0016, NcDestroy = 0x0082;
    private const nuint SubclassId = 0x485453;
    private static readonly SubclassProc Callback = WindowProc;
    private static readonly ConcurrentDictionary<nint, Registration> Windows = new();
    private static readonly CancellationTokenSource SessionLifetime = new();
    public static CancellationToken EndingToken => SessionLifetime.Token;
    private static int _ending;

    // Also called from SystemEvents.SessionEnded if the window hook could not be installed.
    public static void ConfirmEnd()
    {
        if (Interlocked.Exchange(ref _ending, 1) == 0) _ = SessionLifetime.CancelAsync();
    }

    private static int _pending;

    public static bool IsEnding => Volatile.Read(ref _ending) != 0;
    private const int SmShuttingDown = 0x2000;
    public static bool IsPending => IsEnding || Volatile.Read(ref _pending) != 0
        || (OperatingSystem.IsWindows() && GetSystemMetrics(SmShuttingDown) != 0);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    public static void CheckCommandStart(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (IsPending || Environment.HasShutdownStarted)
            throw new OperationCanceledException("Windows beendet die Sitzung.", token);
    }

    public static bool Register(nint hwnd, string reason, Action onConfirmed)
    {
        if (hwnd == 0) return false;
        if (Windows.ContainsKey(hwnd)) return true;
        if (!SetWindowSubclass(hwnd, Callback, SubclassId, 0)) return false;
        Windows[hwnd] = new Registration(reason, onConfirmed);
        // Run before ordinary desktop clients and helpers (default priority 0x280).
        if (!SetProcessShutdownParameters(0x380, 0))
            Log.Debug("Could not request early shutdown notification: {Code}", Marshal.GetLastWin32Error());
        return true;
    }

    private sealed record Registration(string Reason, Action OnConfirmed)
    {
        public bool BlockReasonCreated { get; set; }
        public bool Pending { get; set; }
    }

    private static nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        try
        {
            if ((message is QueryEndSession or EndSession or NcDestroy) && Windows.TryGetValue(hwnd, out var registration))
            {
                if (message == QueryEndSession)
                {
                    if (!registration.Pending)
                    {
                        registration.Pending = true;
                        Interlocked.Increment(ref _pending);
                        registration.BlockReasonCreated = ShutdownBlockReasonCreate(hwnd, registration.Reason);
                    }
                    // Do not veto Windows or detach anything while another program can still cancel.
                    return 1;
                }

                try
                {
                    if (message == EndSession && wParam != 0 && !IsEnding)
                    {
                        ConfirmEnd();
                        registration.OnConfirmed();
                    }
                }
                finally
                {
                    if (registration.Pending)
                    {
                        registration.Pending = false;
                        Interlocked.Decrement(ref _pending);
                        if (registration.BlockReasonCreated) ShutdownBlockReasonDestroy(hwnd);
                    }
                    if (message == NcDestroy)
                    {
                        Windows.TryRemove(hwnd, out _);
                        RemoveWindowSubclass(hwnd, Callback, id);
                    }
                }
            }
        }
        catch (Exception ex) { Log.Warning(ex, "Windows session cleanup failed."); }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessShutdownParameters(uint level, uint flags);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool ShutdownBlockReasonCreate(nint hwnd, string reason);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ShutdownBlockReasonDestroy(nint hwnd);
}
