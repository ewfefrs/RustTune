using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RustTune.Core;

namespace RustTune.App;

public partial class MainWindow : Window
{
    public const string FeedbackEmail = "bronlowfred@gmail.com";
    public const string SteamUrl = "https://steamcommunity.com/profiles/76561199578347302/";
    public const string SourceUrl = "https://github.com/ewfefrs/RustTune";

    private bool _ru = new[] { "ru", "uk", "be", "kk" }.Contains(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    private readonly Measurements _world = LoadMeasurements("world"), _fight = LoadMeasurements("fight");
    private readonly BackupService _backups = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly PcInfo _pc = SystemInspector.GetPcInfoSafe();
    private RustInstall? _rust;
    private string? _rustDirWithoutCfg;
    private CfgFile? _cfg;
    private Tuner? _tuner;
    private Binder? _binder;
    private Originals? _originals;
    private CancellationTokenSource? _waitCts;
    private DateTime _lastBackupUtc = DateTime.MinValue, _nextPendingTryUtc = DateTime.MinValue;
    private bool _rustRunning, _ready;
    private string _selected = "recommended", _shown = "";
    private (string Ru, string En) _status = ("", "");

    private static string Version => typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";

    public MainWindow()
    {
        InitializeComponent();
        FitToScreen();
        PageComfort.Toggled += OnComfortToggled;
        PageComfort.UndoAsked += () => Undo(comfort: true);
        _rustRunning = ProcessGuard.IsRustRunning();
        UseRust(SteamLocator.FindRust());
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        _ready = true;
        NavGraphics.IsChecked = true;
        SetTexts();
        Say("Щёлкните по строке, чтобы узнать, что она меняет. Переключатель справа включает настройку.",
            "Click a row to read what it changes. The switch on the right turns it on.");
        if (_tuner?.Journal.WasCorrupt == true)
            Say("Список прошлых изменений был повреждён и начат заново. Настройки игры не тронуты.",
                "The list of past changes was damaged and has been started over. Game settings were not touched.");
        ContentRendered += (_, _) => Compare.Sweep();
        StateChanged += (_, _) => FixMaximized();
        OnTick();
    }

    private string T(string ru, string en) => _ru ? ru : en;

    private void Say(string ru, string en)
    {
        _status = (ru, en);
        Status.Text = T(ru, en);
        Status.ToolTip = Status.Text;
    }

    private static Measurements LoadMeasurements(string name)
    {
        using var s = typeof(MainWindow).Assembly.GetManifestResourceStream($"measurements/{name}.json");
        if (s is null) return new Measurements();
        using var r = new StreamReader(s);
        return Measurements.Parse(r.ReadToEnd());
    }

    // ================================================================== window

    private void FitToScreen()
    {
        var wa = SystemParameters.WorkArea;
        Width = Math.Min(Width, wa.Width * 0.96);
        Height = Math.Min(Height, wa.Height * 0.95);
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);
    }

    /// <summary>A maximized window without the system frame sticks out past the screen by the border width.</summary>
    private void FixMaximized()
    {
        bool max = WindowState == WindowState.Maximized;
        Root.Margin = max ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = max ? "\uE923" : "\uE922";
    }

