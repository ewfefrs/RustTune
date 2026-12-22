using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustTune.Core;

/// <summary>One finished run of Rust's own benchmark on the player's PC.</summary>
/// <param name="Preset">"recommended", "maximum" or "" when the settings match neither.</param>
public sealed record BenchRun(DateTime StartedUtc, double FrameMs, string Preset, int On, int Total, bool Hidden = false)
{
    public double Fps => 1000 / FrameMs;
    public double PercentVersus(BenchRun other) => (Fps / other.Fps - 1) * 100;
}

/// <summary>Follows output_log.txt, where the game writes the benchmark result.</summary>
public sealed partial class BenchLog(string path)
{
    public const string Scene = "BiomeBenchmark";
    public const string Command = "client.benchmark " + Scene;

    [GeneratedRegex(@"^(\d{4}-\d\d-\d\dT[\d:.]+Z)\|")] private static partial Regex Stamp();
    [GeneratedRegex(@"\] Average frame time: ([\d.,]+)ms over (\d+) frames")] private static partial Regex Average();

    private long _offset;
    private byte[] _head = [];
    private readonly List<byte> _tail = [];
    private DateTime? _started;
    private double? _ms;

    /// <summary>Start time of a run that has not finished yet.</summary>
    public DateTime? RunningSinceUtc => _started;

    /// <summary>Reads what was added since the last call and returns the runs that finished in it.</summary>
    public List<(DateTime StartedUtc, double FrameMs)> Poll()
    {
        var done = new List<(DateTime, double)>();
        if (!File.Exists(path)) return done;
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        // The game starts a new log at every launch: a different beginning means a different file.
        var head = new byte[Math.Min(64, f.Length)];
        f.ReadExactly(head);
        if (f.Length < _offset || !head.AsSpan().StartsWith(_head)) { _offset = 0; _tail.Clear(); _started = null; _ms = null; }
        _head = head;
        if (f.Length == _offset) return done;

        f.Position = _offset;
        var buffer = new byte[64 * 1024];
        int n;
        while ((n = f.Read(buffer)) > 0)
        {
            _offset += n;
            for (int i = 0; i < n; i++)
            {
                if (buffer[i] != (byte)'\n') { _tail.Add(buffer[i]); continue; }
                Line(Encoding.UTF8.GetString(_tail.ToArray()), done);
                _tail.Clear();
            }
        }
        return done;
    }

    private void Line(string line, List<(DateTime, double)> done)
    {
        if (line.Contains("Opening Scene: ", StringComparison.Ordinal))
        {
            _ms = null;
            _started = line.TrimEnd().EndsWith("Opening Scene: " + Scene, StringComparison.Ordinal) && Stamp().Match(line) is { Success: true } m
                && DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : null;
        }
        else if (_started is null) { }
        else if (Average().Match(line) is { Success: true } a && Values.Number(a.Groups[1].Value.Replace(',', '.'), out var ms) && ms > 0) _ms = ms;
        else if (line.Contains("Benchmarks Done", StringComparison.Ordinal))
        {
            if (_ms is { } v) done.Add((_started.Value, v));
            _started = null;
            _ms = null;
        }
    }
}

/// <summary>Past runs, kept in the RustTune data folder.</summary>
public sealed class BenchHistory
{
    private const int Keep = 40;
    private readonly string _path;
    private List<BenchRun> _all = [];

    private BenchHistory(string path) => _path = path;

    public static BenchHistory Load(string? path = null)
    {
        var h = new BenchHistory(path ?? Path.Combine(AppPaths.DataRoot, "benchmarks.json"));
        try { if (File.Exists(h._path)) h._all = JsonSerializer.Deserialize<List<BenchRun>>(File.ReadAllText(h._path))?.Where(r => r is { FrameMs: > 0 }).ToList() ?? []; }
        catch (JsonException) { /* damaged list: start over, nothing else depends on it */ }
        return h;
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<BenchRun> Runs => _all.Where(r => !r.Hidden).OrderBy(r => r.StartedUtc).ToList();

    /// <summary>False when this run is already known (the log is read again after a restart).</summary>
    public bool Add(BenchRun run)
    {
        if (_all.Any(r => r.StartedUtc == run.StartedUtc)) return false;
        _all.Add(run);
        _all = _all.OrderByDescending(r => r.StartedUtc).Take(Keep).ToList();
        Save();
        return true;
    }

    /// <summary>Hidden, not deleted: otherwise the same log would bring it back.</summary>
    public void Remove(BenchRun run)
    {
        _all = _all.Select(r => r.StartedUtc == run.StartedUtc ? r with { Hidden = true } : r).ToList();
        Save();
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        SafeFile.WriteAtomic(_path, JsonSerializer.SerializeToUtf8Bytes(_all));
    }
}
