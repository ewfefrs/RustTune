using System.Text;

namespace RustTune.Core;

/// <summary>Where RustTune keeps its own data (backups, journal, error log).</summary>
public static class AppPaths
{
    /// <summary>%LOCALAPPDATA%\RustTune, or the folder in RUSTTUNE_DATA (portable mode / tests).</summary>
    public static string DataRoot
    {
        get
        {
            string? o = Environment.GetEnvironmentVariable("RUSTTUNE_DATA");
            return !string.IsNullOrWhiteSpace(o)
                ? o
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RustTune");
        }
    }

    public static string ErrorLog => Path.Combine(DataRoot, "error.log");
}

/// <summary>
/// File I/O used for every file RustTune changes. Rules:
/// never decode lossily (a file that is not valid UTF-8 is refused, not "repaired"),
/// keep the BOM as it was, write atomically, keep a read-only flag the user set,
/// read even while another program has the file open, and retry briefly if it is locked.
/// </summary>
public static class SafeFile
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    public static byte[] ReadAllBytes(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    public static (string Text, bool Bom) Decode(byte[] bytes, string nameForErrors)
    {
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        try
        {
            return (StrictUtf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)), bom);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException(
                $"{nameForErrors} is not a valid UTF-8 text file. RustTune will not edit it, to avoid damaging it.");
        }
    }

    public static byte[] Encode(string text, bool bom)
    {
        byte[] body = StrictUtf8.GetBytes(text);
        if (!bom) return body;
        var all = new byte[body.Length + 3];
        all[0] = 0xEF; all[1] = 0xBB; all[2] = 0xBF;
        Buffer.BlockCopy(body, 0, all, 3, body.Length);
        return all;
    }

    /// <summary>
    /// Writes via a temp file in the same folder and swaps it in, so a crash or power loss
    /// leaves either the old or the new file, never half of one. A read-only flag is kept.
    /// </summary>
    public static void WriteAtomic(string path, byte[] bytes)
    {
        string tmp = path + ".rusttune.tmp";
        FileAttributes? attrs = File.Exists(path) ? File.GetAttributes(path) : null;
        bool readOnly = attrs is { } a && a.HasFlag(FileAttributes.ReadOnly);
        try
        {
            File.WriteAllBytes(tmp, bytes);
            if (readOnly) File.SetAttributes(path, attrs!.Value & ~FileAttributes.ReadOnly);

            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try
            {
                File.Replace(tmp, path, null);
            }
            catch (Exception e) when (e is PlatformNotSupportedException
                                      || (e is IOException io && io.HResult != SharingViolation && io.HResult != LockViolation))
            {
                // Some drives (FAT32/exFAT, network shares) cannot do an atomic replace.
                File.Copy(tmp, path, overwrite: true);
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ }
            if (readOnly)
                try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly); } catch { }
        }
    }

    /// <summary>Retries an action a few times while the file is locked by another program (e.g. the game closing).</summary>
    public static T WithRetry<T>(Func<T> action, int attempts = 8, int delayMs = 300)
    {
        for (int i = 1; ; i++)
        {
            try { return action(); }
            catch (IOException e) when (i < attempts && (e.HResult == SharingViolation || e.HResult == LockViolation))
            {
                Thread.Sleep(delayMs);
            }
        }
    }
}
