using System.Text.Json;

namespace RustTune.Core;

/// <summary>The few Windows and Steam settings RustTune can change. Behind an interface so tests never touch the real ones.</summary>
public interface IOutsideSettings
{
    /// <summary>Rust's launch options, "" when none are set, null when Steam's file was not found.</summary>
    string? LaunchOptions { get; }
    string? PowerPlan { get; }
    /// <summary>Windows' per-app graphics choice for Rust, "" when none is set.</summary>
    string GpuPreference { get; }
    bool CanWriteLaunchOptions { get; }
    void SetLaunchOptions(string value);
    void SetPowerPlan(string guid);
    void SetGpuPreference(string value);
}

public enum OriginalKind { Graphics, Binds, Favorites, OtherFile, LaunchOptions, PowerPlan, Gpu }

/// <param name="Name">File name for files, otherwise empty.</param>
/// <param name="Saved">Local date the kept value is from.</param>
/// <param name="Differences">"what: now → original", empty when nothing has changed since.</param>
public sealed record OriginalPart(OriginalKind Kind, string Name, DateTime Saved, IReadOnlyList<string> Differences)
{
    public bool Changed => Differences.Count > 0;
}

/// <summary>
/// Everything RustTune is able to change, exactly as it was before RustTune. Taken once and never overwritten.
/// If RustTune was already used before this snapshot existed, the oldest known copy of a file is taken instead of today's.
/// </summary>
public sealed class Originals
{
    private sealed record Manifest(DateTime TakenUtc, string GameDir, Dictionary<string, DateTime> Files, string? LaunchOptions, string? PowerPlan, string? GpuPreference);

    /// <summary>Written by the script RustTune grew out of, so it is older than any RustTune backup.</summary>
    private const string ScriptBackup = ".before_optimize.bak";

    private readonly string _dir, _cfgDir;
    private readonly BackupService _backups;
    private readonly IOutsideSettings _outside;
    private Manifest _m;

    private Originals(string dir, string cfgDir, BackupService backups, IOutsideSettings outside, Manifest m) =>
        (_dir, _cfgDir, _backups, _outside, _m) = (dir, cfgDir, backups, outside, m);

    public string Folder => _dir;

