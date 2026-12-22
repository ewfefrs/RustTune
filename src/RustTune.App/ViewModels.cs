using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using RustTune.Core;

namespace RustTune.App;

public abstract class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    protected static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
}

/// <summary>A line in the list: a single tweak with a switch, or a preset with a button.</summary>
public sealed class Row : Notifier
{
    private bool _on;

    public Tweak? Tweak { get; init; }
    public Preset? Preset { get; init; }
    public string Group { get; init; } = "";
    public string Title { get; init; } = "";
    public string Note { get; init; } = "";
    public string ButtonText { get; init; } = "";
    public bool Available { get; init; } = true;
    public double? GainPercent { get; init; }

    /// <summary>Raised only when the user flips the switch.</summary>
    public event Action<Row, bool>? Toggled;

    public Row(bool on) => _on = on;

    public string Id => Tweak?.Id ?? (Preset == Core.Preset.Maximum ? "maximum" : "recommended");
    public bool IsTweak => Tweak is not null;
    public bool IsPreset => Preset is not null;
    public bool HasNote => Note.Length > 0;
    public double RowHeight => IsPreset ? 46 : 38;
    public double TextOpacity => Available ? 1 : 0.5;
    public string Gain => Format.Percent(GainPercent);
    public Brush GainBrush => GainPercent >= Measurements.NoisePercent ? Res("Moss") : Res("Ash");

    public bool IsOn
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Raise();
            Toggled?.Invoke(this, value);
        }
    }
}

public static class Format
{
    /// <summary>"+7 %", "0 %" inside the measuring error, "" when not measured.</summary>
    public static string Percent(double? p) =>
        p is not { } v ? "" : Math.Abs(v) < Measurements.NoisePercent ? "0 %" : (v > 0 ? "+" : "−") + Math.Abs(v).ToString("0", CultureInfo.CurrentUICulture) + " %";
}

public sealed record Number(string Name, string Value, Brush Brush);

public sealed class CheckRow : Notifier
{
    public Check Check { get; }
    private readonly bool _ru;
    public CheckRow(Check c, bool ru) { Check = c; _ru = ru; }

    public string Title => _ru ? Check.TitleRu : Check.TitleEn;
    public string Detail => _ru ? Check.DetailRu : Check.DetailEn;
    public bool HasFix => Check.Fix != FixKind.None;
    public bool HasState => !HasFix;
    public string State => Check.Severity switch
    {
        Severity.Ok => _ru ? "в порядке" : "fine",
        Severity.Warning => _ru ? "стоит исправить" : "worth fixing",
        _ => "",
    };
    public Brush Brush => Res(Check.Severity == Severity.Ok ? "Moss" : "Amber");
    public string FixText => Check.Fix == FixKind.SetHighPerformancePlan ? (_ru ? "Переключить" : "Switch") : (_ru ? "Исправить" : "Fix");
}

public sealed class AppRow : Notifier
{
    private bool _checked;
    public RunningApp Running { get; }
    private readonly bool _ru;

    public AppRow(RunningApp r, bool ru)
    {
        Running = r;
        _ru = ru;
        _checked = r.App.SuggestClose;
    }

    public bool IsChecked { get => _checked; set { _checked = value; Raise(); } }
    public string Name => Running.App.Name;
    public string Memory => Running.MemoryMb >= 1000
        ? (Running.MemoryMb / 1024.0).ToString("0.0", CultureInfo.CurrentUICulture) + (_ru ? " ГБ" : " GB")
        : Running.MemoryMb + (_ru ? " МБ" : " MB");
}

public sealed class BackupRow(BackupEntry entry, bool ru)
{
    public BackupEntry Entry { get; } = entry;
    public string When => Entry.Created.ToString("d MMMM yyyy, HH:mm", CultureInfo.GetCultureInfo(ru ? "ru-RU" : "en-GB"));
    public string What => Entry.OriginalName == "favorites.cfg" ? Text + (ru ? " (избранные серверы)" : " (favourite servers)") : Text;
    private string Text => Entry.Label switch
    {
        "original" when Entry.OriginalName == "keys.cfg" => ru ? "Самые первые бинды, до RustTune" : "The very first binds, before RustTune",
        "original" => ru ? "Самые первые настройки, до RustTune" : "The very first settings, before RustTune",
        "binds" => ru ? "Перед изменением биндов" : "Before changing binds",
        "switch" or "comfort" => ru ? "Перед переключением настройки" : "Before flipping a switch",
        "queued" => ru ? "Перед отложенными изменениями" : "Before queued changes",
        "undo-all" => ru ? "Перед возвратом настроек" : "Before undoing changes",
        "before-original" => ru ? "Перед возвратом изначальных настроек" : "Before going back to the original settings",
        "before-restore" => ru ? "Перед восстановлением копии" : "Before restoring a copy",
        var l when l.StartsWith("preset-max") || l == "preset-aggressive" => ru ? "Перед набором «Максимум FPS»" : "Before “Maximum FPS”",
        var l when l.StartsWith("preset") => ru ? "Перед набором «Рекомендуемый»" : "Before “Recommended”",
        var l => l,
    };
}

/// <summary>One line of the "original settings" list.</summary>
public sealed class OriginalRow(OriginalPart part, bool ru) : Notifier
{
    private bool _open;
    public OriginalPart Part { get; } = part;
    /// <summary>Favourite servers are only offered: the player has probably added new ones since.</summary>
    public bool IsChecked { get; set; } = part.Changed && part.Kind is not (OriginalKind.Favorites or OriginalKind.OtherFile);
    public string Title => Part.Kind switch
    {
        OriginalKind.Graphics => ru ? "Настройки игры" : "Game settings",
        OriginalKind.Binds => ru ? "Бинды" : "Binds",
        OriginalKind.Favorites => ru ? "Избранные серверы" : "Favourite servers",
        OriginalKind.LaunchOptions => ru ? "Параметры запуска в Steam" : "Steam launch options",
        OriginalKind.PowerPlan => ru ? "План питания Windows" : "Windows power plan",
        OriginalKind.Gpu => ru ? "Выбор видеокарты в Windows" : "Graphics card choice in Windows",
        _ => Part.Name,
    };
    public bool Changed => Part.Changed;
    public bool Same => !Part.Changed;
    public string Saved => (ru ? "от " : "from ") + Part.Saved.ToString("d MMMM yyyy, HH:mm", System.Globalization.CultureInfo.GetCultureInfo(ru ? "ru-RU" : "en-GB"));
    public string SameText => ru ? "как было" : "unchanged";
    public string ChangedText => _open ? (ru ? "скрыть" : "hide") : ru ? $"отличий: {Part.Differences.Count}" : $"{Part.Differences.Count} different";
    public string Details => string.Join("\n", Part.Differences);
    public bool IsOpen { get => _open; set { _open = value; Raise(nameof(IsOpen)); Raise(nameof(ChangedText)); } }
}
