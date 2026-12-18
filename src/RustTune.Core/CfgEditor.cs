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
            if (!Tweak.Same(current, value)) written.Add(new WrittenValue(key, current, value));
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
        public string Mode { get; set; } = nameof(Level.Balanced);
        public Dictionary<string, Entry>? Entries { get; set; }
        public Dictionary<string, string>? Pending { get; set; }
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public string CfgPath { get; }
    public string? FilePath { get; }
    public Dictionary<string, string> Pending { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Level Mode { get; set; } = Level.Balanced;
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
            if (Enum.TryParse<Level>(dto.Mode, out var mode) && Enum.IsDefined(mode)) j.Mode = mode;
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
            Mode = Mode.ToString(),
            Entries = new Dictionary<string, Entry>(_entries, StringComparer.OrdinalIgnoreCase),
            Pending = new Dictionary<string, string>(Pending, StringComparer.OrdinalIgnoreCase),
        };
        string json = System.Text.Json.JsonSerializer.Serialize(dto, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        SafeFile.WriteAtomic(FilePath, SafeFile.Encode(json, bom: false));
    }

    public bool IsOurs(string key, string? current) =>
        current is not null && _entries.TryGetValue(key, out var e) && Tweak.Same(e.After, current);

    public string? BeforeOf(string key) => _entries.TryGetValue(key, out var e) ? e.Before : null;

    /// <summary>
    /// Records a write. If we change our own earlier change again, the original "before" is kept,
    /// and writing the original value back removes the entry (nothing of ours is left there).
    /// </summary>
    public void Record(string key, string before, string after)
    {
        if (_entries.TryGetValue(key, out var e) && Tweak.Same(e.After, before)) before = e.Before;
        if (Tweak.Same(before, after)) _entries.Remove(key);
        else _entries[key] = new Entry(before, after);
    }
}

/// <summary>
/// Switch / preset / undo logic on top of <see cref="CfgEditor"/> and <see cref="ChangeJournal"/>.
/// Rules, in plain words:
///  1. A switch is "on" when the value is at least as fast as ours.
///  2. Presets only make things faster, or undo what RustTune itself did. They never touch a value the player set.
///  3. Turning a switch off puts back the player's value from before RustTune, or the stock value.
/// </summary>
public sealed class Tuner
{
    public string CfgPath { get; }
    public BackupService Backups { get; }
    public ChangeJournal Journal { get; }
    public int RamGb { get; }

    public Tuner(string cfgPath, BackupService backups, ChangeJournal journal, int ramGb)
    {
        CfgPath = cfgPath;
        Backups = backups;
        Journal = journal;
        RamGb = ramGb;
    }

    public string OnValueFor(Tweak t, string? current)
    {
        // Back on after we turned it off: return to the player's own fast value, if they had one.
        if (Journal.IsOurs(t.Key, current) && Journal.BeforeOf(t.Key) is { } b && t.IsOn(b, RamGb)) return b;
        return t.OnValue(Journal.Mode, RamGb);
    }

    public string OffValueFor(Tweak t, string? current)
    {
        if (Journal.IsOurs(t.Key, current) && Journal.BeforeOf(t.Key) is { } b && !t.IsOn(b, RamGb)) return b;
        return t.Off;
    }

    public Dictionary<string, string> PresetChanges(CfgFile cfg, Level preset)
    {
        var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in TweakCatalog.All)
        {
            if (!cfg.TryGet(t.Key, out var cur)) continue;
            string? pv = t.ValueFor(preset, RamGb);
            bool ours = Journal.IsOurs(t.Key, cur);

            if (pv is not null)
            {
                string desired = pv;
                if (ours)
                {
                    // Never end up slower than what the player had before RustTune.
                    if (Journal.BeforeOf(t.Key) is { } before && t.AtLeastAsFast(before, pv)) desired = before;
                }
                else if (t.AtLeastAsFast(cur, pv))
                {
                    continue; // the player's own value is already as fast or faster: leave it alone
                }
                if (!Tweak.Same(cur, desired)) changes[t.Key] = desired;
            }
            else if (ours && t.IsOn(cur, RamGb))
            {
                changes[t.Key] = OffValueFor(t, cur); // not in this preset: undo only what we did
            }
        }
        return changes;
    }

    /// <summary>Puts back every value RustTune changed that the player has not changed since.</summary>
    public Dictionary<string, string> UndoAllChanges(CfgFile cfg)
    {
        var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, e) in Journal.Entries)
            if (cfg.TryGet(key, out var cur) && Journal.IsOurs(key, cur))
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
    public int Queue(CfgFile current, IReadOnlyDictionary<string, string> changes)
    {
        foreach (var (k, v) in changes)
        {
            if (current.TryGet(k, out var cur) && Tweak.Same(cur, v)) Journal.Pending.Remove(k); // back to what the file has = cancel
            else Journal.Pending[k] = v;
        }
        Journal.Save();
        return Journal.Pending.Count;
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
}
