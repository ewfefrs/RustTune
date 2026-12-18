using System.Globalization;

namespace RustTune.Core;

public sealed record BackupEntry(string Path, string Label, DateTime Created, string OriginalName);

/// <summary>
/// Every write RustTune makes is preceded by a backup in %LOCALAPPDATA%\RustTune\backups.
/// File name: yyyyMMdd-HHmmss_label_original-file-name. The first copy of each file is also
/// kept forever as original_&lt;name&gt;. Old timestamped copies are pruned (newest are kept).
/// </summary>
public sealed class BackupService
{
    public const int KeepPerFile = 40;

    public string Root { get; }

    public BackupService(string? root = null)
    {
        Root = root ?? System.IO.Path.Combine(AppPaths.DataRoot, "backups");
    }

    public string Create(string sourceFile, string label)
    {
        Directory.CreateDirectory(Root);
        string name = System.IO.Path.GetFileName(sourceFile);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string safeLabel = Sanitize(label);
        string dest = System.IO.Path.Combine(Root, $"{stamp}_{safeLabel}_{name}");
        for (int n = 1; File.Exists(dest); n++)
            dest = System.IO.Path.Combine(Root, $"{stamp}-{n}_{safeLabel}_{name}");

        byte[] bytes = SafeFile.ReadAllBytes(sourceFile);
        File.WriteAllBytes(dest, bytes);

        string original = System.IO.Path.Combine(Root, "original_" + name);
        if (!File.Exists(original)) File.WriteAllBytes(original, bytes);

        Prune(name);
        return dest;
    }

    public IReadOnlyList<BackupEntry> List(string? originalName = null)
    {
        if (!Directory.Exists(Root)) return Array.Empty<BackupEntry>();
        var list = new List<BackupEntry>();
        foreach (var f in Directory.EnumerateFiles(Root))
        {
            var e = TryParse(f);
            if (e is null) continue;
            if (originalName is not null && !e.OriginalName.Equals(originalName, StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(e);
        }
        return list.OrderByDescending(e => e.Label == "original" ? DateTime.MinValue : e.Created).ToList();
    }

    /// <summary>Restores a backup over <paramref name="destination"/> (the current file is backed up first).</summary>
    public void Restore(BackupEntry entry, string destination)
    {
        byte[] bytes = SafeFile.ReadAllBytes(entry.Path);
        if (File.Exists(destination)) Create(destination, "before-restore");
        SafeFile.WriteAtomic(destination, bytes);
    }

    private static BackupEntry? TryParse(string file)
    {
        string fn = System.IO.Path.GetFileName(file);
        if (fn.StartsWith("original_", StringComparison.Ordinal))
            return new BackupEntry(file, "original", File.GetCreationTime(file), fn["original_".Length..]);

        var parts = fn.Split('_', 3);
        if (parts.Length != 3 || parts[0].Length < 15 || parts[2].Length == 0) return null;   // not ours: ignore
        if (!DateTime.TryParseExact(parts[0][..15], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var created))
            return null;
        return new BackupEntry(file, parts[1], created, parts[2]);
    }

    private void Prune(string originalName)
    {
        try
        {
            var old = List(originalName).Where(e => e.Label != "original").Skip(KeepPerFile).ToList();
            foreach (var e in old) File.Delete(e.Path);
        }
        catch { /* pruning is best effort */ }
    }

    private static string Sanitize(string s)
    {
        string r = new(s.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '-').ToArray());
        return r.Length == 0 ? "backup" : r;
    }
}