    /// <summary>Loads the snapshot, taking it first if there is none for this copy of the game.</summary>
    public static Originals LoadOrTake(string gameDir, BackupService backups, IOutsideSettings outside, string? root = null)
    {
        string cfgDir = Path.Combine(gameDir, "cfg");
        string id = Path.GetFileNameWithoutExtension(ChangeJournal.FileFor(Path.Combine(cfgDir, "client.cfg"))).Replace("journal-", "");
        string dir = Path.Combine(root ?? Path.Combine(AppPaths.DataRoot, "original"), id), file = Path.Combine(dir, "original.json");
        if (File.Exists(file) && Read(file) is { } known) return new Originals(dir, cfgDir, backups, outside, known);

        Directory.CreateDirectory(dir);
        var files = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(cfgDir, "*.cfg"))
        {
            string name = Path.GetFileName(f), copy = Path.Combine(dir, name);
            if (name.Equals("keys_default.cfg", StringComparison.OrdinalIgnoreCase)) continue; // belongs to the game, not to the player
            string source = new[] { f + ScriptBackup, Path.Combine(backups.Root, "original_" + name), f }.First(File.Exists);
            if (!File.Exists(copy)) SafeFile.WriteAtomic(copy, SafeFile.ReadAllBytes(source)); // a copy without a manifest: an interrupted first run, keep the older one
            files[name] = File.GetLastWriteTimeUtc(source);
        }
        var m = new Manifest(DateTime.UtcNow, gameDir, files, FirstLaunchOptions(backups) ?? outside.LaunchOptions, outside.PowerPlan, outside.GpuPreference);
        SafeFile.WriteAtomic(file, JsonSerializer.SerializeToUtf8Bytes(m, new JsonSerializerOptions { WriteIndented = true })); // last: its presence means "complete"
        return new Originals(dir, cfgDir, backups, outside, m);
    }

    private static Manifest? Read(string file)
    {
        try { return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(file)) is { Files: not null } m ? m with { Files = new(m.Files, StringComparer.OrdinalIgnoreCase) } : null; }
        catch (JsonException) { return null; }
    }

    private static string? FirstLaunchOptions(BackupService backups)
    {
        string f = Path.Combine(backups.Root, "original_localconfig.vdf");
        try { return File.Exists(f) ? LaunchOptions.ReadFile(f) ?? "" : null; }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException) { return null; }
    }

    /// <summary>What is different now, part by part.</summary>
    public IReadOnlyList<OriginalPart> Compare()
    {
        var list = new List<OriginalPart>();
        var taken = _m.TakenUtc.ToLocalTime();
        foreach (var name in _m.Files.Keys.OrderBy(n => KindOf(n)).ThenBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            string was = Path.Combine(_dir, name), now = Path.Combine(_cfgDir, name);
            if (File.Exists(was)) list.Add(new(KindOf(name), name, _m.Files[name].ToLocalTime(), FileDifferences(KindOf(name), was, now)));
        }
        if (_m.LaunchOptions is { } lo && _outside.LaunchOptions is { } loNow) list.Add(new(OriginalKind.LaunchOptions, "", taken, One(loNow, lo)));
        if (_m.PowerPlan is { } pp && _outside.PowerPlan is { } ppNow) list.Add(new(OriginalKind.PowerPlan, "", taken, One(ppNow, pp)));
        if (_m.GpuPreference is { } gp) list.Add(new(OriginalKind.Gpu, "", taken, One(_outside.GpuPreference, gp)));
        return list;

        static string[] One(string now, string was) => string.Equals(now, was, StringComparison.OrdinalIgnoreCase) ? [] : [$"{Show(now)} → {Show(was)}"];
    }

    private static string Show(string? s) => string.IsNullOrEmpty(s) ? "—" : s;

    private static OriginalKind KindOf(string name) => name.ToLowerInvariant() switch
    {
        "client.cfg" => OriginalKind.Graphics, "keys.cfg" => OriginalKind.Binds, "favorites.cfg" => OriginalKind.Favorites, _ => OriginalKind.OtherFile,
    };

    private static List<string> FileDifferences(OriginalKind kind, string wasPath, string nowPath)
    {
        byte[] was = SafeFile.ReadAllBytes(wasPath), now = File.Exists(nowPath) ? SafeFile.ReadAllBytes(nowPath) : [];
        var diff = new List<string>();
        if (was.AsSpan().SequenceEqual(now)) return diff;
        try
        {
            // Settings a game update has added since are not a change of the player's, so they are not listed.
            if (kind == OriginalKind.Graphics) { var first = CfgFile.Parse(was); Pairs(CfgFile.Parse(now).All.Where(p => first.Contains(p.Key)), first.All); return diff; }
            if (kind == OriginalKind.Binds) { Pairs(BindsFile.Parse(now).All, BindsFile.Parse(was).All); return diff; }
        }
        catch (InvalidDataException) { diff.Clear(); /* unreadable: offered as a whole */ }
        diff.Add(Path.GetFileName(nowPath));
        return diff;

        void Pairs(IEnumerable<(string Key, string Value)> a, IEnumerable<(string Key, string Value)> b)
        {
            Dictionary<string, string> n = Map(a), w = Map(b);
            foreach (var key in w.Keys.Union(n.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                n.TryGetValue(key, out var x); w.TryGetValue(key, out var y);
                if (!Values.Same(x, y)) diff.Add($"{key}: {Show(x)} → {Show(y)}");
            }
        }
        static Dictionary<string, string> Map(IEnumerable<(string Key, string Value)> p)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in p) d[k] = v;
            return d;
        }
    }

    /// <summary>Puts one part back. Files come back byte for byte; today's file is saved to the backups first.</summary>
    public void Restore(OriginalPart part)
    {
        switch (part.Kind)
        {
            case OriginalKind.LaunchOptions: _outside.SetLaunchOptions(_m.LaunchOptions!); break;
            case OriginalKind.PowerPlan: _outside.SetPowerPlan(_m.PowerPlan!); break;
            case OriginalKind.Gpu: _outside.SetGpuPreference(_m.GpuPreference!); break;
            default:
                string target = Path.Combine(_cfgDir, part.Name);
                byte[] was = SafeFile.ReadAllBytes(Path.Combine(_dir, part.Name));
                if (File.Exists(target)) _backups.Create(target, "before-original");
                SafeFile.WriteAtomic(target, was);
                break;
        }
    }
}
