namespace RustTune.Core;

public sealed record WrittenValue(string Key, string Before, string After);

public sealed record EditResult(int Changed, string? BackupPath, IReadOnlyList<string> Skipped, IReadOnlyList<WrittenValue> Written);

/// <summary>
/// The one place that writes client.cfg: re-reads the file from disk, backs it up,
/// changes the requested existing keys, saves atomically and reads the result back.
/// </summary>
public static class CfgEditor
{
    /// <param name="makeBackup">False only when a backup was taken a moment ago for the same burst of switches.</param>
    public static EditResult Apply(string cfgPath, IReadOnlyDictionary<string, string> changes,
                                   BackupService backups, string label, bool makeBackup = true) =>
        SafeFile.WithRetry(() => ApplyOnce(cfgPath, changes, backups, label, makeBackup));

    private static EditResult ApplyOnce(string cfgPath, IReadOnlyDictionary<string, string> changes,
                                        BackupService backups, string label, bool makeBackup)
    {
        var cfg = CfgFile.Load(cfgPath);      // fresh: the game may have rewritten it since we last looked
        var skipped = new List<string>();
        var written = new List<WrittenValue>();

        foreach (var (key, value) in changes)
        {
            if (!cfg.TryGet(key, out var current)) { skipped.Add(key); continue; }
            if (!Values.Same(current, value)) written.Add(new WrittenValue(key, current, value));
        }
        if (written.Count == 0) return new EditResult(0, null, skipped, written);

        string? backup = makeBackup ? backups.Create(cfgPath, label) : null;
        foreach (var w in written) cfg.Set(w.Key, w.After);
        cfg.Save();

        var check = CfgFile.Load(cfgPath);
        var bad = written.Where(w => !check.TryGet(w.Key, out var v) || v != w.After).Select(w => w.Key).ToList();
        if (bad.Count > 0) throw new IOException("Verification failed for: " + string.Join(", ", bad));
        return new EditResult(written.Count, backup, skipped, written);
    }
}

/// <summary>
/// Remembers what RustTune itself changed in one client.cfg (value before and after) plus the queue
/// of changes waiting for the game to close. Stored next to the backups, one small JSON per cfg.
/// "Ours" means: we wrote it and it still has the value we wrote. Anything the player changed
/// themselves is never treated as ours, so RustTune never reverts or overrides the player's choices.
/// </summary>
public sealed class ChangeJournal
{
    public sealed record Entry(string Before, string After);

    private sealed class Dto
    {
        public int Version { get; set; } = 1;
        public string CfgPath { get; set; } = "";
        public Dictionary<string, Entry>? Entries { get; set; }
        public Dictionary<string, string>? Pending { get; set; }
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public string CfgPath { get; }
    public string? FilePath { get; }
    public Dictionary<string, string> Pending { get; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, Entry> Entries => _entries;

    /// <summary>True when the journal file existed but could not be read (it was set aside as *.corrupt).</summary>
    public bool WasCorrupt { get; private set; }

    public ChangeJournal(string cfgPath, string? filePath)
    {
        CfgPath = cfgPath;
        FilePath = filePath;
    }

    public static string FileFor(string cfgPath)
    {
        byte[] h = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(cfgPath).ToLowerInvariant()));
        return Path.Combine(AppPaths.DataRoot, "journal-" + Convert.ToHexString(h, 0, 6).ToLowerInvariant() + ".json");
    }

    public static ChangeJournal Load(string cfgPath, string? filePath = null)
    {
        filePath ??= FileFor(cfgPath);
        var j = new ChangeJournal(cfgPath, filePath);
        if (!File.Exists(filePath)) return j;
        try
        {
            var dto = System.Text.Json.JsonSerializer.Deserialize<Dto>(File.ReadAllText(filePath))
                      ?? throw new InvalidDataException("empty");
            if (!string.Equals(Path.GetFullPath(dto.CfgPath), Path.GetFullPath(cfgPath), StringComparison.OrdinalIgnoreCase))
                return j;
            foreach (var (k, e) in dto.Entries ?? new())
                if (e?.Before is not null && e.After is not null) j._entries[k] = e;
            foreach (var (k, v) in dto.Pending ?? new())
                if (v is not null) j.Pending[k] = v;
        }
        catch
        {
            // A broken journal must never stop the app: set it aside and start clean.
            try { File.Copy(filePath, filePath + ".corrupt", overwrite: true); } catch { }
            j = new ChangeJournal(cfgPath, filePath) { WasCorrupt = true };
        }
        return j;
    }