    private void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object s, RoutedEventArgs e) => Close();
    private void Lang_Click(object s, RoutedEventArgs e) { _ru = !_ru; _shown = ""; SetTexts(); }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        PageGraphics.Visibility = Show(NavGraphics);
        PageBinds.Visibility = Show(NavBinds);
        PageComfort.Visibility = Show(NavComfort);
        PageBench.Visibility = Show(NavBench);
        PagePc.Visibility = Show(NavPc);
        PageBackups.Visibility = Show(NavBackups);
        PageAbout.Visibility = Show(NavAbout);
        if (NavPc.IsChecked == true) { RefreshApps(); RefreshHigh(); _ = RefreshChecksAsync(); }
        if (NavBackups.IsChecked == true) { RefreshBackups(); _ = RefreshOriginalsAsync(); }
        if (NavBinds.IsChecked == true) PageBinds.Refresh(_ru);
        if (NavBench.IsChecked == true) PageBench.Refresh(_ru);
        static Visibility Show(RadioButton b) => b.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================================================================== texts

    private void SetTexts()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(_ru ? "ru-RU" : "en-US"); // 11,7 or 11.7
        LangButton.Content = T("EN", "RU");
        LangButton.ToolTip = T("Switch to English", "Переключить на русский");
        AutomationProperties.SetName(MinButton, T("Свернуть", "Minimize"));
        AutomationProperties.SetName(MaxButton, T("Развернуть", "Maximize"));
        AutomationProperties.SetName(CloseButton, T("Закрыть", "Close"));
        NavGraphics.Content = T("Графика", "Graphics");
        NavBinds.Content = T("Бинды", "Binds");
        NavComfort.Content = T("Удобство", "Comfort");
        NavBench.Content = T("Замер FPS", "Measure");
        NavPc.Content = T("Компьютер", "Computer");
        NavBackups.Content = T("Копии", "Backups");
        NavAbout.Content = T("О программе", "About");
        BrowseButton.Content = T("Указать папку Rust", "Choose Rust folder");
        UndoButton.Content = T("Вернуть как было", "Undo everything");

        PcTitle.Text = T("Проверка компьютера", "Computer check");
        PcText.Text = $"{ShortCpu(_pc.Cpu)}, {string.Join(", ", _pc.Gpus.Where(g => !SystemInspector.IsIntegrated(g)).DefaultIfEmpty(_pc.Gpus.FirstOrDefault() ?? "?"))}, {_pc.RamGb} {T("ГБ памяти", "GB of memory")}";
        HighTitle.Text = T("Высокий приоритет для Rust", "High priority for Rust");
        HighText.Text = T("Windows будет отдавать процессор сначала игре, потом остальным программам. Это параметр запуска -high в Steam, остальные ваши параметры сохранятся. Менять его можно только при закрытом Steam.",
                          "Windows gives the processor to the game first and to other programs after it. This is the -high launch option in Steam; your other options are kept. It can only be changed while Steam is closed.");
        AutomationProperties.SetName(HighSwitch, HighTitle.Text);
        AppsTitle.Text = T("Что работает в фоне", "Running in the background");
        AppsText.Text = T("Эти программы занимают память и процессор во время игры. Отмечены те, без которых обычно можно обойтись.",
                          "These programs use memory and processor time while you play. The ticked ones are usually safe to do without.");
        AppsEmpty.Text = T("Ничего лишнего не запущено.", "Nothing unnecessary is running.");
        AppsForce.Content = T("Завершать, если программа не закрывается сама", "End the program if it does not close by itself");
        AppsClose.Content = T("Закрыть отмеченные", "Close ticked");
        AppsRefresh.Content = T("Обновить список", "Refresh list");

        OriginalTitle.Text = T("Изначальные настройки", "Original settings");
        OriginalButton.Content = T("Вернуть отмеченное", "Put back ticked");
        BackupsTitle.Text = T("Копии по датам", "Copies by date");
        BackupsText.Text = T("Копия файла настроек или биндов перед каждым изменением, последние 40. Восстановление заменяет файл целиком.",
                             "A copy of the settings or binds file before every change, the last 40. Restoring replaces the whole file.");
        BackupsEmpty.Text = T("Копий пока нет: RustTune ещё ничего не менял.", "No backups yet: RustTune has not changed anything.");
        RestoreButton.Content = T("Восстановить", "Restore");
        FolderButton.Content = T("Открыть папку", "Open folder");

        AboutTitle.Text = T("О программе", "About");
        AboutText.Text = T("RustTune меняет значения в файлах настроек и биндов Rust. Это те же настройки, что доступны в консоли игры по F1. Память игры, её файлы и античит программа не трогает, в интернет не выходит, права администратора не просит.\n\n" +
                           "Если у вас что-то уже настроено сильнее, чем предлагает RustTune, он это не меняет. «Вернуть как было» возвращает только то, что поменял RustTune.",
                           "RustTune changes values in Rust's settings and bind files. These are the same settings you can reach in the game console with F1. It does not touch the game's memory, files or anti-cheat, does not go online and does not ask for administrator rights.\n\n" +
                           "If you already have something set further than RustTune suggests, it stays as it is. “Undo everything” puts back only what RustTune changed.");
        MethodTitle.Text = T("Откуда цифры", "Where the numbers come from");
        MethodText.Text = T($"Прирост готовых наборов измерен встроенным бенчмарком Rust (команда client.benchmark) и сравнён с пресетом игры «Высокий». «В мире» — среднее по 45 точкам в пяти биомах, по одному прогону на набор. Эталон снят в другом запуске игры, поэтому считайте цифры приблизительными. «В рейде» — бой у базы на сто человек, там одинаковые прогоны расходятся до 12 %.\n\n" +
                            $"Компьютер: {_world.Pc}, {_world.Resolution}. Сборка игры {_world.GameBuild}, {_world.Date}. У вас будет по-другому: проверьте на вкладке «Замер FPS».\n\n" +
                            "Видео сняты в сцене рейда с одной и той же камеры и ускорены вдвое. С них убран служебный текст бенчмарка. Бой каждый раз идёт немного иначе, поэтому взрывы слева и справа не совпадают.",
                            $"The presets were measured with Rust's built-in benchmark (client.benchmark) against the game's own High preset. “In the world” is the average of 45 spots in five biomes, one run per preset. The reference was recorded in a different game session, so treat the numbers as approximate. “Raid” is a hundred-player fight at a base, where identical runs differ by up to 12 %.\n\n" +
                            $"Computer: {_world.Pc}, {_world.Resolution}. Game build {_world.GameBuild}, {_world.Date}. Yours will differ: check on the Measure tab.\n\n" +
                            "The videos show the raid scene from one fixed camera at double speed. The benchmark's text was removed from them. The fight plays out a little differently each time, so explosions on the two sides do not match.");
        ContactTitle.Text = T("Связь", "Contact");
        ContactText.Text = T($"Нашли ошибку или настройку, которая перестала работать после обновления Rust? Напишите на {FeedbackEmail}. Если программа сообщала об ошибке, приложите файл {AppPaths.ErrorLog}.",
                             $"Found a bug, or a setting that stopped working after a Rust update? Write to {FeedbackEmail}. If the program reported an error, attach {AppPaths.ErrorLog}.");
        ThanksTitle.Text = T("Сказать спасибо", "Say thanks");
        ThanksText.Text = T("RustTune бесплатный, платить за него не нужно. Если хочется поблагодарить, оставить пожелание или что-нибудь подарить, вот профиль автора в Steam.",
                            "RustTune is free and there is nothing to pay for. If you would like to say thanks, leave a wish or send a gift, here is the author's Steam profile.");
        SteamButton.Content = T("Профиль в Steam", "Steam profile");
        MailButton.Content = T("Написать письмо", "Write an email");
        IssueButton.Content = T("Сообщить на GitHub", "Report on GitHub");
        SourceButton.Content = T("Исходный код", "Source code");
        VersionText.Text = T($"RustTune {Version}, лицензия MIT. Не связано с Facepunch Studios и Valve.", $"RustTune {Version}, MIT license. Not affiliated with Facepunch Studios or Valve.");

        Status.Text = T(_status.Ru, _status.En);
        PageBinds.Refresh(_ru);
        PageBench.Refresh(_ru);
        UpdateGameState();
        Rebuild();
        RefreshHigh();
        RefreshApps();
        RefreshBackups();
        _ = RefreshOriginalsAsync();
        _ = RefreshChecksAsync();
    }

    private static string ShortCpu(string s) => s.Replace(" with Radeon Graphics", "").Replace("(R)", "").Replace("(TM)", "").Replace(" CPU", "").Trim();

    private void UpdateGameState()
    {
        int queued = Queued;
        GameState.Text = _rustRunning
            ? queued > 0 ? T("Rust запущен, изменения ждут выхода", "Rust is running, changes are waiting") : T("Rust запущен", "Rust is running")
            : "";
    }

    // ================================================================== Rust config

    private void UseRust(RustInstall? rust)
    {
        _rust = rust;
        _tuner = null;
        _binder = null;
        _originals = null;
        _cfg = null;
        PageBinds.Connect(null, null, () => null, Say, Fail, () => { });
        PageBench.Connect(rust?.GameDir, FreshCfg, () => _tuner, Say);
        _rustDirWithoutCfg = rust is null ? SteamLocator.FindRustGameDir() : null;
        if (rust is null) return;
        // Before anything else: the snapshot must hold the state RustTune has not touched.
        try { _originals = Originals.LoadOrTake(rust.GameDir, _backups, new OutsideSettings(rust.GameDir, SteamConfig(), _backups)); }
        catch (Exception ex) { App.Log(ex); }
        LoadCfg();
        try
        {
            _tuner = new Tuner(rust.ClientCfg, _backups, ChangeJournal.Load(rust.ClientCfg));
            string keys = Path.Combine(rust.GameDir, "cfg", "keys.cfg");
            if (File.Exists(keys)) _binder = new Binder(keys, _backups, ChangeJournal.Load(keys));
        }
        catch (Exception ex) { App.Log(ex); }
        PageBinds.Connect(_binder, rust.GameDir, () => _cfg, Say, Fail, () => { UpdateGameState(); OnTick(); });
    }

    /// <summary>The settings as they are on disk now: the game may have saved its own changes since we last looked.</summary>
    private CfgFile? FreshCfg()
    {
        try { return _rust is null ? null : CfgFile.Load(_rust.ClientCfg); }
        catch (Exception ex) { App.Log(ex); return _cfg; }
    }

    private void LoadCfg()
    {
        _cfg = null;
        if (_rust is null) return;
        try { _cfg = CfgFile.Load(_rust.ClientCfg); }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>Changes waiting for Rust to close, graphics and binds together.</summary>
    private int Queued => (_tuner?.Journal.Pending.Count ?? 0) + (_binder?.Journal.Pending.Count ?? 0);

    private void OnTick()
    {
        _rustRunning = ProcessGuard.IsRustRunning();
        UpdateGameState();
        PageBench.Poll(_rustRunning); // before the queue: the result belongs to the settings the game ran with
        if (Queued > 0 && _waitCts is null)
        {
            if (_rustRunning) WaitForExit();
            else if (DateTime.UtcNow >= _nextPendingTryUtc) ApplyPending();
        }
    }

    // ================================================================== list

    private void Rebuild()
    {
        if (!_ready) return;
        var rows = new List<Row>();
        string sets = T("Готовые наборы", "Presets");
        bool ok = _tuner is not null && _cfg is not null;
        rows.Add(PresetRow(Preset.Recommended, sets, ok));
        rows.Add(PresetRow(Preset.Maximum, sets, ok));
        foreach (var cat in TweakCatalog.Categories)
            foreach (var t in TweakCatalog.All.Where(t => t.Category == cat.Key))
            {
                bool exists = ok && Tuner.Present(_cfg!, t).Count > 0;
                var row = new Row(exists && _tuner!.IsOn(_cfg!, t))
                {
                    Tweak = t, Group = cat.Value.Get(_ru), Title = t.Title.Get(_ru), Available = exists, GainPercent = _world.GainPercent(t.Id),
                    Note = exists && _tuner!.IsPending(t) ? T("после выхода из игры", "after you quit the game")
                         : ok && !exists ? T("нет в вашей версии Rust", "not in your version of Rust") : "",
                };
                row.Toggled += OnToggled;
                rows.Add(row);
            }

        double offset = Scroller()?.VerticalOffset ?? 0;
        var view = new ListCollectionView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Row.Group)));
        string keep = _selected;            // replacing the list must not move the selection
        List.ItemsSource = view;
        _selected = keep;
        List.SelectedItem = rows.FirstOrDefault(r => r.Id == _selected) ?? rows[0];
        if (offset > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Scroller()?.ScrollToVerticalOffset(offset));

        PageComfort.Refresh(_ru, _cfg, _tuner);
        int ours = ok ? _tuner!.UndoAllChanges(_cfg!).Count : 0, queued = _tuner?.Journal.Pending.Keys.Count(k => !ComfortCatalog.Owns(k)) ?? 0;
        Counter.Text = _cfg is null
            ? _rustDirWithoutCfg is not null ? T("Запустите Rust один раз: он ещё не создал файл настроек", "Start Rust once: it has not created its settings file yet") : T("Rust не найден", "Rust was not found")
            : T($"Включено {rows.Count(r => r.IsTweak && r.IsOn)} из {rows.Count(r => r.IsTweak && r.Available)}", $"{rows.Count(r => r.IsTweak && r.IsOn)} of {rows.Count(r => r.IsTweak && r.Available)} on");
        UndoButton.IsEnabled = ours + queued > 0;
        BrowseButton.Visibility = _rust is null ? Visibility.Visible : Visibility.Collapsed;

        ScrollViewer? Scroller() => VisualTreeHelper.GetChildrenCount(List) > 0 ? VisualTreeHelper.GetChild(List, 0) as ScrollViewer : null;
    }

    private Row PresetRow(Preset p, string group, bool ok) => new(false)
    {
        Preset = p, Group = group, Available = ok, ButtonText = T("Включить", "Turn on"),
        Title = PresetTitle(p),
        GainPercent = _world.GainPercent(p == Preset.Maximum ? "maximum" : "recommended"),
    };

    private string PresetTitle(Preset p) => p == Preset.Maximum ? T("Максимум FPS", "Maximum FPS") : T("Рекомендуемый", "Recommended");

    private void RebuildSoon() => Dispatcher.BeginInvoke(DispatcherPriority.Background, Rebuild);

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not Row row) return;
        _selected = row.Id;
        ShowDetails(row);
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not ListBoxItem || List.SelectedItem is not Row row || !row.Available) return;
        if (e.Key == Key.Space && row.IsTweak) { row.IsOn = !row.IsOn; e.Handled = true; }
        if (e.Key == Key.Enter && row.Preset is { } p) { ApplyPreset(p); e.Handled = true; }
    }

    // ================================================================== details

    private void ShowDetails(Row row)
    {
        if (_shown != row.Id)
        {
            _shown = row.Id;
            Compare.Show(row.Id, T("Было: «Высокие»", "Before: High"), T("Стало", "After"));
            DetailScroll.ScrollToTop();
        }
        bool clip = Clips.Has(row.Id);
        Compare.Visibility = clip ? Visibility.Visible : Visibility.Collapsed;
        ClipNote.Text = !clip ? T("Видео для этой настройки пока не снято.", "There is no video for this setting yet.") : T("Рейд из бенчмарка Rust, ускорено вдвое. Потяните линию, чтобы сравнить.", "Raid from Rust's benchmark, double speed. Drag the line to compare.");
        DetailTitle.Text = row.Title;

        if (row.Tweak is { } t)
        {
            DetailWhat.Text = t.What.Get(_ru);
            DetailNotice.Text = t.Notice.Get(_ru);
            Tech.Text = string.Join("\n", t.Settings.Select(Describe));
        }
        else
        {
            var set = TweakCatalog.All.Where(x => x.From <= row.Preset!.Value).ToList();
            DetailWhat.Text = row.Preset == Preset.Maximum
                ? T("Включает все настройки из списка. Для слабой видеокарты или если картинка вам не важна.", "Turns on everything in the list. For a weak graphics card, or if you do not care about looks.")
                : T("Включает то, что даёт FPS и почти не портит картинку. С него стоит начать.", "Turns on what gives FPS and hardly hurts the picture. Start with this one.");
            DetailNotice.Text = T($"Настроек в наборе: {set.Count} из {TweakCatalog.All.Count}. Любую потом можно выключить отдельно. То, что вы сами настроили сильнее, набор не трогает.",
                                  $"{set.Count} of {TweakCatalog.All.Count} settings. You can switch any of them off later. Anything you set further yourself is left alone.");
            Tech.Text = "";
        }
        ShowNumbers(row.Id);
    }

    private string Describe(Setting s)
    {
        if (_cfg is null || _tuner is null || !_cfg.Contains(s.Key)) return $"{s.Key} {s.On}";
        string now = _tuner.Effective(_cfg, s.Key)!;
        return s.IsOn(now) ? $"{s.Key} {now}" : $"{s.Key} {now} → {s.On}";
    }

    private void ShowNumbers(string id)
    {
        var list = new List<Number>();
        Brush good = (Brush)FindResource("Moss"), plain = (Brush)FindResource("Bone");
        if (_world.Runs.TryGetValue(id, out var w))
        {
            var r = _world.Reference;
            bool real = Math.Abs(_world.GainPercent(id)!.Value) >= Measurements.NoisePercent;
            list.Add(new(T("FPS в мире", "FPS in the world"), real ? $"{r.Fps:0} → {w.Fps:0}" : T("без разницы", "no difference"), real ? good : plain));
            list.Add(new(T("Кадр у видеокарты", "Graphics card per frame"), Ms(r.GpuMs, w.GpuMs), plain));
            list.Add(new(T("Кадр у процессора", "Processor per frame"), Ms(r.CpuMs, w.CpuMs), plain));
        }
        if (_fight.Runs.TryGetValue(id, out var f))
        {
            var r = _fight.Reference;
            double gain = (f.Fps / r.Fps - 1) * 100;
            list.Add(new(T("FPS в рейде на 100 человек", "FPS in a 100-player raid"), Math.Abs(gain) < 12 ? T("без разницы", "no difference") : $"{r.Fps:0.0} → {f.Fps:0.0}", plain));
        }
        Numbers.ItemsSource = list;
        NumbersNote.Text = list.Count == 0
            ? T("По отдельности прирост не измерен. Цифры есть у готовых наборов.", "Not measured on its own. The presets have numbers.")
            : id is "recommended" or "maximum"
                ? T($"Приблизительно, на {_world.Pc}. В большом бою всё упирается в процессор, и настройки графики почти не помогают.", $"Approximate, on {_world.Pc}. In a big fight the processor is the limit, and graphics settings hardly help.")
                : _world.Pc;

        string Ms(double a, double b) => Math.Abs(b / a - 1) * 100 < Measurements.NoisePercent ? T("без разницы", "no difference") : $"{a:0.0} → {b:0.0} {T("мс", "ms")}";
    }

    // ================================================================== applying

    private void OnToggled(Row row, bool on)
    {
        if (_tuner is null || _cfg is null) return;
        _selected = row.Id;
        Commit(_tuner.SwitchChanges(_cfg, row.Tweak!, on), "switch", replaceQueue: false,
            on ? $"Включено: {row.Tweak!.Title.Ru}." : $"Выключено: {row.Tweak!.Title.Ru}.",
            on ? $"On: {row.Tweak.Title.En}." : $"Off: {row.Tweak.Title.En}.");
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Row { Preset: { } p }) ApplyPreset(p);
    }

    private void ApplyPreset(Preset p)
    {
        if (_tuner is null || _rust is null) return;
        LoadCfg();
        if (_cfg is null) return;
        _selected = p == Preset.Maximum ? "maximum" : "recommended";
        var name = PresetTitle(p);
        Commit(_tuner.PresetChanges(_cfg, p), p == Preset.Maximum ? "preset-maximum" : "preset-recommended", replaceQueue: true,
            $"Набор «{name}» включён.", $"“{name}” is on.");
    }

    private void OnComfortToggled(Tweak t, bool on)
    {
        if (_tuner is null) return;
        LoadCfg();
        if (_cfg is null) return;
        Commit(_tuner.SwitchChanges(_cfg, t, on), "comfort", replaceQueue: false,
            on ? $"Включено: {t.Title.Ru}." : $"Выключено: {t.Title.Ru}.", on ? $"On: {t.Title.En}." : $"Off: {t.Title.En}.");
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo(comfort: false);

    private void Undo(bool comfort)
    {
        if (_tuner is null) return;
        LoadCfg();
        if (_cfg is null) return;
        Commit(_tuner.UndoAllChanges(_cfg, comfort), "undo-all", replaceQueue: true, comfort ? "Настройки удобства возвращены как были." : "Графика возвращена как была до RustTune.",
            comfort ? "Comfort settings are back to how they were." : "Graphics are back to how they were before RustTune.", comfort);
    }

    private void Commit(Dictionary<string, string> changes, string label, bool replaceQueue, string doneRu, string doneEn, bool comfort = false)
    {
        try
        {
            if (ProcessGuard.IsRustRunning())
            {
                _rustRunning = true;
                int n = _tuner!.Queue(_cfg!, changes, replaceQueue, comfort);
                if (n > 0) { Say("Rust запущен. Изменения применятся сами, когда вы выйдете из игры.", "Rust is running. The changes will apply by themselves when you quit the game."); WaitForExit(); }
                else Say("Отложенных изменений нет.", "No queued changes.");
            }
            else
            {
                if (replaceQueue && _tuner!.Journal.Pending.Count > 0) _tuner.Queue(_cfg!, new Dictionary<string, string>(), replace: true, comfort);
                var r = _tuner!.Apply(changes, label, DateTime.UtcNow - _lastBackupUtc > TimeSpan.FromMinutes(10));
                if (r.BackupPath is not null) _lastBackupUtc = DateTime.UtcNow;
                if (r.Changed > 0) Say(doneRu, doneEn);
                else Say("Уже так и настроено, менять нечего.", "Already set, nothing to change.");
            }
        }
        catch (Exception ex) { Fail(ex); }
        LoadCfg();
        UpdateGameState();
        RebuildSoon();
        RefreshBackups();
    }

    private async void WaitForExit()
    {
        if (_waitCts is not null || _tuner is null) return;
        var cts = _waitCts = new CancellationTokenSource();
        try
        {
            await ProcessGuard.WaitForRustExitAsync(cts.Token);
            _waitCts = null;
            _rustRunning = false;
            ApplyPending();
        }
        catch (OperationCanceledException) { }
        finally { cts.Dispose(); }
    }

    private void ApplyPending()
    {
        if (_tuner is null || Queued == 0) return;
        _nextPendingTryUtc = DateTime.UtcNow.AddSeconds(30);
        try
        {
            if (_tuner.Journal.Pending.Count > 0) _tuner.ApplyPending();
            if (_binder?.Journal.Pending.Count > 0) _binder.ApplyPending();
            _lastBackupUtc = DateTime.UtcNow;
            Say("Rust закрыт, отложенные изменения применены.", "Rust is closed, the queued changes have been applied.");
        }
        catch (Exception ex) { Fail(ex); }
        PageBinds.Refresh(_ru);
        LoadCfg();
        UpdateGameState();
        RebuildSoon();
        RefreshBackups();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = T("Папка Rust, где лежит RustClient.exe", "The Rust folder that contains RustClient.exe") };
        if (dlg.ShowDialog(this) != true) return;
        if (SteamLocator.FromGameDir(dlg.FolderName) is not { } found)
        {
            if (File.Exists(Path.Combine(dlg.FolderName, "RustClient.exe"))) Say("Rust ещё не создал файл настроек. Запустите игру один раз.", "Rust has not created its settings file yet. Start the game once.");
            else Say("В этой папке нет RustClient.exe.", "There is no RustClient.exe in that folder.");
            return;
        }
        _waitCts?.Cancel();
        _waitCts = null;
        UseRust(found);
        SetTexts();
        Say("Rust найден.", "Rust found.");
    }

    // ================================================================== computer page

    private string? SteamConfig() => SteamLocator.FindSteamDir() is { } s ? SteamLocator.FindLocalConfigs(s).FirstOrDefault() : null;

    private void RefreshHigh()
    {
        HighNow.Visibility = Visibility.Collapsed;
        try
        {
            string? vdf = SteamConfig();
            HighSwitch.IsEnabled = vdf is not null;
            HighSwitch.IsChecked = vdf is not null && LaunchOptions.HasHigh(LaunchOptions.ReadFile(vdf));
        }
        catch (Exception ex) { App.Log(ex); HighSwitch.IsEnabled = false; }
    }

    private void High_Click(object sender, RoutedEventArgs e)
    {
        bool want = HighSwitch.IsChecked == true;
        if (ProcessGuard.IsSteamRunning())
        {
            RefreshHigh();
            HighNow.Text = T("Steam сейчас открыт и затрёт изменение. Выйдите из него (значок в трее, «Выход») и переключите ещё раз.",
                             "Steam is open and would overwrite the change. Exit it (tray icon, Exit) and flip the switch again.");
            HighNow.Visibility = Visibility.Visible;
            return;
        }
        try
        {
            if (SteamConfig() is { } vdf) LaunchOptions.UpdateFile(vdf, o => LaunchOptions.WithHigh(o, want), _backups);
            if (want) Say("Высокий приоритет включён, подействует при следующем запуске Rust.", "High priority is on and takes effect the next time Rust starts.");
            else Say("Высокий приоритет выключен.", "High priority is off.");
        }
        catch (Exception ex) { Fail(ex); }
        RefreshHigh();
    }

    private async Task RefreshChecksAsync()
    {
        try
        {
            string? dir = _rust?.GameDir;
            var checks = await Task.Run(() => SystemInspector.RunChecks(dir));
            Checks.ItemsSource = checks.OrderByDescending(c => c.Severity).Select(c => new CheckRow(c, _ru)).ToList();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private async void Fix_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not CheckRow row) return;
        try
        {
            if (row.Check.Fix == FixKind.SetHighPerformancePlan)
            {
                if (!Ask.Confirm(this, T("Включить «Высокую производительность»?", "Switch to High performance?"),
                        T("Процессор перестанет снижать частоту. Компьютер будет потреблять больше, ноутбук быстрее разрядится. Вернуть прежний план можно в параметрах питания Windows.",
                          "The processor stops lowering its clock. The computer uses more power and a laptop drains faster. You can switch back in Windows power settings."),
                        T("Включить", "Switch"), T("Отмена", "Cancel"))) return;
                SystemInspector.SetHighPerformancePlan();
                Say("План питания переключён.", "Power plan switched.");
            }
            else if (row.Check.Fix == FixKind.SetGpuPreference && _rust is not null)
            {
                SystemInspector.SetHighPerfGpuPreference(Path.Combine(_rust.GameDir, "RustClient.exe"));
                Say("Готово. Со следующего запуска Windows выберет для Rust мощную видеокарту.", "Done. Windows will use the fast graphics card for Rust from the next start.");
            }
        }
        catch (Exception ex) { Fail(ex); }
        await RefreshChecksAsync();
    }

    private void RefreshApps()
    {
        if (!_ready) return;
        try
        {
            var rows = BackgroundApps.FindRunning().Select(r => new AppRow(r, _ru)).ToList();
            Apps.ItemsSource = rows;
            AppsEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            AppsActions.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private void AppsRefresh_Click(object sender, RoutedEventArgs e) => RefreshApps();

    private async void AppsClose_Click(object sender, RoutedEventArgs e)
    {
        var chosen = (Apps.ItemsSource as IEnumerable<AppRow>)?.Where(a => a.IsChecked).ToList() ?? [];
        if (chosen.Count == 0) { Say("Ничего не отмечено.", "Nothing is ticked."); return; }
        if (!Ask.Confirm(this, T("Закрыть программы?", "Close these programs?"),
                string.Join(", ", chosen.Select(c => c.Name)) + ".\n\n" + T("Несохранённое в них может пропасть.", "Unsaved work in them may be lost."),
                T("Закрыть", "Close them"), T("Отмена", "Cancel"))) return;

        AppsClose.IsEnabled = false;
        int left = 0;
        try { foreach (var c in chosen) left += await BackgroundApps.CloseAsync(c.Running.App, AppsForce.IsChecked == true); }
        catch (Exception ex) { Fail(ex); }
        AppsClose.IsEnabled = true;
        RefreshApps();
        if (left == 0) Say("Программы закрыты.", "The programs are closed.");
        else Say("Часть программ осталась: они сидят в трее и не закрываются по просьбе. Поставьте галочку «Завершать» и повторите.",
                 "Some programs are still there: they sit in the tray and ignore the request. Tick “End the program” and try again.");
    }

    // ================================================================== backups page

    private void RefreshBackups()
    {
        if (!_ready) return;
        try
        {
            var rows = new[] { "client.cfg", "keys.cfg", "favorites.cfg" }.SelectMany(n => _backups.List(n)).Where(b => _originals is null || b.Label != "original").OrderByDescending(b => b.Created).Select(b => new BackupRow(b, _ru)).ToList();
            BackupList.ItemsSource = rows;
            BackupsEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            RestoreButton.IsEnabled = false;
            BackupActions.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // ================================================================== original settings

    private async Task RefreshOriginalsAsync()
    {
        if (!_ready || PageBackups.Visibility != Visibility.Visible) return;
        var o = _originals;
        try
        {
            var rows = o is null ? [] : (await Task.Run(o.Compare)).Select(p => new OriginalRow(p, _ru)).ToList();
            OriginalList.ItemsSource = rows;
            OriginalText.Text = o is null
                ? T("Снимка пока нет: сначала нужно найти Rust.", "No snapshot yet: Rust has to be found first.")
                : T("Самое раннее, что RustTune знает о каждой настройке, которую умеет менять. Запоминается один раз и больше не перезаписывается.",
                    "The earliest state RustTune knows of everything it is able to change. Saved once and never overwritten.");
            Original_Checked(this, new RoutedEventArgs());
        }
        catch (Exception ex) { Fail(ex); }
    }

    private List<OriginalRow> ChosenOriginals() => (OriginalList.ItemsSource as IEnumerable<OriginalRow>)?.Where(r => r.Changed && r.IsChecked).ToList() ?? [];

    private void Original_Checked(object sender, RoutedEventArgs e)
    {
        var chosen = ChosenOriginals();
        bool steam = chosen.Any(r => r.Part.Kind == OriginalKind.LaunchOptions) && ProcessGuard.IsSteamRunning();
        OriginalNote.Text = _originals is not null && chosen.Count == 0 && (OriginalList.ItemsSource as List<OriginalRow>)?.All(r => r.Same) == true ? T("Сейчас всё как было изначально.", "Everything is as it was originally.")
            : chosen.Count > 0 && _rustRunning ? T("Сначала выйдите из Rust: при закрытии он перезапишет файлы.", "Quit Rust first: it overwrites the files when it closes.")
            : steam ? T("Steam открыт и затрёт параметры запуска. Выйдите из него или снимите эту галочку.", "Steam is open and would overwrite the launch options. Exit it or untick that line.") : "";
        OriginalNote.Visibility = OriginalNote.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        OriginalNote.Foreground = (Brush)FindResource(chosen.Count == 0 ? "Ash" : "Amber");
        OriginalButton.IsEnabled = chosen.Count > 0;
    }

    private void OriginalDetails_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is OriginalRow r) r.IsOpen = !r.IsOpen;
    }

    private void Original_Click(object sender, RoutedEventArgs e)
    {
        var chosen = ChosenOriginals();
        if (_originals is null || chosen.Count == 0) return;
        _rustRunning = ProcessGuard.IsRustRunning();
        Original_Checked(sender, e);
        if (_rustRunning || (chosen.Any(r => r.Part.Kind == OriginalKind.LaunchOptions) && ProcessGuard.IsSteamRunning())) return; // the note says why
        if (!Ask.Confirm(this, T("Вернуть изначальные настройки?", "Go back to the original settings?"),
                string.Join(", ", chosen.Select(c => c.Title)) + ".\n\n" + T("Файлы вернутся целиком, вместе с тем, что вы с тех пор меняли в самой игре. Нынешние сохранятся в копиях справа.",
                    "Files come back whole, including anything you changed in the game since then. Today's files are kept in the copies on the right."),
                T("Вернуть", "Put back"), T("Отмена", "Cancel"))) return;
        RestoreOriginals(chosen.Select(c => c.Part).ToList());
    }

    internal void RestoreOriginals(IReadOnlyList<OriginalPart> parts)
    {
        try
        {
            foreach (var p in parts)
            {
                _originals!.Restore(p);
                if (p.Kind == OriginalKind.Graphics) _tuner?.ClearQueue();
                if (p.Kind == OriginalKind.Binds && _binder is not null) { _binder.Journal.Pending.Clear(); _binder.Journal.Save(); }
            }
            Say("Изначальные настройки возвращены.", "The original settings are back.");
        }
        catch (Exception ex) { Fail(ex); }
        LoadCfg();
        UpdateGameState();
        Rebuild();
        PageBinds.Refresh(_ru);
        RefreshHigh();
        RefreshBackups();
        _ = RefreshOriginalsAsync();
    }

    private void Backup_SelectionChanged(object sender, SelectionChangedEventArgs e) => RestoreButton.IsEnabled = BackupList.SelectedItem is not null && _rust is not null;

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (BackupList.SelectedItem is not BackupRow row || _rust is null) return;
        if (ProcessGuard.IsRustRunning()) { Say("Сначала выйдите из Rust: при закрытии он перезапишет файл.", "Quit Rust first: it overwrites the file when it closes."); return; }
        if (!Ask.Confirm(this, T("Восстановить копию?", "Restore this copy?"),
                T($"Вернётся файл от {row.When}. Нынешний тоже сохранится в копиях.", $"The file from {row.When} comes back. The current one is saved as a copy too."),
                T("Восстановить", "Restore"), T("Отмена", "Cancel"))) return;
        try
        {
            bool binds = row.Entry.OriginalName.Equals("keys.cfg", StringComparison.OrdinalIgnoreCase);
            bool game = row.Entry.OriginalName.Equals("client.cfg", StringComparison.OrdinalIgnoreCase);
            _backups.Restore(row.Entry, game ? _rust.ClientCfg : Path.Combine(_rust.GameDir, "cfg", row.Entry.OriginalName));
            if (binds) { if (_binder is not null) { _binder.Journal.Pending.Clear(); _binder.Journal.Save(); } }
            else if (game) _tuner?.ClearQueue();
            Say("Копия восстановлена.", "The copy is restored.");
        }
        catch (Exception ex) { Fail(ex); }
        LoadCfg();
        Rebuild();
        RefreshBackups();
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(_backups.Root); Open(_backups.Root); }
        catch (Exception ex) { Fail(ex); }
    }

    // ================================================================== contact

    private static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    private void Mail_Click(object sender, RoutedEventArgs e)
    {
        try { Open($"mailto:{FeedbackEmail}?subject={Uri.EscapeDataString("RustTune " + Version)}"); }
        catch
        {
            try { Clipboard.SetText(FeedbackEmail); } catch { /* clipboard busy */ }
            Say($"Почтовая программа не настроена. Адрес {FeedbackEmail} скопирован.", $"No mail program is set up. {FeedbackEmail} was copied.");
        }
    }

    private void Steam_Click(object sender, RoutedEventArgs e) { try { Open(SteamUrl); } catch (Exception ex) { Fail(ex); } }

    private void Issue_Click(object sender, RoutedEventArgs e) { try { Open(SourceUrl + "/issues"); } catch (Exception ex) { Fail(ex); } }
    private void Source_Click(object sender, RoutedEventArgs e) { try { Open(SourceUrl); } catch (Exception ex) { Fail(ex); } }

    // ================================================================== errors, closing

    private void Fail(Exception ex)
    {
        App.Log(ex);
        var (ru, en) = ex switch
        {
            UnauthorizedAccessException => ("Windows не дала записать файл. Проверьте, не блокирует ли RustTune антивирус.", "Windows did not allow writing the file. Check whether antivirus is blocking RustTune."),
            FileNotFoundException or DirectoryNotFoundException => ("Файл настроек пропал. Rust удалили или перенесли?", "The settings file is gone. Was Rust moved or removed?"),
            InvalidDataException => ("Файл в неожиданном формате. RustTune не стал его менять, чтобы не испортить.", "The file has an unexpected format. RustTune left it alone so as not to damage it."),
            IOException => ("Файл занят другой программой. Попробуйте через несколько секунд.", "The file is in use by another program. Try again in a few seconds."),
            _ => ("Не получилось: " + ex.Message, "That did not work: " + ex.Message),
        };
        Say(ru, en);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_rustRunning && Queued > 0 &&
            !Ask.Confirm(this, T("Закрыть RustTune?", "Close RustTune?"),
                T("Изменения ждут, пока вы выйдете из Rust. Если закрыть RustTune сейчас, они применятся при следующем его запуске.",
                  "Your changes are waiting for you to quit Rust. If you close RustTune now, they apply the next time you open it."),
                T("Закрыть", "Close"), T("Оставить открытым", "Keep open")))
            e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _waitCts?.Cancel();
        base.OnClosed(e);
    }
}
