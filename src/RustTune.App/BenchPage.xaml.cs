using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RustTune.Core;

namespace RustTune.App;

/// <summary>Measures FPS with Rust's own benchmark: the player starts it, the result is read from the game's log.</summary>
public partial class BenchPage : UserControl
{
    /// <summary>Two identical runs differ by about this much, so a smaller difference proves nothing.</summary>
    private const double Doubt = 5;

    private sealed record Step(string Number, string Text, string Command = "", string CopyText = "") { public bool HasCommand => Command != ""; }
    private sealed record Line(BenchRun Run, string Settings, string When, string Fps, string Diff, Brush Brush, string RemoveText);

    private readonly BenchHistory _history = BenchHistory.Load();
    private BenchLog? _log;
    private Func<CfgFile?> _cfg = () => null;
    private Func<Tuner?> _tuner = () => null;
    private Action<string, string> _say = (_, _) => { };
    private DateTime? _base;
    private bool _ru = true, _rustRunning, _busy;

    public BenchPage() => InitializeComponent();

    private string T(string ru, string en) => _ru ? ru : en;

    public void Connect(string? gameDir, Func<CfgFile?> cfg, Func<Tuner?> tuner, Action<string, string> say)
    {
        (_cfg, _tuner, _say) = (cfg, tuner, say);
        _log = gameDir is null ? null : new BenchLog(Path.Combine(gameDir, "output_log.txt"));
    }