    public void Save()
    {
        if (FilePath is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var dto = new Dto
        {
            CfgPath = Path.GetFullPath(CfgPath),
            Entries = new Dictionary<string, Entry>(_entries, StringComparer.OrdinalIgnoreCase),
            Pending = new Dictionary<string, string>(Pending, StringComparer.OrdinalIgnoreCase),
        };
        string json = System.Text.Json.JsonSerializer.Serialize(dto, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        SafeFile.WriteAtomic(FilePath, SafeFile.Encode(json, bom: false));
    }

    public bool IsOurs(string key, string? current) =>
        current is not null && _entries.TryGetValue(key, out var e) && Values.Same(e.After, current);

    public string? BeforeOf(string key) => _entries.TryGetValue(key, out var e) ? e.Before : null;

    /// <summary>
    /// Records a write. If we change our own earlier change again, the original "before" is kept,
    /// and writing the original value back removes the entry (nothing of ours is left there).
    /// </summary>
    public void Record(string key, string before, string after)
    {
        if (_entries.TryGetValue(key, out var e) && Values.Same(e.After, before)) before = e.Before;
        if (Values.Same(before, after)) _entries.Remove(key);
        else _entries[key] = new Entry(before, after);
    }
}

/// <summary>
/// Switch / preset / undo logic on top of <see cref="CfgEditor"/> and <see cref="ChangeJournal"/>.
/// Rules, in plain words:
///  1. A switch is "on" when every setting behind it is at least as fast as our value.
///  2. Presets only make things faster, or undo what RustTune itself did. They never touch a value the player set.
///  3. Switching off puts back the player's value from before RustTune, or the game's High value.
/// </summary>
public sealed class Tuner
{
    public string CfgPath { get; }
    public BackupService Backups { get; }
    public ChangeJournal Journal { get; }

    public Tuner(string cfgPath, BackupService backups, ChangeJournal journal)
    {
        CfgPath = cfgPath;
        Backups = backups;
        Journal = journal;
    }

    /// <summary>The tweak's settings that exist in this version of the game.</summary>
    public static List<Setting> Present(CfgFile cfg, Tweak t) => t.Settings.Where(s => cfg.Contains(s.Key)).ToList();

    /// <summary>The value the player will have: the queued one while the game runs, otherwise the one in the file.</summary>
    public string? Effective(CfgFile cfg, string key) =>
        Journal.Pending.TryGetValue(key, out var p) ? p : cfg.TryGet(key, out var v) ? v : null;

    public bool IsOn(CfgFile cfg, Tweak t)
    {
        var present = Present(cfg, t);
        return present.Count > 0 && present.All(s => s.IsOn(Effective(cfg, s.Key)!));
    }

    public bool IsPending(Tweak t) => t.Settings.Any(s => Journal.Pending.ContainsKey(s.Key));

    /// <summary>Changes needed to flip one switch.</summary>
    public Dictionary<string, string> SwitchChanges(CfgFile cfg, Tweak t, bool on)
    {
        var changes = NewChanges();
        foreach (var s in Present(cfg, t))
        {
            cfg.TryGet(s.Key, out var file);
            if (s.IsOn(Effective(cfg, s.Key)!) == on) continue;
            // If the file already has the wanted state, only the queue differs: asking for the file value cancels it.
            changes[s.Key] = s.IsOn(file) == on ? file : on ? OnValue(s, file) : OffValue(s, file);
        }
        return changes;
    }

    /// <summary>Changes needed for a preset. Computed from the file: a preset replaces whatever is queued.</summary>
    public Dictionary<string, string> PresetChanges(CfgFile cfg, Preset preset)
    {
        var changes = NewChanges();
        foreach (var t in TweakCatalog.All)
        {
            bool included = t.From <= preset;
            foreach (var s in Present(cfg, t))
            {
                cfg.TryGet(s.Key, out var cur);
                if (included && !s.IsOn(cur)) changes[s.Key] = OnValue(s, cur);
                else if (!included && s.IsOn(cur) && Journal.IsOurs(s.Key, cur)) changes[s.Key] = OffValue(s, cur);
            }
        }
        return changes;
    }

    private string OnValue(Setting s, string cur) =>
        // Back on after we switched it off: return to the player's own fast value, if they had one.
        Journal.IsOurs(s.Key, cur) && Journal.BeforeOf(s.Key) is { } b && s.IsOn(b) ? b : s.On;

    private string OffValue(Setting s, string cur) =>
        Journal.IsOurs(s.Key, cur) && Journal.BeforeOf(s.Key) is { } b && !s.IsOn(b) ? b : s.Stock;

    /// <summary>Puts back every value RustTune changed that the player has not changed since: graphics, or the comfort page.</summary>
    public Dictionary<string, string> UndoAllChanges(CfgFile cfg, bool comfort = false)
    {
        var changes = NewChanges();
        foreach (var (key, e) in Journal.Entries)
            if (ComfortCatalog.Owns(key) == comfort && cfg.TryGet(key, out var cur) && Journal.IsOurs(key, cur))
                changes[key] = e.Before;
        return changes;
    }

    public EditResult Apply(IReadOnlyDictionary<string, string> changes, string label, bool makeBackup)
    {
        var r = CfgEditor.Apply(CfgPath, changes, Backups, label, makeBackup);
        foreach (var w in r.Written) Journal.Record(w.Key, w.Before, w.After);
        Journal.Save();
        return r;
    }

    /// <summary>Queues changes while the game runs (persisted, so they survive a RustTune restart).</summary>
    /// <param name="replace">Forget what was queued before, but only for the same page (graphics or comfort).</param>
    public int Queue(CfgFile current, IReadOnlyDictionary<string, string> changes, bool replace = false, bool comfort = false)
    {
        if (replace)
            foreach (var k in Journal.Pending.Keys.Where(k => ComfortCatalog.Owns(k) == comfort).ToList()) Journal.Pending.Remove(k);
        foreach (var (k, v) in changes)
        {
            if (current.TryGet(k, out var cur) && Values.Same(cur, v)) Journal.Pending.Remove(k); // back to what the file has = cancel
            else Journal.Pending[k] = v;
        }
        Journal.Save();
        return Journal.Pending.Count;
    }

    public void ClearQueue()
    {
        Journal.Pending.Clear();
        Journal.Save();
    }

    public EditResult ApplyPending()
    {
        var batch = new Dictionary<string, string>(Journal.Pending, StringComparer.OrdinalIgnoreCase);
        Journal.Pending.Clear();
        try
        {
            return Apply(batch, "queued", makeBackup: true);
        }
        catch
        {
            foreach (var (k, v) in batch) Journal.Pending.TryAdd(k, v); // keep the queue if writing failed
            Journal.Save();
            throw;
        }
    }

    private static Dictionary<string, string> NewChanges() => new(StringComparer.OrdinalIgnoreCase);
}
