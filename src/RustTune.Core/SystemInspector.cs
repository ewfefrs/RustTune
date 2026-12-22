using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RustTune.Core;

public enum Severity { Ok, Info, Warning }

public enum FixKind { None, SetHighPerformancePlan, SetGpuPreference }

public sealed record Check(
    string Id, Severity Severity,
    string TitleEn, string TitleRu,
    string DetailEn, string DetailRu,
    FixKind Fix = FixKind.None);

public sealed record PcInfo(string Cpu, IReadOnlyList<string> Gpus, int RamGb, int LogicalCores);

/// <summary>
/// Read-only look at the PC. The only things RustTune can change here are the two explicit,
/// user-clicked fixes in <see cref="FixKind"/>; both work without administrator rights.
/// </summary>
public static class SystemInspector
{
    public const string HighPerformanceGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string BalancedGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";
    private const string PowerSaverGuid = "a1841308-3541-4fab-bc81-f71556f20b4a";

    public static PcInfo GetPcInfo()
    {
        string cpu = ReadString(Registry.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")?.Trim() ?? "Unknown CPU";
        return new PcInfo(cpu, GetGpuNames(), GetRamGb(), Environment.ProcessorCount);
    }

    /// <summary>Never throws: the app must start even on an unusual PC.</summary>
    public static PcInfo GetPcInfoSafe()
    {
        try { return GetPcInfo(); }
        catch { return new PcInfo("Unknown CPU", Array.Empty<string>(), 16, Environment.ProcessorCount); }
    }

    public static IReadOnlyList<string> GetGpuNames()
    {
        var names = new List<string>();
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls is null) return names;
            foreach (var sub in cls.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
            {
                using var k = cls.OpenSubKey(sub);
                if (k?.GetValue("DriverDesc") is string d && IsRealGpu(d) && !names.Contains(d))
                    names.Add(d);
            }
        }
        catch { /* best effort */ }
        return names;
    }

    private static readonly string[] VirtualAdapterWords =
        { "Basic", "Remote", "Virtual", "Parsec", "Idd", "DisplayLink", "Citrix", "VMware", "Hyper-V", "Mirage", "Spacedesk", "Sunshine" };

    /// <summary>Virtual displays (streaming, remote desktop, VR mirrors) are not real GPUs and must not trigger GPU advice.</summary>
    public static bool IsRealGpu(string name) =>
        !VirtualAdapterWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Graphics built into the processor.</summary>
    public static bool IsIntegrated(string gpu) =>
        Regex.IsMatch(gpu, @"Radeon(\(TM\))? (Vega \d+ )?Graphics$|Radeon \d{3}M|Intel\(R\) (U?HD|Iris)", RegexOptions.IgnoreCase);

