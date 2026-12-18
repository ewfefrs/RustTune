using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;
using RustTune.Core;

namespace RustTune.App;

public partial class MainWindow : Window
{
    private bool _ru = new[] { "ru", "uk", "be", "kk" }.Contains(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
    private RustInstall? _rust;
    private string? _rustDirWithoutCfg;
    private CfgFile? _cfg;
    private Tuner? _tuner;
    private PcInfo _pc;
    private readonly BackupService _backups = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private CancellationTokenSource? _waitCts;
    private DateTime _lastBackupUtc = DateTime.MinValue;
    private DateTime _nextPendingTryUtc = DateTime.MinValue;
    private bool _rustRunning;
    private bool _ready;
    private (string En, string Ru) _status = ("", "");

    public MainWindow()
    {
        InitializeComponent();
        FitToScreen();
        VersionText.Text = "v" + (typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

        _pc = SystemInspector.GetPcInfoSafe();
        _rustRunning = ProcessGuard.IsRustRunning();
        UseRust(SteamLocator.FindRust());

        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        _ready = true;

        ApplyTexts();
        if (_tuner?.Journal.WasCorrupt == true)
            SetStatus("RustTune's change list was damaged and has been reset. Your game settings were not touched.",
                      "Список изменений RustTune был повреждён и сброшен. Настройки игры не тронуты.");
        else
            SetStatus("Ready. Nothing is changed until you flip a switch.", "Готово. Ничего не меняется, пока вы не включите переключатель.");
        OnTick(); // picks up changes queued in a previous session
    }

    private string L(string en, string ru) => _ru ? ru : en;

    private void SetStatus(string en, string ru)
    {
        _status = (en, ru);
        StatusText.Text = L(en, ru);
    }

    /// <summary>Keeps the window inside small/laptop screens.</summary>
    private void FitToScreen()
    {
        var wa = SystemParameters.WorkArea;
        Width = Math.Min(Width, wa.Width * 0.96);
        Height = Math.Min(Height, wa.Height * 0.94);
        MinWidth = Math.Min(MinWidth, Width);
        MinHeight = Math.Min(MinHeight, Height);
    }

    private void UseRust(RustInstall? rust)
    {
        _rust = rust;
        _tuner = null;
        _cfg = null;
        _rustDirWithoutCfg = rust is null ? SteamLocator.FindRustGameDir() : null;
        if (rust is null) return;
        LoadCfg();
        try { _tuner = new Tuner(rust.ClientCfg, _backups, ChangeJournal.Load(rust.ClientCfg), _pc.RamGb); }
        catch (Exception ex) { App.Log(ex); }
    }

    // ================================================================== periodic work

    private void OnTick()
    {
        _rustRunning = ProcessGuard.IsRustRunning();
        UpdateGameChip();
        UpdateBanner();

        // Queued changes (from now or from a previous session): wait for the game, or apply.
        if (_tuner is { } t && t.Journal.Pending.Count > 0 && _waitCts is null)
        {
            if (_rustRunning) EnsureWaiter();
            else if (DateTime.UtcNow >= _nextPendingTryUtc) TryApplyPending();
        }
    }

    // ================================================================== texts

    private void ApplyTexts()
    {
        LangButton.Content = _ru ? "English" : "Русский";
        BrowseButton.Content = L("Rust folder…", "Папка Rust…");

        TabOpt.Header = L("⚡  Optimization", "⚡  Оптимизация");
        TabLaunch.Header = L("🚀  Game priority", "🚀  Приоритет игры");
        TabSystem.Header = L("🖥  PC check", "🖥  Проверка ПК");
        TabApps.Header = L("🧹  Background apps", "🧹  Фоновые программы");
        TabBackups.Header = L("🗂  Backups", "🗂  Бэкапы");
        TabAbout.Header = L("ℹ  About", "ℹ  О программе");

        OptTitle.Text = L("Make Rust faster", "Ускорьте Rust");
        OptIntro.Text = L(
            "Flip a switch and it works: RustTune changes the game's settings for you. Every card says what it does, why it helps and what you will notice. RustTune never makes a setting you chose yourself worse, a backup is made automatically, and “Undo everything” puts back exactly what RustTune changed. If Rust is running, changes are applied the moment you close it.",
            "Включили переключатель — и оно работает: RustTune сам меняет настройки игры. На каждой карточке написано, что это, зачем нужно и что вы заметите. RustTune никогда не ухудшает настройку, которую вы выставили сами, бэкап делается автоматически, а «Вернуть как было» возвращает ровно то, что менял RustTune. Если Rust запущен, изменения применятся сразу после того, как вы его закроете.");
        PresetSafe.Content = L("Safe", "Безопасно");
        PresetBalanced.Content = L("★  Recommended — one click", "★  Рекомендуем — в один клик");
        PresetMax.Content = L("Maximum FPS", "Максимум FPS");
        RevertAll.Content = L("Undo everything", "Вернуть как было");

        Grp1Title.Text = L("No loss of picture quality", "Без потери качества картинки");
        Grp1Desc.Text = L("Remove pure overhead. You will not notice anything except smoother FPS. Safe to turn on.",
                          "Убирают лишнюю работу. Вы ничего не заметите, кроме более ровного FPS. Включайте смело.");
        Grp2Title.Text = L("Small trade-offs for more FPS", "Небольшие уступки картинке ради FPS");
        Grp2Desc.Text = L("Slightly simpler trees and distant details. A good trade, and part of the recommended set.",
                          "Чуть проще деревья и детали вдали. Хороший обмен, входит в рекомендуемый набор.");
        Grp3Title.Text = L("Maximum FPS (the picture gets visibly simpler)", "Максимум FPS (картинка заметно проще)");
        Grp3Desc.Text = L("For when FPS matters more than looks, e.g. competitive play or a weak PC.",
                          "Когда FPS важнее красоты: например, в соревновательной игре или на слабом ПК.");

        LaunchTitle.Text = L("Game priority", "Приоритет игры");
        LaunchIntro.Text = L("Windows shares the processor between all programs. This tells it to give Rust the biggest share.",
                             "Windows делит процессор между всеми программами. Здесь вы говорите ему отдавать Rust самую большую долю.");
        LaunchCardTitle.Text = L("Give Rust high priority", "Дать Rust высокий приоритет");
        LaunchCardText.Text = L("Rust gets the processor first, so Discord, browsers and other programs slow it down less. Done through Steam's launch option “-high”; your other launch options are kept. Takes effect at the next game start.",
                                "Rust получает процессор в первую очередь, и Discord, браузеры и другие программы меньше его тормозят. Делается через параметр запуска Steam «-high»; остальные ваши параметры сохраняются. Сработает при следующем запуске игры.");
        AutomationProperties.SetName(LaunchSwitch, LaunchCardTitle.Text);
        LaunchCurrentLabel.Text = L("Launch options currently set in Steam:", "Сейчас в параметрах запуска Steam:");
        LaunchNote.Text = L("Steam has to be fully closed (tray icon → Exit) while this is written; RustTune will tell you if it isn't. A backup of Steam's config is made first. Prefer to do it yourself? Steam → Rust → Properties → Launch options → type -high.",
                            "Для записи Steam нужно полностью закрыть (значок в трее → Выход); если он открыт, RustTune подскажет. Перед записью делается бэкап конфига Steam. Хотите сами? Steam → Rust → Свойства → Параметры запуска → впишите -high.");

        SysTitle.Text = L("PC check", "Проверка ПК");
        SysIntro.Text = L("Green is fine, yellow can be improved, blue is a tip. Where a fix is safe and quick, there is a button.",
                          "Зелёное — всё хорошо, жёлтое можно улучшить, синее — совет. Если исправление безопасно и быстро, рядом есть кнопка.");
        BoostButton.Content = L("Boost the running Rust right now", "Ускорить запущенный Rust прямо сейчас");
        SysRefresh.Content = L("Check again", "Проверить заново");

        AppsTitle.Text = L("Background apps", "Фоновые программы");
        AppsIntro.Text = L("Some programs quietly eat processor, memory or video-encoder power while you play. Ticked ones are the usual troublemakers; nothing closes until you press the button. Steam, Rust and anti-cheat are never touched.",
                           "Некоторые программы тихо съедают процессор, память или видеокодер, пока вы играете. Отмечены самые частые виновники; пока вы не нажмёте кнопку, ничего не закроется. Steam, Rust и античит не затрагиваются.");
        AppsClose.Content = L("Close ticked programs", "Закрыть отмеченные");
        AppsRefresh.Content = L("Refresh", "Обновить");
        AppsForce.Content = L("Force close if a program does not respond (tray apps usually need this)",
                              "Принудительно, если программа не отвечает (программам в трее обычно нужно)");

        BackupsTitle.Text = L("Backups", "Бэкапы");
        BackupsIntro.Text = L("Before any change RustTune saves a copy of your settings here (the newest 40 are kept). Restoring replaces the whole file, so Rust must be closed. “original” is your very first, untouched client.cfg.",
                              "Перед любым изменением RustTune сохраняет здесь копию настроек (хранятся 40 последних). Восстановление заменяет весь файл, поэтому Rust должен быть закрыт. «original» — самый первый, нетронутый client.cfg.");
        RestoreButton.Content = L("Restore selected", "Восстановить выбранный");
        OpenBackups.Content = L("Open backup folder", "Открыть папку бэкапов");

        AboutTitle.Text = L("About RustTune", "О RustTune");
        AboutText.Text = L(
            "RustTune is free and open-source (MIT license).\n\n" +
            "What it does\n" +
            "• Changes values of settings that already exist in Rust's config file.\n" +
            "• Optionally adds “-high” to Rust's launch options in Steam.\n" +
            "• Only when you click: switches the Windows power plan, tells Windows to use your fast graphics card for Rust, closes programs you ticked, raises Rust's priority.\n\n" +
            "What it never does\n" +
            "• No telemetry, no internet access of its own, no auto-updates, no downloads, no administrator rights (the feedback buttons below just open your email app or browser).\n" +
            "• Does not touch the game's memory, anti-cheat or game files. It is not a cheat.\n" +
            "• Never makes a setting you chose yourself worse, and never changes anything without a backup.\n\n" +
            "Honest expectations\n" +
            "Rust is limited mostly by the processor and memory speed. These switches remove avoidable work; they cannot turn a weak processor into a strong one. Results depend on your PC, the server and base size. To measure, open the in-game console (F1), type perf 1 and compare FPS before and after.\n\n" +
            "If something goes wrong, details are written to: " + AppPaths.ErrorLog,
            "RustTune бесплатна и с открытым кодом (лицензия MIT).\n\n" +
            "Что делает\n" +
            "• Меняет значения настроек, которые уже есть в конфиге Rust.\n" +
            "• По желанию добавляет «-high» в параметры запуска Rust в Steam.\n" +
            "• Только по вашему клику: переключает план питания Windows, указывает Windows использовать мощную видеокарту для Rust, закрывает отмеченные программы, повышает приоритет Rust.\n\n" +
            "Чего никогда не делает\n" +
            "• Никакой телеметрии, своего доступа в интернет, автообновлений, скачиваний и прав администратора (кнопки отзыва ниже просто открывают вашу почту или браузер).\n" +
            "• Не трогает память игры, античит и файлы игры. Это не чит.\n" +
            "• Никогда не ухудшает настройку, которую вы выставили сами, и ничего не меняет без бэкапа.\n\n" +
            "Честные ожидания\n" +
            "Rust упирается в процессор и скорость памяти. Эти переключатели убирают лишнюю работу, но слабый процессор в сильный не превратят. Результат зависит от ПК, сервера и размера базы. Чтобы измерить, откройте консоль в игре (F1), введите perf 1 и сравните FPS до и после.\n\n" +
            "Если что-то пойдёт не так, подробности записываются в: " + AppPaths.ErrorLog);

        FeedbackTitle.Text = L("Feedback and bug reports", "Отзывы и ошибки");
        FeedbackText.Text = L(
            $"Found a bug, a setting that no longer works after a Rust update, or have an idea? Write to {FeedbackEmail} or open an issue on GitHub. Please include your RustTune version (v{Version}) and, for errors, the file {AppPaths.ErrorLog}.",
            $"Нашли ошибку, настройку, которая перестала работать после обновления Rust, или есть идея? Пишите на {FeedbackEmail} или создайте issue на GitHub. Укажите версию RustTune (v{Version}), а при ошибках приложите файл {AppPaths.ErrorLog}.");
        FeedbackMail.Content = L("Write an email", "Написать на почту");
        FeedbackIssue.Content = L("Report on GitHub", "Сообщить на GitHub");

        StatusText.Text = L(_status.En, _status.Ru);
        UpdatePcText();
        UpdateGameChip();
        UpdateBanner();
        RebuildRows();
        RefreshLaunchCurrent();
        RefreshApps();
        RefreshBackups();
        _ = RefreshChecksAsync();
    }

    private void UpdatePcText()
    {
        PcText.Text = $"{_pc.Cpu}  ·  {string.Join(" + ", _pc.Gpus)}  ·  {_pc.RamGb} {L("GB RAM", "ГБ ОЗУ")}";
        if (_rust is not null) RustPathText.Text = "Rust: " + _rust.GameDir;
        else if (_rustDirWithoutCfg is not null)
            RustPathText.Text = L("Rust is installed but has not created its settings file yet. Start the game once, then reopen RustTune.",
                                  "Rust установлен, но ещё не создал файл настроек. Запустите игру один раз, затем откройте RustTune заново.");
        else
            RustPathText.Text = L("Rust was not found automatically. Click “Rust folder…” and select the folder with RustClient.exe.",
                                  "Rust автоматически не найден. Нажмите «Папка Rust…» и выберите папку, где лежит RustClient.exe.");
    }

    private void UpdateGameChip()
    {
        GameChipText.Text = _rustRunning ? L("● Rust is running", "● Rust запущен") : L("● Rust is closed", "● Rust закрыт");
        GameChipText.Foreground = (Brush)FindResource(_rustRunning ? "Warn" : "Ok");
    }

    private void UpdateBanner()
    {
        if (!_ready) return;
        int pending = _tuner?.Journal.Pending.Count ?? 0;
        Banner.Visibility = _rustRunning || pending > 0 ? Visibility.Visible : Visibility.Collapsed;
        BannerText.Text = !_rustRunning
            ? L($"{pending} queued change(s) are being applied…", $"Применяются отложенные изменения: {pending}…")
            : pending > 0
                ? L($"Rust is running. {pending} change(s) will be applied automatically as soon as you close the game. Keep RustTune open (if you close it, they are applied next time you open it).",
                    $"Rust сейчас запущен. Изменений в очереди: {pending}. Они применятся автоматически, как только вы закроете игру. Не закрывайте RustTune (если закроете — применятся при следующем запуске RustTune).")
                : L("Rust is running. You can flip switches now: the game would overwrite changes when it closes, so RustTune applies them right after you quit.",
                    "Rust сейчас запущен. Переключатели можно включать уже сейчас: игра перезаписала бы изменения при выходе, поэтому RustTune применит их сразу после того, как вы выйдете из игры.");
    }

    // ================================================================== config + switches

    private void LoadCfg()
    {
        _cfg = null;
        if (_rust is null) return;
        try { _cfg = CfgFile.Load(_rust.ClientCfg); }
        catch (Exception ex)
        {
            App.Log(ex);
            var (en, ru) = Friendly(ex);
            SetStatus("Could not read Rust's settings: " + en, "Не удалось прочитать настройки Rust: " + ru);
        }
    }

    private void RebuildRows()
    {
        if (!_ready) return;
        var g1 = new List<TweakRow>(); var g2 = new List<TweakRow>(); var g3 = new List<TweakRow>();
        var pending = _tuner?.Journal.Pending ?? new Dictionary<string, string>();
        foreach (var t in TweakCatalog.All)
        {
            string? cur = null;
            bool present = _cfg?.TryGet(t.Key, out cur) == true;
            bool isPending = pending.TryGetValue(t.Key, out var pv);
            string? shown = isPending ? pv : cur;
            var row = new TweakRow(t, _ru, cur, present && _tuner is not null, present && t.IsOn(shown, _pc.RamGb), isPending);
            row.UserToggled += OnRowToggled;
            (t.Group switch { Level.Safe => g1, Level.Balanced => g2, _ => g3 }).Add(row);
        }
        List1.ItemsSource = g1; List2.ItemsSource = g2; List3.ItemsSource = g3;

        var all = g1.Concat(g2).Concat(g3).ToList();
        int total = all.Count(r => r.CanToggle);
        int on = all.Count(r => r.CanToggle && r.IsOn);
        CounterText.Text = _cfg is null
            ? L("Rust settings were not loaded.", "Настройки Rust не загружены.")
            : L($"Switched on: {on} of {total} available.", $"Включено: {on} из {total} доступных.")
              + (total < all.Count ? L($" {all.Count - total} are not in your game version.", $" Ещё {all.Count - total} нет в вашей версии игры.") : "");

        foreach (var b in new[] { PresetSafe, PresetBalanced, PresetMax, RevertAll }) b.IsEnabled = _tuner is not null;
    }

    private void RebuildRowsSoon() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RebuildRows));

