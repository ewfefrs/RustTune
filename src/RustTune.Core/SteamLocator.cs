using Microsoft.Win32;

namespace RustTune.Core;

public sealed record RustInstall(string GameDir, string ClientCfg);

public static class SteamLocator
{
    public const string RustAppId = "252490";
    private const long SteamId64Base = 76561197960265728;

    public static string? FindSteamDir()
    {
        foreach (var (hive, subKey, value) in new[]
        {
            (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
        })
        {
            try
            {
                using var k = hive.OpenSubKey(subKey);
                if (k?.GetValue(value) is string p && Directory.Exists(p))
                    return Canonical(p);
            }
            catch { /* registry hiccup: try the next source */ }
        }
        return null;
    }

    /// <summary>All Steam library folders (the main one plus any added on other drives).</summary>
    public static IReadOnlyList<string> FindLibraries(string steamDir)
    {
        var libs = new List<string> { steamDir };
        string vdf = Path.Combine(steamDir, "steamapps", "libraryfolders.vdf");
        try
        {
            if (File.Exists(vdf))
            {
                var root = Vdf.Parse(File.ReadAllText(vdf)).Block("libraryfolders");
                foreach (var c in root?.Children ?? new())
                {
                    // New format: "0" { "path" "D:\\SteamLibrary" ... }. Old format: "1" "D:\\SteamLibrary".
                    string? p = c.IsBlock ? c.Get("path") : (c.Name.All(char.IsDigit) ? c.Value : null);
                    if (p is not null && Directory.Exists(p) && !libs.Contains(p, StringComparer.OrdinalIgnoreCase))
                        libs.Add(p);
                }
            }
        }
        catch { /* unreadable library list: the main library still works */ }
        return libs;
    }

    /// <summary>The Rust game folder (has RustClient.exe), whether or not the game has created its settings yet.</summary>
    public static string? FindRustGameDir()
    {
        // Portable / testing override: point RustTune at any folder that looks like a Rust install.
        string? forced = Environment.GetEnvironmentVariable("RUSTTUNE_GAMEDIR");
        if (!string.IsNullOrWhiteSpace(forced))
            return File.Exists(Path.Combine(forced, "RustClient.exe")) ? Canonical(forced) : null;

        string? steam = FindSteamDir();
        if (steam is null) return null;
        foreach (var lib in FindLibraries(steam))
        {
            string dir = Path.Combine(lib, "steamapps", "common", "Rust");
            if (File.Exists(Path.Combine(dir, "RustClient.exe"))) return Canonical(dir);
        }
        return null;
    }

    public static RustInstall? FindRust() => FindRustGameDir() is { } dir ? FromGameDir(dir) : null;

    public static RustInstall? FromGameDir(string dir)
    {
        dir = Canonical(dir);
        string cfg = Path.Combine(dir, "cfg", "client.cfg");
        return File.Exists(cfg) && File.Exists(Path.Combine(dir, "RustClient.exe")) ? new RustInstall(dir, cfg) : null;
    }

    /// <summary>
    /// Returns the path with the casing the file system really uses (Steam's registry entry is
    /// all lower-case). Windows' graphics-preference list is keyed by path, so it should match.
    /// </summary>
    public static string Canonical(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full)!;
            string result = root.ToUpperInvariant();
            foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                string? real = Directory.EnumerateFileSystemEntries(result, part).FirstOrDefault();
                result = real ?? Path.Combine(result, part);
            }
            return result;
        }
        catch { return path; }
    }

    /// <summary>
    /// Every Steam account that has logged in on this PC has its own localconfig.vdf.
    /// The account that logged in most recently comes first.
    /// </summary>
    public static IReadOnlyList<string> FindLocalConfigs(string steamDir)
    {
        string ud = Path.Combine(steamDir, "userdata");
        if (!Directory.Exists(ud)) return Array.Empty<string>();
        string? recent = MostRecentAccountId(steamDir);
        return Directory.EnumerateDirectories(ud)
            .Select(d => (Id: Path.GetFileName(d), File: Path.Combine(d, "config", "localconfig.vdf")))
            .Where(x => File.Exists(x.File))
            .OrderByDescending(x => x.Id == recent)
            .ThenByDescending(x => File.GetLastWriteTimeUtc(x.File))
            .Select(x => x.File)
            .ToList();
    }

    /// <summary>Account id (the userdata folder name) of the last Steam login, from config\loginusers.vdf.</summary>
    public static string? MostRecentAccountId(string steamDir)
    {
        try
        {
            string f = Path.Combine(steamDir, "config", "loginusers.vdf");
            if (!File.Exists(f)) return null;
            return MostRecentAccountIdFromText(File.ReadAllText(f));
        }
        catch { return null; }
    }

    public static string? MostRecentAccountIdFromText(string loginUsersVdf)
    {
        var users = Vdf.Parse(loginUsersVdf).Block("users");
        if (users is null) return null;
        var best = users.Children.Where(c => c.IsBlock && long.TryParse(c.Name, out _))
            .OrderByDescending(c => c.Get("MostRecent") == "1")
            .ThenByDescending(c => long.TryParse(c.Get("Timestamp"), out var ts) ? ts : 0)
            .FirstOrDefault();
        return best is null ? null : (long.Parse(best.Name) - SteamId64Base).ToString();
    }
}
