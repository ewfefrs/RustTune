using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RustTune.Core;

namespace RustTune.App;

/// <summary>Ready-made binds, quick craft and a builder. Writes keys.cfg through <see cref="Binder"/>.</summary>
public partial class BindsPage : UserControl
{
    private sealed record Line(string Id, string Group, string Title, string KeyText);
    private sealed record Tile(CraftItem Item, BitmapSource? Icon) { public string Name => Item.Name; }
    private sealed record Step(int Index, string Name, string RemoveText) { public string Number => (Index + 1).ToString(); }
    private sealed record ActionButton(string Name, string Command);
    private sealed record KeyRow(string Key, string KeyText, string Command, string? Meaning, bool CanRemove, string RemoveText) { public bool HasMeaning => Meaning is not null; }

    private Binder? _binder;
    private BindsFile? _file;
    private Func<CfgFile?> _cfg = () => null;
    private Action<string, string> _say = (_, _) => { };
    private Action<Exception> _fail = _ => { };
    private Action _changed = () => { };
    private string? _gameDir;
    private bool _ru = true, _busy, _capturing;
    private string _selected = "autorun", _key = "";
    private readonly List<string> _steps = new();
    private List<Tile> _tiles = new();
    private readonly HashSet<string> _held = new();

    private static readonly string[] FreeCandidates = { "f3", "f4", "f5", "f6", "f8", "f9", "f10", "f11", "insert", "home", "numpad0", "numpad7", "numpad8", "numpad9", "numpadminus", "numpadmultiply", "numpaddivide", "mouse4", "k", "l", "o", "u", "i" };

    public BindsPage() => InitializeComponent();

    private string T(string ru, string en) => _ru ? ru : en;

    public void Connect(Binder? binder, string? gameDir, Func<CfgFile?> cfg, Action<string, string> say, Action<Exception> fail, Action changed)
    {
        (_binder, _gameDir, _cfg, _say, _fail, _changed) = (binder, gameDir, cfg, say, fail, changed);
        _tiles = new();
    }

    public void Refresh(bool ru)
    {
        bool lang = _ru != ru || Undo.Content is null;
        _ru = ru;
        if (lang) SetTexts();
        try { _file = _binder?.Load(); } catch (Exception ex) { _file = null; _fail(ex); }
        if (lang || _tiles.Count == 0) LoadTiles();
        Rebuild();
    }

    private void SetTexts()
    {
        Undo.Content = T("Вернуть как было", "Undo everything");
        AmountLabel.Text = T("Сколько", "How many");
        ModeAll.Content = T("Всё сразу", "All at once");
        ModeCycle.Content = T("По очереди", "One per press");
        AddLabel.Text = T("Добавить действие", "Add an action");
        RawLabel.Text = T("Или впишите команды сами, через точку с запятой", "Or type commands yourself, separated by semicolons");
        Assign.Content = T("Назначить", "Assign");
        Clear.Content = T("Убрать бинд", "Remove bind");
        Actions.ItemsSource = BindCatalog.Actions.Select(a => new ActionButton(a.Name.Get(_ru), a.Command)).ToList();
    }

    private void LoadTiles()
    {
        string? keep = (Items.SelectedItem as Tile)?.Item.ShortName;
        _tiles = _gameDir is null ? new() : CraftItems.Load(_gameDir, _ru).Select(i => new Tile(i, Icon(i.IconPath))).ToList();
        _busy = true;
        Items.ItemsSource = _tiles;
        Items.SelectedItem = _tiles.FirstOrDefault(t => t.Item.ShortName == keep) ?? _tiles.FirstOrDefault();
        if (Items.SelectedItem is Tile s && Amount.Text.Length == 0) Amount.Text = s.Item.Amount.ToString();
        _busy = false;
    }