    private void OnRowToggled(TweakRow row, bool on)
    {
        if (_tuner is null || _cfg is null) return;
        string key = row.Tweak.Key;
        _cfg.TryGet(key, out var fileValue);

        if (_tuner.Journal.Pending.ContainsKey(key))
        {
            // Flipping a queued card back simply cancels the queued change.
            try { _tuner.Queue(_cfg, new Dictionary<string, string> { [key] = fileValue }); }
            catch (Exception ex) { ShowError(ex); }
            SetStatus("Queued change cancelled.", "Отложенное изменение отменено.");
            UpdateBanner();
            RebuildRowsSoon();
            return;
        }

        string value = on ? _tuner.OnValueFor(row.Tweak, fileValue) : _tuner.OffValueFor(row.Tweak, fileValue);
        QueueOrApply(new Dictionary<string, string> { [key] = value }, "switch", replaceQueue: false);
    }

    private void QueueOrApply(Dictionary<string, string> changes, string label, bool replaceQueue)
    {
        if (_tuner is null || _cfg is null)
        {
            SetStatus("Rust's settings are not available. Use “Rust folder…”.", "Настройки Rust недоступны. Нажмите «Папка Rust…».");
            RebuildRowsSoon();
            return;
        }
        try
        {
            if (replaceQueue && _tuner.Journal.Pending.Count > 0)
            {
                _tuner.Journal.Pending.Clear();
                _tuner.Journal.Save();
            }

            if (changes.Count == 0)
            {
                SetStatus("Already set — nothing needed changing.", "Уже настроено — менять было нечего.");
            }
            else if (ProcessGuard.IsRustRunning())
            {
                _rustRunning = true;
                int n = _tuner.Queue(_cfg, changes);
                SetStatus($"Queued. Will be applied after you close Rust ({n} change(s) waiting).",
                          $"В очереди. Применится после закрытия Rust (изменений ждёт: {n}).");
                EnsureWaiter();
            }
            else
            {
                bool needBackup = DateTime.UtcNow - _lastBackupUtc > TimeSpan.FromMinutes(10);
                var r = _tuner.Apply(changes, label, needBackup);
                if (r.BackupPath is not null) _lastBackupUtc = DateTime.UtcNow;
                if (r.Changed == 0) SetStatus("Already set — nothing needed changing.", "Уже настроено — менять было нечего.");
                else SetStatus($"Done: {r.Changed} setting(s) changed. Start Rust to enjoy it.",
                               $"Готово: изменено настроек — {r.Changed}. Запускайте Rust.");
            }
        }
        catch (Exception ex) { ShowError(ex); }
        LoadCfg();
        UpdateBanner();
        RebuildRowsSoon();
        RefreshBackups();
    }

