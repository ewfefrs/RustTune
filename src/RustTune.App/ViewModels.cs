using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using RustTune.Core;

namespace RustTune.App;

public abstract class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

/// <summary>One card with an on/off switch in the Optimization page.</summary>
public sealed class TweakRow : Notifier
{
    private bool _on;
    private readonly bool _ru;
    private readonly string? _current;
    private readonly bool _missing;
    private readonly bool _pending;

    public Tweak Tweak { get; }

    /// <summary>Raised only when the user flips the switch (not when the list is built).</summary>
    public event Action<TweakRow, bool>? UserToggled;

    public TweakRow(Tweak tweak, bool ru, string? current, bool present, bool on, bool pending)
    {
        Tweak = tweak;
        _ru = ru;
        _current = current;
        _missing = !present;
        _on = on;
        _pending = pending;
    }

    public bool IsOn
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Raise();
            UserToggled?.Invoke(this, value);
        }
    }

    public bool CanToggle => !_missing;
    public double CardOpacity => _missing ? 0.45 : 1.0;

    public string Title => _ru ? Tweak.TitleRu : Tweak.TitleEn;
    public string Explain => _ru ? Tweak.Ru : Tweak.En;

    public string FpsText => (_ru ? "FPS " : "FPS ") + new string('▲', Tweak.CpuImpact) + " " + Tweak.CpuImpact switch
    {
        3 => _ru ? "сильно" : "big gain",
        2 => _ru ? "заметно" : "good gain",
        _ => _ru ? "немного" : "small gain",
    };

    public string VisualText => (_ru ? "Картинка: " : "Picture: ") + Tweak.VisualCost switch
    {
        0 => _ru ? "не меняется" : "unchanged",
        1 => _ru ? "почти не заметно" : "barely noticeable",
        2 => _ru ? "заметно проще" : "visibly simpler",
        _ => _ru ? "сильно проще" : "much simpler",
    };

    public Brush VisualBrush => (Brush)Application.Current.FindResource(Tweak.VisualCost switch
    {
        0 or 1 => "Ok",
        2 => "Warn",
        _ => "Accent",
    });

    public string Tech => _missing
        ? (_ru ? "нет в вашей версии игры — пропускается" : "not in your game version — skipped")
        : $"{Tweak.Key} = {_current}";

    public Visibility PendingVisible => _pending ? Visibility.Visible : Visibility.Collapsed;
    public string PendingText => _ru ? "⏳ Применится, когда вы закроете Rust" : "⏳ Will be applied when you close Rust";
}

public sealed class CheckVm
{
    public Check Check { get; }
    private readonly bool _ru;
    public CheckVm(Check c, bool ru) { Check = c; _ru = ru; }

    public string Title => _ru ? Check.TitleRu : Check.TitleEn;
    public string Detail => _ru ? Check.DetailRu : Check.DetailEn;

    public Brush Brush => (Brush)Application.Current.FindResource(Check.Severity switch
    {
        Severity.Ok => "Ok",
        Severity.Warning => "Warn",
        _ => "Info",
    });

    public Visibility FixVisible => Check.Fix == FixKind.None ? Visibility.Collapsed : Visibility.Visible;

    public string FixText => Check.Fix switch
    {
        FixKind.SetHighPerformancePlan => _ru ? "Включить" : "Switch",
        FixKind.SetGpuPreference => _ru ? "Исправить" : "Fix",
        _ => "",
    };
}

public sealed class AppVm : Notifier
{
    private bool _checked;
    public RunningApp Running { get; }
    private readonly bool _ru;

    public AppVm(RunningApp r, bool ru)
    {
        Running = r;
        _ru = ru;
        _checked = r.App.SuggestClose;
    }

    public bool IsChecked { get => _checked; set { _checked = value; Raise(); } }
    public string Name => Running.App.Name;
    public string Info => _ru
        ? $"{Running.ProcessCount} проц. · {Running.MemoryMb} МБ"
        : $"{Running.ProcessCount} proc. · {Running.MemoryMb} MB";
}

public sealed record BackupVm(BackupEntry Entry)
{
    public string Display => $"{Entry.Created:yyyy-MM-dd HH:mm:ss}    {Entry.Label}";
}
