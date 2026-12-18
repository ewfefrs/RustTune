using System.Text;

namespace RustTune.Core;

/// <summary>A node of a Valve KeyValues (VDF) text file, with source positions for surgical edits.</summary>
public sealed class VdfNode
{
    public string Name { get; internal set; } = "";
    public string? Value { get; internal set; }
    public bool IsBlock { get; internal set; }
    /// <summary>Span of the quoted value token, quotes included.</summary>
    public int ValueStart { get; internal set; }
    public int ValueEnd { get; internal set; }
    /// <summary>Index of the block's '{'.</summary>
    public int OpenPos { get; internal set; } = -1;
    public int Depth { get; internal set; }
    public List<VdfNode> Children { get; } = new();

    public VdfNode? Block(string name) =>
        Children.FirstOrDefault(c => c.IsBlock && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public VdfNode? Leaf(string name) =>
        Children.FirstOrDefault(c => !c.IsBlock && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public string? Get(string name) => Leaf(name)?.Value;

    public VdfNode? Path(params string[] names)
    {
        VdfNode? n = this;
        foreach (var name in names)
        {
            n = n.Block(name);
            if (n is null) return null;
        }
        return n;
    }
}

/// <summary>Minimal, strict VDF reader. Anything unexpected throws instead of guessing.</summary>
public static class Vdf
{
    public static VdfNode Parse(string text)
    {
        int pos = 0;
        var root = new VdfNode { IsBlock = true, Depth = -1 };
        ParseBlock(text, ref pos, root, topLevel: true);
        return root;
    }

    public static string Quote(string value) =>
        "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static void ParseBlock(string s, ref int pos, VdfNode parent, bool topLevel)
    {
        while (true)
        {
            SkipTrivia(s, ref pos);
            if (pos >= s.Length)
            {
                if (topLevel) return;
                throw new InvalidDataException("Unexpected end of file (missing '}').");
            }
            if (s[pos] == '}')
            {
                if (topLevel) throw new InvalidDataException("Unexpected '}'.");
                pos++;
                return;
            }
            if (s[pos] != '"') throw new InvalidDataException($"Unexpected character '{s[pos]}' at {pos}.");

            string name = ReadQuoted(s, ref pos, out _, out _);
            SkipTrivia(s, ref pos);
            if (pos >= s.Length) throw new InvalidDataException("Unexpected end of file after key.");

            var node = new VdfNode { Name = name, Depth = parent.Depth + 1 };
            if (s[pos] == '{')
            {
                node.IsBlock = true;
                node.OpenPos = pos;
                pos++;
                ParseBlock(s, ref pos, node, topLevel: false);
            }
            else if (s[pos] == '"')
            {
                node.Value = ReadQuoted(s, ref pos, out int vs, out int ve);
                node.ValueStart = vs;
                node.ValueEnd = ve;
            }
            else throw new InvalidDataException($"Unexpected character '{s[pos]}' at {pos}.");
            parent.Children.Add(node);
        }
    }

    private static void SkipTrivia(string s, ref int pos)
    {
        while (pos < s.Length)
        {
            char c = s[pos];
            if (char.IsWhiteSpace(c)) { pos++; continue; }
            if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '/')
            {
                while (pos < s.Length && s[pos] != '\n') pos++;
                continue;
            }
            if (c == '[') // platform conditional such as [$WIN32]
            {
                int close = s.IndexOf(']', pos);
                if (close < 0) throw new InvalidDataException("Unterminated '['.");
                pos = close + 1;
                continue;
            }
            break;
        }
    }

    private static string ReadQuoted(string s, ref int pos, out int start, out int end)
    {
        start = pos;
        pos++; // opening quote
        var sb = new StringBuilder();
        while (true)
        {
            if (pos >= s.Length) throw new InvalidDataException("Unterminated string.");
            char c = s[pos++];
            if (c == '"') break;
            if (c == '\\' && pos < s.Length)
            {
                char e = s[pos++];
                sb.Append(e switch { 'n' => '\n', 't' => '\t', '\\' => '\\', '"' => '"', _ => e });
            }
            else sb.Append(c);
        }
        end = pos;
        return sb.ToString();
    }
}