    public static string? LastRenderer(string logPath)
    {
        try
        {
            using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs);
            for (int i = 0; i < 400 && r.ReadLine() is { } line; i++)
                if (Regex.Match(line, @"Renderer:\s+(.+?)\s*(\(ID=.*)?$") is { Success: true } m) return m.Groups[1].Value;
        }
        catch { /* no log yet */ }
        return null;
    }

    public static int GetRamGb()
    {
        // What is installed (32), not what is left after the hardware takes its share (31.4).
        if (GetPhysicallyInstalledSystemMemory(out long kb) && kb > 0) return (int)Math.Round(kb / 1024.0 / 1024);
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? (int)Math.Round(m.ullTotalPhys / 1024.0 / 1024 / 1024) : 16;
    }

    public static List<Check> RunChecks(string? rustGameDir)
    {
        var list = new List<Check>();
        var pc = GetPcInfoSafe();

        // --- Power plan ---------------------------------------------------------------------
        string? plan = ActivePowerPlanGuid();
        bool hpExists = PowerPlanExists(HighPerformanceGuid);
        if (plan is null)
            list.Add(new("power", Severity.Info, "Power plan unknown", "План питания не определён",
                "Could not read the active power plan.", "Не удалось прочитать активный план питания."));
        else if (plan is PowerSaverGuid or BalancedGuid)
        {
            bool saver = plan == PowerSaverGuid;
            string en = saver ? "“Power saver” slows the processor down in games." : "“Balanced” can hold the processor back a little in games.";
            string ru = saver ? "«Экономия энергии» замедляет процессор в играх." : "«Сбалансированная» может немного сдерживать процессор в играх.";
            if (hpExists)
                list.Add(new("power", saver ? Severity.Warning : Severity.Info,
                    "Power plan can be faster", "План питания можно ускорить",
                    en + " Switch to “High performance” (on a laptop: only while plugged in).",
                    ru + " Включите «Высокую производительность» (на ноутбуке — только от сети).",
                    FixKind.SetHighPerformancePlan));
            else
                list.Add(new("power", saver ? Severity.Warning : Severity.Info,
                    "Power plan can be faster", "План питания можно ускорить",
                    en + " This PC has no “High performance” plan; use Settings → System → Power → Power mode → Best performance.",
                    ru + " На этом ПК нет плана «Высокая производительность»; выберите Параметры → Система → Питание → Режим питания → Макс. производительность."));
        }
        else
            list.Add(new("power", Severity.Ok, "Power plan is fine", "План питания в порядке",
                "A performance-oriented power plan is active.", "Активен план питания, ориентированный на производительность."));

        // --- Game Mode / Game DVR -----------------------------------------------------------
        object? gm = ReadValue(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
        if (gm is int g && g == 0)
            list.Add(new("gamemode", Severity.Warning, "Windows Game Mode is off", "Игровой режим Windows выключен",
                "Turn it on: Settings → Gaming → Game Mode.", "Включите: Параметры → Игры → Игровой режим."));
        else
            list.Add(new("gamemode", Severity.Ok, "Windows Game Mode is on", "Игровой режим Windows включён",
                "Windows prioritises the game over background tasks.", "Windows отдаёт приоритет игре перед фоновыми задачами."));

        // "Record what happened" = HistoricalCaptureEnabled. (GameDVR_Enabled only means captures are allowed at all.)
        object? dvr = ReadValue(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled");
        if (dvr is int d && d == 1)
            list.Add(new("dvr", Severity.Warning, "Xbox background recording is on", "Включена фоновая запись Xbox",
                "Turn off: Settings → Gaming → Captures → Record in the background.",
                "Отключите: Параметры → Игры → Клипы → Запись в фоновом режиме."));

        // --- Memory / page file -------------------------------------------------------------
        if (pc.RamGb < 16)
            list.Add(new("ram", Severity.Warning, $"Only {pc.RamGb} GB of RAM", $"Всего {pc.RamGb} ГБ оперативной памяти",
                "Rust likes 16 GB or more. Close other programs while playing.",
                "Rust комфортнее чувствует себя на 16 ГБ и больше. Закрывайте остальные программы."));
        else
            list.Add(new("ram", Severity.Ok, $"{pc.RamGb} GB of RAM", $"{pc.RamGb} ГБ оперативной памяти", "Enough for Rust.", "Достаточно для Rust."));

        if (!HasPageFile())
            list.Add(new("pagefile", Severity.Warning, "No page file", "Файл подкачки отключён",
                "Rust can crash with 'out of memory' without a page file. Set it to system managed.",
                "Rust может вылетать с «out of memory» без файла подкачки. Поставьте «по выбору системы»."));

        // --- Which GPU the game really used last time (from the game's own log) ---------------
        if (rustGameDir is not null && LastRenderer(Path.Combine(rustGameDir, "output_log.txt")) is { } used)
        {
            string? strong = pc.Gpus.FirstOrDefault(g => !IsIntegrated(g));
            if (IsIntegrated(used) && strong is not null)
                list.Add(new("gpu", Severity.Warning, "Rust runs on the weak graphics card", "Rust работает на слабой видеокарте",
                    $"The game last started on {used}, although this PC has {strong}.",
                    $"В последний раз игра запустилась на {used}, хотя в этом ПК есть {strong}.",
                    FixKind.SetGpuPreference));
            else
                list.Add(new("gpu", Severity.Ok, "Graphics card", "Видеокарта",
                    $"The game last ran on {used}.", $"В последний раз игра работала на {used}."));
        }
        return list;
    }

    // ------------------------------------------------------------------------ fixes (explicit, user-clicked)

    public static string? ActivePowerPlan() => ActivePowerPlanGuid();

    public static void SetHighPerformancePlan() => SetPowerPlan(HighPerformanceGuid);

    public static void SetPowerPlan(string guid)
    {
        if (!Guid.TryParse(guid, out var g)) throw new ArgumentException("Not a power plan id.", nameof(guid));
        var (code, _) = RunPowercfg($"/setactive {g}");
        if (code != 0) throw new InvalidOperationException("powercfg could not switch the plan (exit code " + code + ").");
    }

    private const string GpuPrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    public static void SetHighPerfGpuPreference(string rustClientExe)
    {
        using var k = Registry.CurrentUser.CreateSubKey(GpuPrefKey);
        k.SetValue(rustClientExe, MergeGpuPreference(k.GetValue(rustClientExe) as string), RegistryValueKind.String);
    }

    public static string? GpuPreferenceOf(string exe) => ReadValue(Registry.CurrentUser, GpuPrefKey, exe) as string;

    /// <summary>Sets the whole value, or removes it when empty.</summary>
    public static void SetGpuPreferenceOf(string exe, string value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(GpuPrefKey);
        if (value.Length == 0) k.DeleteValue(exe, throwOnMissingValue: false);
        else k.SetValue(exe, value, RegistryValueKind.String);
    }

    /// <summary>Sets GpuPreference=2 while keeping any other per-app graphics settings Windows stored in the same value.</summary>
    public static string MergeGpuPreference(string? existing)
    {
        var parts = (existing ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !p.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase))
            .ToList();
        parts.Add("GpuPreference=2");
        return string.Join(";", parts) + ";";
    }

    // ------------------------------------------------------------------------ helpers

    public static bool IsHighPerfGpuPreferenceSet(string rustClientExe) =>
        ReadValue(Registry.CurrentUser, GpuPrefKey, rustClientExe) is string s
        && s.Split(';', StringSplitOptions.TrimEntries).Any(p => p.Equals("GpuPreference=2", StringComparison.OrdinalIgnoreCase));

    private static (int Code, string Output) RunPowercfg(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("powercfg", args)
        { RedirectStandardOutput = true, CreateNoWindow = true, UseShellExecute = false })
            ?? throw new InvalidOperationException("powercfg could not be started.");
        string o = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(8000))
        {
            try { p.Kill(); } catch { }
            throw new TimeoutException("powercfg did not respond.");
        }
        return (p.ExitCode, o);
    }

    private static string? ActivePowerPlanGuid()
    {
        try
        {
            var (_, o) = RunPowercfg("/getactivescheme");
            var m = Regex.Match(o, @"[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
            return m.Success ? m.Value.ToLowerInvariant() : null;
        }
        catch { return null; }
    }

    private static bool PowerPlanExists(string guid)
    {
        try { return RunPowercfg("/list").Output.Contains(guid, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private static bool HasPageFile()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
            if (k?.GetValue("PagingFiles") is string[] pf) return pf.Any(s => !string.IsNullOrWhiteSpace(s));
            return true;
        }
        catch { return true; }
    }

    private static object? ReadValue(RegistryKey hive, string sub, string name)
    {
        try { using var k = hive.OpenSubKey(sub); return k?.GetValue(name); }
        catch { return null; }
    }

    private static string? ReadString(RegistryKey hive, string sub, string name) => ReadValue(hive, sub, name) as string;

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out long totalKb);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
