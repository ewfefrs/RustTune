using System.Diagnostics;

namespace RustTune.Core;

public static class ProcessGuard
{
    public static bool IsRustRunning() => AnyRunning("RustClient");

    public static bool IsSteamRunning() => AnyRunning("steam") || AnyRunning("steamwebhelper");

    private static bool AnyRunning(string name)
    {
        try
        {
            var ps = Process.GetProcessesByName(name);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// Completes when the Rust client has exited and stayed closed for a few seconds (it rewrites
    /// client.cfg while shutting down). If the game is started again during that pause, keeps waiting.
    /// </summary>
    public static async Task WaitForRustExitAsync(CancellationToken ct, int settleMs = 8000, Func<bool>? isRunning = null, int pollMs = 1500)
    {
        isRunning ??= IsRustRunning;
        while (true)
        {
            while (isRunning()) await Task.Delay(pollMs, ct);
            await Task.Delay(settleMs, ct);
            if (!isRunning()) return;
        }
    }
}