    private async void EnsureWaiter()
    {
        if (_waitCts is not null || _tuner is null) return;
        _waitCts = new CancellationTokenSource();
        UpdateBanner();
        try
        {
            await ProcessGuard.WaitForRustExitAsync(_waitCts.Token);
            _waitCts.Dispose();
            _waitCts = null;
            _rustRunning = false;
            TryApplyPending();
        }
        catch (OperationCanceledException) { }
    }

    private void TryApplyPending()
    {
        if (_tuner is null || _tuner.Journal.Pending.Count == 0) return;
        _nextPendingTryUtc = DateTime.UtcNow.AddSeconds(30);
        try
        {
            var r = _tuner.ApplyPending();
            _lastBackupUtc = DateTime.UtcNow;
            SetStatus($"Rust is closed: {r.Changed} queued change(s) applied.", $"Rust закрыт: применено отложенных изменений — {r.Changed}.");
        }
        catch (Exception ex)
        {
            App.Log(ex);
            var (en, ru) = Friendly(ex);
            SetStatus(en + " The queued changes are kept and will be retried.", ru + " Отложенные изменения сохранены, попробую ещё раз.");
        }
        LoadCfg();
        UpdateBanner();
        RebuildRowsSoon();
        RefreshBackups();
    }

    // ------------------------------------------------------------------ presets / undo