    /// <summary>Icons are read from the installed game; RustTune does not ship any game art.</summary>
    private static BitmapSource? Icon(string path)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.DecodePixelWidth = 96;
            b.UriSource = new Uri(path);
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException) { return null; }
    }

    // ================================================================== list

    private void Rebuild()
    {
        string make = T("Собрать", "Make");
        var all = Current();
        int shown = all.Count(b => !b.Key.StartsWith("pad_", StringComparison.Ordinal)), crafts = all.Count(b => b.Command.StartsWith("craft.add ", StringComparison.Ordinal));
        var rows = new List<Line>
        {
            new("craft", make, T("Быстрый крафт", "Quick craft"), crafts > 0 ? crafts.ToString() : ""),
            new("custom", make, T("Свой бинд", "Your own bind"), ""),
            new("all", make, T("Все назначенные клавиши", "All assigned keys"), shown > 0 ? shown.ToString() : ""),
        };
        rows.AddRange(BindCatalog.All.Select(b => new Line(b.Id, BindCatalog.Groups[b.Group].Get(_ru), b.Title.Get(_ru), KeyOf(b) is { } k ? Keys.Display(k, _ru) : "")));

        string keep = _selected;
        var view = new ListCollectionView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Line.Group)));
        List.ItemsSource = view;
        _selected = keep;
        List.SelectedItem = rows.FirstOrDefault(r => r.Id == keep) ?? rows[0];
        List.ScrollIntoView(List.SelectedItem);

        int ours = 0;
        try { ours = (_binder?.UndoAll().Count ?? 0) + (_binder?.Journal.Pending.Count ?? 0); } catch (Exception ex) { App.Log(ex); }
        Undo.IsEnabled = ours > 0;
        Count.Text = _file is null ? T("Файл биндов Rust не найден", "Rust's bind file was not found") : ours > 0 ? T($"Изменено RustTune: {ours}", $"Changed by RustTune: {ours}") : T("Пока ничего не изменено", "Nothing changed yet");
    }

    private List<(string Key, string Command)> Current() => _file is null || _binder is null ? new() : _binder.EffectiveAll(_file);

    private string? KeyOf(ReadyBind b) => _file is null || _binder is null ? null : _binder.KeyOf(_file, Fill(b.Command));

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not Line line) return;
        bool moved = _selected != line.Id || _key.Length == 0;
        _selected = line.Id;
        StopCapture();
        CraftPart.Visibility = Show(line.Id == "craft");
        BuildPart.Visibility = Show(line.Id == "custom");
        AllKeys.Visibility = Show(line.Id == "all");
        KeyPart.Visibility = Show(line.Id != "all");
        Head.Text = line.Title;
        What.Text = line.Id switch
        {
            "craft" => T("Одна клавиша ставит предмет в очередь крафта, инвентарь открывать не нужно. Нужны изученный чертёж, ресурсы и, если требуется, верстак рядом.",
                         "One key adds an item to the crafting queue without opening the inventory. You still need the blueprint, the resources and a workbench if the item asks for one."),
            "custom" => T("Соберите комбинацию из нескольких действий и повесьте её на одну клавишу.", "Combine several actions and put them on one key."),
            "all" => T("Всё, что сейчас стоит в файле keys.cfg, вместе со стандартными клавишами игры.", "Everything currently in keys.cfg, including the game's standard keys."),
            _ => BindCatalog.All.First(b => b.Id == line.Id).What.Get(_ru),
        };
        if (moved) { _key = StartKey(); Scroll.ScrollToTop(); }
        if (line.Id == "all") ShowAll();
        if (line.Id == "custom") ShowSteps();
        Update();
        static Visibility Show(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The key this bind is on already, otherwise the suggested one if free, otherwise some free key.</summary>
    private string StartKey()
    {
        if (_file is null || _binder is null) return "f3";
        if (Command() is { Length: > 0 } c && _binder.KeyOf(_file, c) is { } mine) return mine;
        if (BindCatalog.All.FirstOrDefault(b => b.Id == _selected) is { } r && _binder.Effective(_file, r.Suggested) is null) return Keys.Normalize(r.Suggested);
        return FreeCandidates.FirstOrDefault(k => _binder.Effective(_file, k) is null) ?? "f3";
    }

    // ================================================================== command

    private string Command() => _selected switch
    {
        "craft" => Items.SelectedItem is Tile t && int.TryParse(Amount.Text, out int n) && n > 0 ? t.Item.Command(n) : "",
        "custom" => Raw.Text.Trim(),
        "all" => "",
        _ => Fill(BindCatalog.All.First(b => b.Id == _selected).Command),
    };

    private string Fill(string command)
    {
        if (!command.Contains('{')) return command;
        string Get(string key, string fallback) => _cfg()?.TryGet(key, out var v) == true && Values.Number(v, out _) ? v : fallback;
        string sens = Get("input.sensitivity", "1");
        Values.Number(sens, out double s);
        return command.Replace("{fov}", Get("graphics.fov", "90")).Replace("{sens}", sens).Replace("{volume}", Get("audio.game", "1"))
                      .Replace("{halfsens}", (s / 2).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
    }

    private void Update()
    {
        if (_selected == "all") return;
        string command = Command();
        KeyButton.Content = _capturing ? T("Нажмите клавишу", "Press a key") : Keys.Display(_key, _ru);
        KeyButton.ToolTip = T("Изменить клавишу", "Change the key");
        string? taken = _file is null || _binder is null ? null : _binder.Effective(_file, _key);
        bool same = taken is not null && taken == command;
        Assign.IsEnabled = _file is not null && command.Length > 0 && !same && !_capturing;
        Clear.Visibility = same ? Visibility.Visible : Visibility.Collapsed;

        KeyHint.Foreground = (Brush)FindResource("Ash");
        if (_capturing) KeyHint.Text = T("Можно сочетание с Ctrl, Shift или Alt, боковую кнопку мыши и колесо. Esc отменяет.", "Combinations with Ctrl, Shift or Alt, side mouse buttons and the wheel work too. Esc cancels.");
        else if (same) KeyHint.Text = _binder!.Journal.Pending.ContainsKey(Keys.Normalize(_key)) ? T("Заработает, когда вы выйдете из Rust.", "Starts working after you quit Rust.") : T("Уже назначено.", "Already assigned.");
        else if (command.Length == 0) KeyHint.Text = _selected == "craft" ? T("Выберите предмет и количество.", "Choose an item and an amount.") : T("Добавьте хотя бы одно действие.", "Add at least one action.");
        else if (taken is null) KeyHint.Text = T("Клавиша свободна. Чтобы выбрать другую, щёлкните по серой кнопке.", "This key is free. Click the grey button to choose another.");
        else
        {
            string what = BindCatalog.Explain(taken, _ru) ?? taken;
            KeyHint.Foreground = (Brush)FindResource("Amber");
            KeyHint.Text = BindCatalog.IsEssential(taken)
                ? T($"Осторожно: сейчас здесь «{what}», без этого играть неудобно. Лучше выбрать другую клавишу.", $"Careful: this key is “{what}”, which you need to play. Better choose another key.")
                : T($"Сейчас здесь «{what}». Новый бинд его заменит.", $"This key is “{what}” now. The new bind replaces it.");
        }
        Tech.Text = command.Length == 0 ? "" : $"bind {_key} {command}";
    }

    // ================================================================== key capture

    private void Key_Click(object sender, RoutedEventArgs e)
    {
        if (_capturing) return;
        _capturing = true;
        _held.Clear();
        Focus();
        Update();
    }

    private void StopCapture() { _capturing = false; _held.Clear(); }

    private void Captured(string key)
    {
        _key = Keys.Join(_held.Where(h => h != key).Append(key).ToArray());
        StopCapture();
        Update();
        Assign.Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!_capturing) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        if (e.IsRepeat) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key == Key.Escape) { StopCapture(); Update(); return; }
        if (KeyName(key) is not { } name) return;
        if (Keys.IsModifier(name)) _held.Add(name); else Captured(name);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (!_capturing) { base.OnPreviewKeyUp(e); return; }
        e.Handled = true;
        // A modifier pressed and released on its own is the key itself.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (KeyName(key) is { } name && _held.Contains(name)) Captured(name);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (_capturing)
        {
            string? b = e.ChangedButton switch { MouseButton.Middle => "mouse2", MouseButton.XButton1 => "mouse3", MouseButton.XButton2 => "mouse4", _ => null };
            if (b is not null) Captured(b); else { StopCapture(); Update(); }   // left and right clicks stay clicks
            e.Handled = b is not null;
        }
        base.OnPreviewMouseDown(e);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (_capturing) { e.Handled = true; Captured(e.Delta > 0 ? "mousewheelup" : "mousewheeldown"); }
        base.OnPreviewMouseWheel(e);
    }

    /// <summary>WPF key to the name Rust uses, or null for keys that cannot be bound.</summary>
    private static string? KeyName(Key k) => k switch
    {
        >= Key.A and <= Key.Z => k.ToString().ToLowerInvariant(),
        >= Key.D0 and <= Key.D9 => ((int)k - (int)Key.D0).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "numpad" + ((int)k - (int)Key.NumPad0),
        >= Key.F1 and <= Key.F24 => k.ToString().ToLowerInvariant(),
        Key.LeftCtrl => "leftctrl", Key.RightCtrl => "rightctrl", Key.LeftShift => "leftshift", Key.RightShift => "rightshift", Key.LeftAlt => "leftalt", Key.RightAlt => "rightalt",
        Key.Space => "space", Key.Enter => "enter", Key.Tab => "tab", Key.Back => "backspace", Key.CapsLock => "capslock",
        Key.Insert => "insert", Key.Delete => "delete", Key.Home => "home", Key.End => "end", Key.PageUp => "pageup", Key.PageDown => "pagedown",
        Key.Up => "uparrow", Key.Down => "downarrow", Key.Left => "leftarrow", Key.Right => "rightarrow",
        Key.Add => "numpadplus", Key.Subtract => "numpadminus", Key.Multiply => "numpadmultiply", Key.Divide => "numpaddivide", Key.Decimal => "numpadperiod",
        Key.OemMinus => "minus", Key.OemPlus => "equals", Key.OemOpenBrackets => "leftbracket", Key.OemCloseBrackets => "rightbracket", Key.OemSemicolon => "semicolon",
        Key.OemQuotes => "quote", Key.OemTilde => "backquote", Key.OemComma => "comma", Key.OemPeriod => "period", Key.OemQuestion => "slash", Key.OemPipe => "backslash",
        _ => null,
    };

    // ================================================================== craft and builder

    private void Item_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Items.SelectedItem is not Tile t) return;
        ItemName.Text = t.Name;
        if (_busy) return;
        Amount.Text = t.Item.Amount.ToString();
        _key = StartKey();
        Update();
    }

    private void Amount_Changed(object sender, TextChangedEventArgs e)
    {
        if (Regex.IsMatch(Amount.Text, "[^0-9]")) { Amount.Text = Regex.Replace(Amount.Text, "[^0-9]", ""); Amount.CaretIndex = Amount.Text.Length; }
        if (!_busy) Update();
    }

    private void Mode_Checked(object sender, RoutedEventArgs e) { if (IsLoaded) { WriteSteps(); ShowSteps(); Update(); } }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ActionButton a) return;
        _steps.Add(a.Command);
        WriteSteps(); ShowSteps(); Update();
    }

    private void Step_Remove(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Step s) return;
        _steps.RemoveAt(s.Index);
        WriteSteps(); ShowSteps(); Update();
    }

    private void WriteSteps()
    {
        _busy = true;
        Raw.Text = _steps.Count == 0 ? "" : (ModeCycle.IsChecked == true ? "~" : "") + string.Join(";", _steps);
        _busy = false;
    }

    private void Raw_Changed(object sender, TextChangedEventArgs e)
    {
        if (_busy) return;
        string t = Raw.Text.Trim();
        _steps.Clear();
        _steps.AddRange(t.TrimStart('~').Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        _busy = true;
        (t.StartsWith('~') ? ModeCycle : ModeAll).IsChecked = true;
        _busy = false;
        ShowSteps();
        Update();
    }

    private void ShowSteps()
    {
        ModeHint.Text = ModeCycle.IsChecked == true
            ? T("Каждое нажатие выполняет следующее действие, потом снова первое.", "Each press runs the next action, then starts over.")
            : T("Одно нажатие выполняет всё вместе. Действия вроде бега и прицела держатся, пока вы держите клавишу.", "One press runs everything together. Actions like running and aiming last while you hold the key.");
        Steps.ItemsSource = _steps.Select((c, i) => new Step(i, BindCatalog.Explain(c, _ru) ?? c, T("убрать", "remove"))).ToList();
    }

    private void ShowAll() => AllKeys.ItemsSource = Current().Where(b => !b.Key.StartsWith("pad_", StringComparison.Ordinal))
        .Select(b => new KeyRow(b.Key, Keys.Display(b.Key, _ru), b.Command, BindCatalog.Explain(b.Command, _ru), !BindCatalog.IsEssential(b.Command), T("Убрать", "Remove")))
        .ToList();

    // ================================================================== writing

    private void Commit(Dictionary<string, string> changes, string ru, string en)
    {
        if (_binder is null) return;
        try
        {
            bool running = ProcessGuard.IsRustRunning();
            _binder.Change(changes, running);
            if (running) _say("Rust запущен. Бинд заработает, когда вы выйдете из игры и зайдёте снова.", "Rust is running. The bind starts working after you quit the game and start it again.");
            else _say(ru, en);
        }
        catch (Exception ex) { _fail(ex); }
        _changed();
        Refresh(_ru);
    }

    private void Assign_Click(object sender, RoutedEventArgs e)
    {
        string cmd = Command();
        if (cmd.Length == 0) return;
        string k = Keys.Display(_key, _ru);
        Commit(new() { [_key] = cmd }, $"Назначено на {k}. Заработает при следующем запуске Rust.", $"Assigned to {k}. Works from the next Rust start.");
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Remove(_key);
    private void AllKeys_Remove(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is KeyRow r) Remove(r.Key); }

    /// <summary>Gives the key back to what it did before RustTune, if we know it.</summary>
    private void Remove(string key)
    {
        string k = Keys.Normalize(key), before = _binder?.Journal.IsOurs(k, _file?.Get(k) ?? "") == true ? _binder.Journal.BeforeOf(k) ?? "" : "";
        if (_binder?.Journal.Pending.ContainsKey(k) == true) before = _file?.Get(k) ?? "";
        Commit(new() { [k] = before }, $"Бинд на {Keys.Display(k, _ru)} убран.", $"The bind on {Keys.Display(k, _ru)} is removed.");
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_binder is null) return;
        try
        {
            var back = _binder.UndoAll();
            foreach (var k in _binder.Journal.Pending.Keys.ToList()) back.TryAdd(k, _file?.Get(k) ?? "");
            Commit(back, "Бинды возвращены как были до RustTune.", "Binds are back to how they were before RustTune.");
        }
        catch (Exception ex) { _fail(ex); }
    }
}
