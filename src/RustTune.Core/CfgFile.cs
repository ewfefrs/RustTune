using System.Text.RegularExpressions;

namespace RustTune.Core;

/// <summary>
/// Reads and edits Rust's <c>client.cfg</c> (lines of the form <c>key "value"</c>).
/// Edits are surgical: every line, the line endings and the BOM stay exactly as they were
/// except for the values that are changed. Keys that are not in the file are never added.
/// If a key appears twice, the last one wins (that is how the game reads it too).
/// </summary>
public sealed class CfgFile
{
    private static readonly Regex LineRx = new(@"^(?<key>[^\s""]+)(?<sep>\s+)""(?<val>[^""]*)""(?<tail>\s*)$", RegexOptions.Compiled);

    /// <summary>Real client.cfg files are ~15 KB. Anything huge is not what we think it is.</summary>
    private const int MaxSize = 4 * 1024 * 1024;

    private readonly List<string> _lines;
    private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _eol;
    private readonly bool _bom;
    private readonly bool _trailingEol;

    public string Path { get; }

    private CfgFile(string path, List<string> lines, string eol, bool bom, bool trailingEol)
    {
        Path = path;
        _lines = lines;
        _eol = eol;
        _bom = bom;
        _trailingEol = trailingEol;
        for (int i = 0; i < _lines.Count; i++)
        {
            var m = LineRx.Match(_lines[i]);
            if (m.Success) _index[m.Groups["key"].Value] = i;
        }
    }

    public static CfgFile Load(string path) => Parse(SafeFile.ReadAllBytes(path), path);

    public static CfgFile Parse(byte[] bytes, string path = "client.cfg")
    {
        if (bytes.Length > MaxSize) throw new InvalidDataException($"{System.IO.Path.GetFileName(path)} is unexpectedly large; not editing it.");
        var (text, bom) = SafeFile.Decode(bytes, System.IO.Path.GetFileName(path));
        string eol = text.Contains("\r\n") ? "\r\n" : "\n";
        bool trailing = text.EndsWith('\n');
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (trailing && lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return new CfgFile(path, lines, eol, bom, trailing);
    }

    public int Count => _index.Count;

    public IEnumerable<(string Key, string Value)> All => _index.Select(p => (p.Key, LineRx.Match(_lines[p.Value]).Groups["val"].Value));

    public bool Contains(string key) => _index.ContainsKey(key);

    public bool TryGet(string key, out string value)
    {
        if (_index.TryGetValue(key, out int i))
        {
            value = LineRx.Match(_lines[i]).Groups["val"].Value;
            return true;
        }
        value = "";
        return false;
    }

    /// <summary>Changes the value of an existing key. Returns false when the key is not in the file.</summary>
    public bool Set(string key, string value)
    {
        if (!_index.TryGetValue(key, out int i)) return false;
        if (value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            throw new ArgumentException("Value must not contain quotes or line breaks.", nameof(value));
        var m = LineRx.Match(_lines[i]);
        _lines[i] = m.Groups["key"].Value + m.Groups["sep"].Value + "\"" + value + "\"" + m.Groups["tail"].Value;
        return true;
    }

    public byte[] ToBytes() => SafeFile.Encode(string.Join(_eol, _lines) + (_trailingEol ? _eol : ""), _bom);

    public void Save(string? destination = null) => SafeFile.WriteAtomic(destination ?? Path, ToBytes());
}