    private void ApplyPreset(Level level)
    {
        if (_tuner is null || _rust is null) { QueueOrApply(new(), "preset", false); return; }
        try
        {
            _tuner.Journal.Mode = level;
            var fresh = CfgFile.Load(_rust.ClientCfg);
            _cfg = fresh;
            // A preset describes the whole wanted state, so it replaces anything still queued.
            QueueOrApply(_tuner.PresetChanges(fresh, level), "preset-" + level.ToString().ToLowerInvariant(), replaceQueue: true);
            _tuner.Journal.Save();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void PresetSafe_Click(object sender, RoutedEventArgs e) => ApplyPreset(Level.Safe);
    private void PresetBalanced_Click(object sender, RoutedEventArgs e) => ApplyPreset(Level.Balanced);

    private void PresetMax_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this,
                L("“Maximum FPS” makes the picture visibly simpler (shorter view distance, less grass, no lamp shadows). Settings you already made faster yourself stay as they are. You can undo it at any time. Continue?",
                  "«Максимум FPS» делает картинку заметно проще (меньше дальность, меньше травы, нет теней от ламп). То, что вы уже сами настроили быстрее, останется как есть. Это можно отменить в любой момент. Продолжить?"),
                "RustTune", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
            ApplyPreset(Level.Aggressive);
    }

    private void RevertAll_Click(object sender, RoutedEventArgs e)
    {
        if (_tuner is null || _rust is null) return;
        try
        {
            var fresh = CfgFile.Load(_rust.ClientCfg);
            _cfg = fresh;
            var changes = _tuner.UndoAllChanges(fresh);
            int queued = _tuner.Journal.Pending.Count;
            if (changes.Count == 0 && queued == 0)
            {
                SetStatus("Nothing to undo: every setting is as you had it (or you changed it yourself since).",
                          "Откатывать нечего: все настройки такие, как были у вас (или вы сами поменяли их позже).");
                return;
            }
            if (MessageBox.Show(this,
                    L($"Put back the {changes.Count} setting(s) RustTune changed{(queued > 0 ? $" and cancel {queued} queued change(s)" : "")}? Settings you changed yourself stay as they are.",
                      $"Вернуть настройки, изменённые RustTune ({changes.Count}){(queued > 0 ? $", и отменить отложенные ({queued})" : "")}? То, что вы меняли сами, останется как есть."),
                    "RustTune", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            QueueOrApply(changes, "undo-all", replaceQueue: true);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = L("Select the Rust folder (the one with RustClient.exe)", "Выберите папку Rust (где лежит RustClient.exe)"),
        };
        if (dlg.ShowDialog(this) != true) return;
        var found = SteamLocator.FromGameDir(dlg.FolderName);
        if (found is null)
        {
            bool hasExe = File.Exists(Path.Combine(dlg.FolderName, "RustClient.exe"));
            SetStatus(hasExe ? "Rust has no settings file there yet: start the game once." : "That folder has no RustClient.exe.",
                      hasExe ? "У Rust там ещё нет файла настроек: запустите игру один раз." : "В этой папке нет RustClient.exe.");
            return;
        }
        _waitCts?.Cancel();
        _waitCts = null;
        UseRust(found);
        UpdatePcText();
        RebuildRows();
        RefreshBackups();
        _ = RefreshChecksAsync();
    }

    // ================================================================== game priority (Steam launch option)

    private string? CurrentVdfPath()
    {
        string? steam = SteamLocator.FindSteamDir();
        return steam is null ? null : SteamLocator.FindLocalConfigs(steam).FirstOrDefault();
    }

    private void RefreshLaunchCurrent()
    {
        string? vdf = CurrentVdfPath();
        if (vdf is null)
        {
            LaunchCurrent.Text = L("Steam settings not found", "Настройки Steam не найдены");
            LaunchSwitch.IsEnabled = false;
            return;
        }
        try
        {
            string? opts = LaunchOptions.ReadFile(vdf);
            LaunchCurrent.Text = string.IsNullOrEmpty(opts) ? L("(empty)", "(пусто)") : opts;
            LaunchSwitch.IsChecked = LaunchOptions.HasHigh(opts);
            LaunchSwitch.IsEnabled = true;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            LaunchCurrent.Text = L("Could not read Steam's settings", "Не удалось прочитать настройки Steam");
            LaunchSwitch.IsEnabled = false;
        }
    }

    private void LaunchSwitch_Click(object sender, RoutedEventArgs e)
    {
        bool want = LaunchSwitch.IsChecked == true;
        string? vdf = CurrentVdfPath();
        if (vdf is null) { RefreshLaunchCurrent(); return; }
        if (ProcessGuard.IsSteamRunning())
        {
            MessageBox.Show(this,
                L("Steam is running, and it would overwrite this change. Exit Steam completely (tray icon → Exit), then flip the switch again.",
                  "Steam запущен и перезапишет это изменение. Полностью выйдите из Steam (значок в трее → Выход) и снова включите переключатель."),
                "RustTune", MessageBoxButton.OK, MessageBoxImage.Information);
            RefreshLaunchCurrent();
            return;
        }
        try
        {
            LaunchOptions.UpdateFile(vdf, o => LaunchOptions.WithHigh(o, want), _backups);
            SetStatus(want ? "High priority is on. It works from the next Rust start." : "High priority is off.",
                      want ? "Высокий приоритет включён. Заработает со следующего запуска Rust." : "Высокий приоритет выключен.");
            RefreshBackups();
        }
        catch (Exception ex) { ShowError(ex); }
        RefreshLaunchCurrent();
    }

    // ================================================================== PC check

    private async Task RefreshChecksAsync()
    {
        try
        {
            string? dir = _rust?.GameDir;
            var checks = await Task.Run(() => SystemInspector.RunChecks(dir));
            CheckList.ItemsSource = checks.Select(c => new CheckVm(c, _ru)).ToList();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private async void SysRefresh_Click(object sender, RoutedEventArgs e) => await RefreshChecksAsync();

    private async void Fix_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is not CheckVm vm) return;
        try
        {
            switch (vm.Check.Fix)
            {
                case FixKind.SetHighPerformancePlan:
                    if (MessageBox.Show(this, L("Switch Windows to the “High performance” power plan? On a laptop it uses more battery. You can switch back any time in Windows power settings.",
                                                "Переключить Windows на план питания «Высокая производительность»? На ноутбуке батарея будет садиться быстрее. Вернуть можно в любой момент в настройках питания Windows."),
                            "RustTune", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                    SystemInspector.SetHighPerformancePlan();
                    SetStatus("Power plan switched.", "План питания переключён.");
                    break;
                case FixKind.SetGpuPreference when _rust is not null:
                    if (MessageBox.Show(this, L("Tell Windows to run RustClient.exe on the fast graphics card? (The same as Settings → Display → Graphics.) Works from the next game start.",
                                                "Указать Windows запускать RustClient.exe на мощной видеокарте? (То же, что Параметры → Дисплей → Графика.) Сработает со следующего запуска игры."),
                            "RustTune", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                    SystemInspector.SetHighPerfGpuPreference(Path.Combine(_rust.GameDir, "RustClient.exe"));
                    SetStatus("Saved. Restart Rust for it to take effect.", "Сохранено. Перезапустите Rust, чтобы заработало.");
                    break;
            }
        }
        catch (Exception ex) { ShowError(ex); }
        await RefreshChecksAsync();
    }

    private void Boost_Click(object sender, RoutedEventArgs e)
    {
        switch (BackgroundApps.BoostRustPriority())
        {
            case BoostResult.Done:
                SetStatus("Rust now has high priority until you close it.", "Rust теперь с высоким приоритетом, пока вы не закроете игру.");
                break;
            case BoostResult.Denied:
                SetStatus("The game's anti-cheat does not allow changing its priority from outside. Use the “Game priority” switch instead (it works through Steam).",
                          "Античит игры не даёт менять её приоритет снаружи. Используйте переключатель «Приоритет игры» — он работает через Steam.");
                break;
            default:
                SetStatus("Rust is not running right now.", "Rust сейчас не запущен.");
                break;
        }
    }

    // ================================================================== background apps

    private void RefreshApps()
    {
        if (!_ready) return;
        try { AppList.ItemsSource = BackgroundApps.FindRunning().Select(r => new AppVm(r, _ru)).ToList(); }
        catch (Exception ex) { App.Log(ex); }
    }

    private void AppsRefresh_Click(object sender, RoutedEventArgs e) => RefreshApps();

    private async void AppsClose_Click(object sender, RoutedEventArgs e)
    {
        var chosen = (AppList.ItemsSource as IEnumerable<AppVm>)?.Where(a => a.IsChecked).ToList() ?? new();
        if (chosen.Count == 0)
        {
            SetStatus("Nothing ticked.", "Ничего не отмечено.");
            return;
        }
        string names = string.Join("\n• ", chosen.Select(c => c.Name));
        if (MessageBox.Show(this,
                L("Close these programs?\n\n• ", "Закрыть эти программы?\n\n• ") + names +
                L("\n\nUnsaved work in them may be lost.", "\n\nНесохранённые данные в них могут быть потеряны."),
                "RustTune", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;

        AppsClose.IsEnabled = false;
        int left = 0;
        try
        {
            foreach (var c in chosen)
                left += await BackgroundApps.CloseAsync(c.Running.App, AppsForce.IsChecked == true);
        }
        catch (Exception ex) { ShowError(ex); }
        finally { AppsClose.IsEnabled = true; }

        RefreshApps();
        SetStatus(left == 0 ? "Closed." : $"Closed, but {left} process(es) did not respond (programs in the tray often ignore a polite close). Tick “force close” to stop them.",
                  left == 0 ? "Закрыто." : $"Закрыто, но {left} процесс(ов) не ответили (программы в трее часто игнорируют вежливое закрытие). Отметьте «принудительно», чтобы остановить их.");
    }

    // ================================================================== backups

    private void RefreshBackups()
    {
        if (!_ready) return;
        try { BackupList.ItemsSource = _backups.List("client.cfg").Select(b => new BackupVm(b)).ToList(); }
        catch (Exception ex) { App.Log(ex); }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (BackupList.SelectedItem is not BackupVm vm || _rust is null)
        {
            SetStatus("Select a backup first.", "Сначала выберите бэкап.");
            return;
        }
        if (ProcessGuard.IsRustRunning())
        {
            MessageBox.Show(this, L("Close Rust first: it would overwrite the restored file.", "Сначала закройте Rust: иначе он перезапишет восстановленный файл."),
                "RustTune", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this,
                L($"Replace Rust's whole settings file with the copy from {vm.Entry.Created:g}? Your current file is backed up first.",
                  $"Заменить весь файл настроек Rust копией от {vm.Entry.Created:g}? Текущий файл сначала сохранится в бэкап."),
                "RustTune", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            _backups.Restore(vm.Entry, _rust.ClientCfg);
            if (_tuner is not null && _tuner.Journal.Pending.Count > 0)
            {
                _tuner.Journal.Pending.Clear();
                _tuner.Journal.Save();
            }
            LoadCfg(); RebuildRows(); RefreshBackups(); UpdateBanner();
            SetStatus("Restored. Rust's settings are back to that backup.", "Восстановлено. Настройки Rust возвращены к выбранному бэкапу.");
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private void OpenBackups_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_backups.Root);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_backups.Root}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError(ex); }
    }

    // ================================================================== feedback

    public const string FeedbackEmail = "bronlowfred@gmail.com";
    public const string IssuesUrl = "https://github.com/ewfefrs/RustTune/issues";
    private static string Version => typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private void FeedbackMail_Click(object sender, RoutedEventArgs e)
    {
        string subject = Uri.EscapeDataString($"RustTune v{Version}");
        try
        {
            Process.Start(new ProcessStartInfo($"mailto:{FeedbackEmail}?subject={subject}") { UseShellExecute = true });
        }
        catch
        {
            // No mail app configured: give the address instead.
            try { Clipboard.SetText(FeedbackEmail); } catch { }
            SetStatus($"No email app is set up. The address {FeedbackEmail} was copied, paste it into your mail.",
                      $"Почтовая программа не настроена. Адрес {FeedbackEmail} скопирован — вставьте его в своей почте.");
        }
    }

    private void FeedbackIssue_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(IssuesUrl) { UseShellExecute = true }); }
        catch (Exception ex) { ShowError(ex); }
    }

    // ================================================================== errors

    private void ShowError(Exception ex)
    {
        App.Log(ex);
        var (en, ru) = Friendly(ex);
        SetStatus(en, ru);
    }

    /// <summary>Turns technical errors into something a player can act on.</summary>
    private static (string En, string Ru) Friendly(Exception ex) => ex switch
    {
        UnauthorizedAccessException =>
            ("Windows did not allow writing the file. Check that antivirus is not blocking RustTune, or run it as administrator once.",
             "Windows не разрешил записать файл. Проверьте, не блокирует ли RustTune антивирус, или запустите его один раз от имени администратора."),
        FileNotFoundException or DirectoryNotFoundException =>
            ("The file was not found. Was Rust moved, updated or uninstalled? Try “Rust folder…”.",
             "Файл не найден. Rust перемещали, обновляли или удаляли? Попробуйте «Папка Rust…»."),
        InvalidDataException =>
            ("The file has an unexpected format, so RustTune did not change it (to avoid damaging it). " + ex.Message,
             "Файл в неожиданном формате, поэтому RustTune не стал его менять, чтобы не повредить. " + ex.Message),
        IOException =>
            ("The file is busy (the game or another program is using it). Try again in a few seconds. " + ex.Message,
             "Файл занят (его использует игра или другая программа). Попробуйте через несколько секунд. " + ex.Message),
        _ => ("Error: " + ex.Message, "Ошибка: " + ex.Message),
    };

    // ================================================================== language / closing

    private void Lang_Click(object sender, RoutedEventArgs e)
    {
        _ru = !_ru;
        ApplyTexts();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        int pending = _tuner?.Journal.Pending.Count ?? 0;
        if (pending > 0 && _rustRunning &&
            MessageBox.Show(this,
                L($"{pending} change(s) are waiting for Rust to close. If you close RustTune now, they will be applied the next time you open RustTune. Close anyway?",
                  $"Изменений ждёт закрытия Rust: {pending}. Если закрыть RustTune сейчас, они применятся при следующем запуске RustTune. Всё равно закрыть?"),
                "RustTune", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _waitCts?.Cancel();
        base.OnClosed(e);
    }
}
