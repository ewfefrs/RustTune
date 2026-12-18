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

    public static int GetRamGb()
    {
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

        // --- GPU selection ------------------------------------------------------------------
        if (pc.Gpus.Count >= 2)
        {
            string gpus = string.Join(", ", pc.Gpus);
            bool? ok = rustGameDir is null ? null : IsHighPerfGpuPreferenceSet(Path.Combine(rustGameDir, "RustClient.exe"));
            if (ok == false)
                list.Add(new("gpu", Severity.Warning, "Windows may run Rust on the wrong GPU", "Windows может запускать Rust не на той видеокарте",
                    $"You have several GPUs ({gpus}). Tell Windows to use the high-performance one for RustClient.exe.",
                    $"У вас несколько видеокарт ({gpus}). Укажите Windows использовать для RustClient.exe мощную.",
                    FixKind.SetGpuPreference));
            else
                list.Add(new("gpu", Severity.Info, "Several GPUs detected", "Найдено несколько видеокарт",
                    $"{gpus}. Tip: plug every monitor into the strong card; a monitor on the integrated GPU shares memory bandwidth with the CPU.",
                    $"{gpus}. Совет: подключите все мониторы к мощной видеокарте; монитор на встроенной графике делит память с процессором."));
        }

        // --- Manual tips --------------------------------------------------------------------
        if (pc.Cpu.Contains("AMD", StringComparison.OrdinalIgnoreCase))
            list.Add(new("chipset", Severity.Info, "AMD chipset driver", "Драйвер чипсета AMD",
                "Install the latest AMD chipset driver from amd.com: it adds Ryzen-aware power management.",
                "Установите свежий драйвер чипсета с amd.com: он добавляет управление питанием, учитывающее Ryzen."));
        list.Add(new("defender", Severity.Info, "Antivirus exclusion", "Исключение в антивирусе",
            "Adding the Rust folder to Windows Security exclusions can reduce stutter while loading (needs admin; do it manually).",
            "Добавление папки Rust в исключения Защитника Windows может уменьшить подлагивания при загрузке (нужны права админа, вручную)."));
        return list;
    }

    // ------------------------------------------------------------------------ fixes (explicit, user-clicked)

    public static void SetHighPerformancePlan()
    {
        var (code, _) = RunPowercfg($"/setactive {HighPerformanceGuid}");
        if (code != 0) throw new InvalidOperationException("powercfg could not switch the plan (exit code " + code + ").");
    }

    private const string GpuPrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    public static void SetHighPerfGpuPreference(string rustClientExe)
    {
        using var k = Registry.CurrentUser.CreateSubKey(GpuPrefKey);
        k.SetValue(rustClientExe, MergeGpuPreference(k.GetValue(rustClientExe) as string), RegistryValueKind.String);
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

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
