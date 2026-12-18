using System.Diagnostics;

namespace RustTune.Core;

/// <param name="Name">Friendly name.</param>
/// <param name="ProcessNames">Process names (without .exe) belonging to the app.</param>
/// <param name="SuggestClose">Pre-ticked in the UI: usually a pure background hog. Everything else is opt-in.</param>
public sealed record KnownApp(string Name, string[] ProcessNames, bool SuggestClose);

public sealed record RunningApp(KnownApp App, int ProcessCount, long MemoryMb);

public enum BoostResult { NotRunning, Done, Denied }

/// <summary>
/// Closes only programs from a fixed, visible allow-list. Never touches Steam, Rust,
/// anti-cheat, drivers or anything that is not in this list.
/// </summary>
public static class BackgroundApps
{
    public static readonly IReadOnlyList<KnownApp> Known = new KnownApp[]
    {
        new("Medal (clip recorder)", new[] { "Medal", "MedalEncoder" }, true),
        new("Overwolf", new[] { "Overwolf", "OverwolfBrowser", "OverwolfHelper", "OverwolfHelper64" }, true),
        new("Ollama", new[] { "ollama", "ollama app", "ollama_llama_server" }, true),
        new("Wallpaper Engine", new[] { "wallpaper32", "wallpaper64", "wallpaperservice32", "wallpaperservice64" }, true),
        new("Torrent clients", new[] { "qbittorrent", "utorrent", "BitTorrent", "deluge" }, true),
        new("OneDrive sync", new[] { "OneDrive" }, true),
        new("Epic Games Launcher", new[] { "EpicGamesLauncher", "EpicWebHelper" }, true),
        new("Discord", new[] { "Discord", "DiscordSystemHelper" }, false),
        new("Telegram", new[] { "Telegram" }, false),
        new("Spotify", new[] { "Spotify" }, false),
        new("Browsers (Chrome / Edge / Firefox)", new[] { "chrome", "msedge", "firefox", "opera", "brave" }, false),
        new("OBS Studio", new[] { "obs64", "obs32" }, false),
        new("VPN clients", new[] { "SotaVPN", "VeePN", "Windscribe", "NordVPN", "ExpressVPN", "ProtonVPN" }, false),
        new("NVIDIA Broadcast", new[] { "NVIDIA Broadcast", "NVIDIA Broadcast UI" }, false),
    };

    public static List<RunningApp> FindRunning()
    {
        var result = new List<RunningApp>();
        foreach (var app in Known)
        {
            int count = 0; long bytes = 0;
            foreach (var pn in app.ProcessNames)
                foreach (var p in Process.GetProcessesByName(pn))
                {
                    using (p)
                    {
                        count++;
                        try { bytes += p.WorkingSet64; } catch { /* process just exited */ }
                    }
                }
            if (count > 0) result.Add(new RunningApp(app, count, bytes / 1024 / 1024));
        }
        return result.OrderByDescending(r => r.MemoryMb).ToList();
    }

    /// <summary>Asks the app to close politely. With <paramref name="force"/>, kills what is still alive after 5 s.</summary>
    public static async Task<int> CloseAsync(KnownApp app, bool force)
    {
        var procs = app.ProcessNames.SelectMany(Process.GetProcessesByName).ToList();
        foreach (var p in procs) { try { p.CloseMainWindow(); } catch { } }

        for (int i = 0; i < 10 && procs.Any(p => !p.HasExitedSafe()); i++)
            await Task.Delay(500);

        int left = 0;
        foreach (var p in procs)
        {
            if (p.HasExitedSafe()) { p.Dispose(); continue; }
            if (force) { try { p.Kill(entireProcessTree: true); } catch { left++; } }
            else left++;
            p.Dispose();
        }
        return left;
    }

    /// <summary>Raises the running Rust client to High priority (same as the -high launch option, but instant).</summary>
    public static BoostResult BoostRustPriority()
    {
        var procs = Process.GetProcessesByName("RustClient");
        if (procs.Length == 0) return BoostResult.NotRunning;
        var result = BoostResult.Denied;
        foreach (var p in procs)
        {
            using (p)
            {
                // Anti-cheat may refuse outside access to the game process; that is fine, -high still works.
                try { p.PriorityClass = ProcessPriorityClass.High; result = BoostResult.Done; } catch { }
            }
        }
        return result;
    }

    private static bool HasExitedSafe(this Process p)
    {
        try { return p.HasExited; } catch { return true; }
    }
}
