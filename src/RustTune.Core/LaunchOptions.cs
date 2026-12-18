namespace RustTune.Core;

/// <summary>
/// Reads and changes a game's launch options inside Steam's <c>localconfig.vdf</c>.
/// The change is a surgical text edit (only the one value, or one new line, is touched);
/// the rest of the file is byte-for-byte unchanged. The result is parsed again and checked
/// before anything is written, so a bug can never silently produce a broken Steam config.
/// Steam must be closed while the file is written, otherwise Steam overwrites it on exit.
/// </summary>
public static class LaunchOptions
{
    public const string High = "-high";

    public static string? Get(string vdfText, string appId = SteamLocator.RustAppId) =>
        FindApp(Vdf.Parse(vdfText), appId)?.Get("LaunchOptions");

    /// <summary>Returns the new file text with the launch options set for the app.</summary>
    public static string Set(string vdfText, string options, string appId = SteamLocator.RustAppId)
    {
        if (options.Contains('\n') || options.Contains('\r'))
            throw new ArgumentException("Launch options must be a single line.", nameof(options));

        var root = Vdf.Parse(vdfText);
        string eol = vdfText.Contains("\r\n") ? "\r\n" : "\n";
        string result;

        var app = FindApp(root, appId);
        if (app is not null)
        {
            var opt = app.Leaf("LaunchOptions");
            result = opt is not null
                ? vdfText[..opt.ValueStart] + Vdf.Quote(options) + vdfText[opt.ValueEnd..]
                : vdfText.Insert(app.OpenPos + 1, eol + Tabs(app.Depth + 1) + "\"LaunchOptions\"\t\t" + Vdf.Quote(options));
        }
        else
        {
            var apps = FindApps(root) ?? throw new InvalidDataException(
                "Steam's localconfig.vdf has no Software/Valve/Steam/apps section. Start Rust once from Steam and try again.");
            string block = eol + Tabs(apps.Depth + 1) + Vdf.Quote(appId)
                + eol + Tabs(apps.Depth + 1) + "{"
                + eol + Tabs(apps.Depth + 2) + "\"LaunchOptions\"\t\t" + Vdf.Quote(options)
                + eol + Tabs(apps.Depth + 1) + "}";
            result = vdfText.Insert(apps.OpenPos + 1, block);
        }

        // Safety net: the edited file must still parse and must read back exactly what we wrote.
        if (Get(result, appId) != options)
            throw new InvalidDataException("Verification of the edited Steam config failed; nothing was written.");
        return result;
    }

    /// <summary>Adds or removes -high, keeping every other option exactly as typed.</summary>
    public static string WithHigh(string? options, bool on)
    {
        var tokens = (options ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => !t.Equals(High, StringComparison.OrdinalIgnoreCase)).ToList();
        if (on) tokens.Insert(0, High);
        return string.Join(' ', tokens);
    }

    public static bool HasHigh(string? options) =>
        (options ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(t => t.Equals(High, StringComparison.OrdinalIgnoreCase));

    public static string? ReadFile(string vdfPath, string appId = SteamLocator.RustAppId)
    {
        var (text, _) = SafeFile.Decode(SafeFile.ReadAllBytes(vdfPath), "localconfig.vdf");
        return Get(text, appId);
    }

    /// <summary>
    /// Changes the launch options in the file (backup first, atomic write, BOM kept).
    /// Returns the new options, or null when nothing had to change.
    /// </summary>
    public static string? UpdateFile(string vdfPath, Func<string?, string> change, BackupService backups,
                                     string appId = SteamLocator.RustAppId)
    {
        var (text, bom) = SafeFile.Decode(SafeFile.ReadAllBytes(vdfPath), "localconfig.vdf");
        string? current = Get(text, appId);
        string wanted = change(current);
        if (current == wanted || (current is null && wanted.Length == 0)) return null;

        string updated = Set(text, wanted, appId);
        backups.Create(vdfPath, "launch-options");
        SafeFile.WriteAtomic(vdfPath, SafeFile.Encode(updated, bom));
        return wanted;
    }

    private static VdfNode? FindApps(VdfNode root) =>
        root.Path("UserLocalConfigStore", "Software", "Valve", "Steam", "apps");

    private static VdfNode? FindApp(VdfNode root, string appId) => FindApps(root)?.Block(appId);

    private static string Tabs(int n) => new('\t', n);
}