    /// <summary>Called every couple of seconds; cheap when the log has not grown.</summary>
    public void Poll(bool rustRunning)
    {
        if (_log is null) return;
        bool before = Measuring;
        _rustRunning = rustRunning;
        List<(DateTime StartedUtc, double FrameMs)> done;
        try { done = _log.Poll(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // the game is busy with it, next time
        BenchRun? added = null;
        foreach (var (at, ms) in done)
        {
            var (preset, on, total) = Current();
            var run = new BenchRun(at, ms, preset, on, total);
            if (_history.Add(run)) added = run;
        }
        if (added is not null) _say($"Замер готов: {added.Fps:0} FPS.", $"Measured: {added.Fps:0} FPS.");
        if (added is not null || before != Measuring) Refresh(_ru);
    }

    private bool Measuring => _rustRunning && _log?.RunningSinceUtc is { } t && DateTime.UtcNow - t < TimeSpan.FromMinutes(20);

    /// <summary>What is in the settings file now. While Rust runs, changes are queued, so this is what the run used.</summary>
    private (string Preset, int On, int Total) Current()
    {
        if (_cfg() is not { } cfg) return ("", 0, 0);
        var have = TweakCatalog.All.Where(t => Tuner.Present(cfg, t).Count > 0)
            .Select(t => (t.From, On: Tuner.Present(cfg, t).All(s => cfg.TryGet(s.Key, out var v) && s.IsOn(v)))).ToList();
        string preset = have.Count == 0 ? "" : have.All(x => x.On) ? "maximum" : have.All(x => x.On == (x.From == Preset.Recommended)) ? "recommended" : "";
        return (preset, have.Count(x => x.On), have.Count);
    }

    public void Refresh(bool ru)
    {
        _ru = ru;
        Title.Text = T("Замер FPS", "Measure FPS");
        Intro.Text = T("Покажет, что настройки дали именно на вашем компьютере. Считает сам Rust своим встроенным тестом: камера показывает 45 мест на карте, это около 7 минут.",
                       "Shows what the settings gave on your own computer. Rust does the measuring with its built-in test: the camera visits 45 spots on the map in about 7 minutes.");
        Steps.ItemsSource = new Step[]
        {
            new("1", T("Запустите Rust и дождитесь главного меню. На сервер не заходите.", "Start Rust and wait for the main menu. Do not join a server.")),
            new("2", T("Нажмите F1, вставьте команду (Ctrl+V) и нажмите Enter.", "Press F1, paste the command (Ctrl+V) and press Enter."), BenchLog.Command, T("Скопировать", "Copy")),
            new("3", T("Около 7 минут не трогайте компьютер и ничего на нём не запускайте. Результат сам появится справа.", "Leave the computer alone for about 7 minutes. The result appears on the right by itself.")),
            new("4", T("Выйдите из Rust, включите настройки на вкладке «Графика» и замерьте ещё раз.", "Quit Rust, turn on settings on the Graphics tab and measure again.")),
        };
        Limit.Text = LimitNote();
        Limit.Visibility = Limit.Text == "" ? Visibility.Collapsed : Visibility.Visible;

        var runs = _history.Runs;
        ResultsTitle.Text = T("Результаты", "Results");
        State.Text = Measuring ? T($"Идёт замер, начат в {_log!.RunningSinceUtc!.Value.ToLocalTime():HH:mm}.", $"Measuring, started at {_log!.RunningSinceUtc!.Value.ToLocalTime():HH:mm}.")
            : runs.Count == 0 ? T("Замеров пока нет. Начните с одного до изменений, чтобы было с чем сравнивать.", "Nothing measured yet. Start with one run before changing anything, so you have something to compare with.") : "";
        State.Visibility = State.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        var show = runs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Result.Visibility = Verdict.Visibility = Runs.Visibility = ListNote.Visibility = show;
        if (runs.Count == 0) { Runs.ItemsSource = null; return; }

        var from = runs.FirstOrDefault(r => r.StartedUtc == _base) ?? runs[0];
        var last = runs[^1];
        Brush good = (Brush)FindResource("Moss"), bad = (Brush)FindResource("Amber"), quiet = (Brush)FindResource("Ash");
        Big.Text = $"{last.Fps:0} FPS";
        double d = last.PercentVersus(from);
        Diff.Text = last == from ? "" : Percent(d);
        Diff.Foreground = Shade(d);
        Verdict.Text = last == from
            ? runs.Count == 1 ? T("Это точка отсчёта. Включите настройки и замерьте ещё раз.", "This is your starting point. Turn on settings and measure again.")
                              : T("Последний замер выбран точкой отсчёта.", "The latest run is chosen as the starting point.")
            : Math.Abs(d) < Doubt ? T($"Последний замер против {from.Fps:0} FPS. Разница меньше {Doubt:0} % бывает и у одинаковых замеров, так что пользы не видно.", $"Latest run against {from.Fps:0} FPS. Identical runs can differ by up to {Doubt:0} % too, so this shows no real gain.")
            : d > 0 ? T($"Последний замер против {from.Fps:0} FPS. Стало быстрее.", $"Latest run against {from.Fps:0} FPS. It got faster.")
                    : T($"Последний замер против {from.Fps:0} FPS. Стало медленнее: проверьте, не работало ли что-то в фоне.", $"Latest run against {from.Fps:0} FPS. It got slower: check whether something was running in the background.");
        ListNote.Text = T("Щёлкните по замеру, чтобы сравнивать с ним.", "Click a run to compare with it.");

        _busy = true;
        Runs.ItemsSource = runs.Reverse().Select(r => new Line(r, SettingsOf(r), r.StartedUtc.ToLocalTime().ToString("g"), $"{r.Fps:0}",
            r == from ? T("точка отсчёта", "start") : Percent(r.PercentVersus(from)), r == from ? quiet : Shade(r.PercentVersus(from)), T("убрать", "remove"))).ToList();
        Runs.SelectedItem = Runs.Items.Cast<Line>().First(l => l.Run == from);
        _busy = false;

        Brush Shade(double p) => Math.Abs(p) < Doubt ? quiet : p > 0 ? good : bad;
        static string Percent(double p) => $"{(p < 0 ? "−" : "+")}{Math.Abs(p):0} %";
    }

    private string SettingsOf(BenchRun r) => r.Preset switch
    {
        "recommended" => T("Рекомендуемый набор", "Recommended preset"),
        "maximum" => T("Максимум FPS", "Maximum FPS"),
        _ => r.Total == 0 ? T("Настройки неизвестны", "Settings unknown") : r.On == 0 ? T("Настройки RustTune выключены", "RustTune settings off") : T($"Включено настроек: {r.On} из {r.Total}", $"{r.On} of {r.Total} settings on"),
    };

    /// <summary>A frame limit hides the gain: the result would simply be the limit.</summary>
    private string LimitNote()
    {
        if (_cfg() is not { } cfg) return "";
        if (cfg.TryGet("graphics.vsyncmode", out var v) && Values.Number(v, out var mode) && mode > 0)
            return T("В игре включена вертикальная синхронизация. На время замеров выключите её, иначе FPS упрётся в частоту монитора.", "V-Sync is on in the game. Turn it off while measuring, or the FPS stops at your monitor's refresh rate.");
        if (cfg.TryGet("fps.limit", out var l) && Values.Number(l, out var limit) && limit is > 0 and < 200)
            return T($"В игре стоит ограничение {limit:0} FPS, выше замер не покажет. На время замеров уберите его в настройках игры.", $"The game is limited to {limit:0} FPS, so the result cannot go higher. Remove the limit in the game's options while measuring.");
        if (_tuner() is { } t && t.Effective(cfg, "fps.limitinmenu") is { } m && Values.Same(m, "True"))
            return T("Включено ограничение FPS в главном меню. Оно может занизить замер, на время выключите его на вкладке «Удобство».", "The main menu FPS limit is on. It may lower the result, so turn it off on the Comfort tab while measuring.");
        return "";
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(BenchLog.Command); _say("Команда скопирована. Вставьте её в консоль Rust (F1).", "Command copied. Paste it into the Rust console (F1)."); }
        catch { _say("Буфер обмена занят другой программой. Нажмите ещё раз.", "The clipboard is in use by another program. Try again."); }
    }

    private void Runs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || Runs.SelectedItem is not Line l) return;
        _base = l.Run.StartedUtc;
        Refresh(_ru);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Line l }) return;
        try { _history.Remove(l.Run); } catch (Exception ex) { App.Log(ex); }
        Refresh(_ru);
    }
}
