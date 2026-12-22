using System.Text.Json;
using System.Text.RegularExpressions;

namespace RustTune.Core;

/// <summary>
/// Rust's keys.cfg: lines of the form <c>bind key commands</c>. Only the bind that is changed is touched;
/// comments, order, line endings and everything else stay as they were.
/// </summary>
public sealed class BindsFile
{
    private static readonly Regex LineRx = new(@"^\s*bind\s+(?<key>\S+)\s+(?<cmd>.*\S)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly List<string> _lines;
    private readonly string _eol;
    private readonly bool _bom;

    private BindsFile(List<string> lines, string eol, bool bom) { _lines = lines; _eol = eol; _bom = bom; }

    public static BindsFile Load(string path) => Parse(SafeFile.ReadAllBytes(path));

    public static BindsFile Parse(byte[] bytes)
    {
        var (text, bom) = SafeFile.Decode(bytes, "keys.cfg");
        return new BindsFile(text.Split('\n').Select(l => l.TrimEnd('\r')).ToList(), text.Contains("\r\n") || text.Length == 0 ? "\r\n" : "\n", bom);
    }

    public byte[] ToBytes() => SafeFile.Encode(string.Join(_eol, _lines), _bom);

    /// <summary>All binds in file order. If a key is bound twice the game uses the last one.</summary>
    public IReadOnlyList<(string Key, string Command)> All =>
        _lines.Select(l => LineRx.Match(l)).Where(m => m.Success).Select(m => (m.Groups["key"].Value, m.Groups["cmd"].Value)).ToList();

    public string? Get(string key)
    {
        int i = Find(key);
        return i < 0 ? null : LineRx.Match(_lines[i]).Groups["cmd"].Value;
    }

    public void Set(string key, string command)
    {
        if (!Keys.IsValid(key)) throw new ArgumentException("Unknown key: " + key, nameof(key));
        command = command.Trim();
        if (command.Length == 0 || command.Any(char.IsControl)) throw new ArgumentException("The command must be one non-empty line.", nameof(command));
        int i = Find(key);
        if (i >= 0) { _lines[i] = $"bind {LineRx.Match(_lines[i]).Groups["key"].Value} {command}"; return; }
        int last = _lines.FindLastIndex(l => LineRx.IsMatch(l));
        _lines.Insert(last + 1, $"bind {key} {command}");
    }

    public void Remove(string key)
    {
        for (int i = Find(key); i >= 0; i = Find(key)) _lines.RemoveAt(i);
    }

    private int Find(string key)
    {
        string k = Keys.Normalize(key);
        return _lines.FindLastIndex(l => LineRx.Match(l) is { Success: true } m && Keys.Normalize(m.Groups["key"].Value) == k);
    }
}

/// <summary>Key names as Rust writes them: f3, numpad5, mouse3, [leftctrl+x].</summary>
public static class Keys
{
    private static readonly HashSet<string> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        "space", "enter", "tab", "backspace", "insert", "delete", "home", "end", "pageup", "pagedown", "capslock",
        "leftshift", "rightshift", "leftctrl", "rightctrl", "leftalt", "rightalt", "uparrow", "downarrow", "leftarrow", "rightarrow",
        "minus", "equals", "leftbracket", "rightbracket", "semicolon", "quote", "backquote", "comma", "period", "slash", "backslash",
        "numpadenter", "numpadplus", "numpadminus", "numpadmultiply", "numpaddivide", "numpadperiod",
        "mousewheelup", "mousewheeldown",
    };
    private static readonly string[] ModifierOrder = { "leftctrl", "rightctrl", "leftshift", "rightshift", "leftalt", "rightalt" };

    public static bool IsModifier(string k) => ModifierOrder.Contains(k, StringComparer.OrdinalIgnoreCase);

    private static bool IsSingle(string k) =>
        Named.Contains(k) || Regex.IsMatch(k, "^([a-z0-9]|f([1-9]|1[0-9]|2[0-4])|numpad[0-9]|mouse[0-9])$", RegexOptions.IgnoreCase);

    public static bool IsValid(string key)
    {
        var p = Parts(key);
        return p.Length switch { 0 => false, 1 => IsSingle(p[0]), _ => key.StartsWith('[') && key.EndsWith(']') && p.All(IsSingle) && p.Distinct().Count() == p.Length };
    }

    /// <summary>[x+LeftControl] and [leftctrl+x] are the same bind.</summary>
    public static string Normalize(string key) => Join(Parts(key));

    private static string[] Parts(string key) =>
        key.Trim('[', ']').ToLowerInvariant().Split('+', StringSplitOptions.RemoveEmptyEntries)
           .Select(p => p.Replace("leftcontrol", "leftctrl").Replace("rightcontrol", "rightctrl")).ToArray();

    public static string Join(params string[] parts)
    {
        var sorted = parts.OrderBy(p => Array.IndexOf(ModifierOrder, p) is var i && i >= 0 ? i : 99).ThenBy(p => p, StringComparer.Ordinal).ToArray();
        return sorted.Length == 1 ? sorted[0] : "[" + string.Join("+", sorted) + "]";
    }

    /// <summary>For people: "Ctrl + X", "Num 5", "Mouse 4".</summary>
    public static string Display(string key, bool ru)
    {
        string One(string k) => k switch
        {
            "leftctrl" => "Ctrl", "rightctrl" => ru ? "Правый Ctrl" : "Right Ctrl", "leftshift" => "Shift", "rightshift" => ru ? "Правый Shift" : "Right Shift",
            "leftalt" => "Alt", "rightalt" => ru ? "Правый Alt" : "Right Alt", "space" => ru ? "Пробел" : "Space",
            "uparrow" => "↑", "downarrow" => "↓", "leftarrow" => "←", "rightarrow" => "→",
            "minus" => "-", "equals" => "=", "leftbracket" => "[", "rightbracket" => "]", "semicolon" => ";", "quote" => "'", "backquote" => "`",
            "comma" => ",", "period" => ".", "slash" => "/", "backslash" => "\\",
            "mousewheelup" => ru ? "Колесо вверх" : "Wheel up", "mousewheeldown" => ru ? "Колесо вниз" : "Wheel down",
            "mouse0" => ru ? "Левая кнопка мыши" : "Left mouse", "mouse1" => ru ? "Правая кнопка мыши" : "Right mouse", "mouse2" => ru ? "Нажатие колеса" : "Wheel click",
            "mouse3" => ru ? "Боковая кнопка 1" : "Side button 1", "mouse4" => ru ? "Боковая кнопка 2" : "Side button 2",
            "pageup" => "Page Up", "pagedown" => "Page Down", "capslock" => "Caps Lock",
            "numpadplus" => "Num +", "numpadminus" => "Num -", "numpadmultiply" => "Num *", "numpaddivide" => "Num /", "numpadperiod" => "Num .", "numpadenter" => "Num Enter",
            _ when k.StartsWith("numpad") => "Num " + k[6..],
            _ => k.Length == 1 || k[0] == 'f' && k.Length <= 3 ? k.ToUpperInvariant() : char.ToUpperInvariant(k[0]) + k[1..],
        };
        return string.Join(" + ", Parts(Normalize(key)).Select(One));
    }
}

public enum BindGroup { Move, Fight, View, Items }

/// <param name="Command">Command text; {fov}, {sens}, {halfsens}, {volume} are filled from the player's settings.</param>
/// <param name="Suggested">Key offered first; a free one is chosen if it is taken.</param>
public sealed record ReadyBind(string Id, BindGroup Group, Loc Title, Loc What, string Command, string Suggested);

public static class BindCatalog
{
    public static readonly IReadOnlyDictionary<BindGroup, Loc> Groups = new Dictionary<BindGroup, Loc>
    {
        [BindGroup.Move] = new("Движение", "Movement"), [BindGroup.Fight] = new("Бой", "Fighting"),
        [BindGroup.View] = new("Обзор и звук", "View and sound"), [BindGroup.Items] = new("Предметы и карта", "Items and map"),
    };

    public static IReadOnlyList<ReadyBind> All { get; } = new ReadyBind[]
    {
        new("autorun", BindGroup.Move, new("Автобег", "Auto-run"),
            new("Персонаж бежит сам, руки свободны. Второе нажатие останавливает.", "Your character runs by itself. Press again to stop."),
            "buttons.forward;buttons.sprint", "end"),
        new("crouch", BindGroup.Move, new("Присесть и остаться", "Stay crouched"),
            new("Одно нажатие вместо удержания Ctrl. Второе поднимает.", "One press instead of holding Ctrl. Press again to stand up."),
            "buttons.duck", "capslock"),
        new("duckjump", BindGroup.Move, new("Прыжок с подгибом", "Crouch jump"),
            new("Прыжок и присед одной клавишей: проще запрыгнуть в окно или на ящик.", "Jump and crouch on one key, for windows and boxes."),
            "+jump;+duck", "mouse4"),
        new("autohit", BindGroup.Move, new("Бить без остановки", "Keep hitting"),
            new("Персонаж сам машет киркой или топором, пока не нажмёте ещё раз. На некоторых серверах фарм без участия игрока запрещён, проверьте правила.",
                "Keeps swinging the pickaxe or hatchet until you press again. Some servers forbid farming while away, so check their rules."),
            "buttons.attack", "numpad0"),

        new("zoom", BindGroup.Fight, new("Приближение, пока держите", "Zoom while held"),
            new("Сужает угол обзора до 70, и дальние цели становятся крупнее. Отпустили — вернулся ваш обычный угол.",
                "Narrows the field of view to 70, so distant targets look bigger. Release to go back to your usual view."),
            "+meta.if_true \"graphics.fov 70\";+meta.if_false \"graphics.fov {fov}\"", "leftalt"),
        new("slowaim", BindGroup.Fight, new("Медленная мышь, пока держите", "Slow mouse while held"),
            new("Чувствительность вдвое ниже для точного выстрела. Отпустили — всё как было.",
                "Half the sensitivity for a precise shot. Release and it is back to normal."),
            "+meta.if_true \"input.sensitivity {halfsens}\";+meta.if_false \"input.sensitivity {sens}\"", "mouse3"),
        new("combatlog", BindGroup.Fight, new("Журнал боя", "Combat log"),
            new("Открывает консоль с последними попаданиями: кто, чем, с какого расстояния. Сервер показывает журнал с задержкой.",
                "Opens the console with the latest hits: who, with what, from what distance. Servers show it with a delay."),
            "client.consoletoggle;console.clear;combatlog", "f3"),
        new("crosshair", BindGroup.Fight, new("Убрать и вернуть прицел", "Hide and show the crosshair"),
            new("Прячет игровой прицел. Удобно, если точку рисует монитор.", "Hides the game's crosshair. Handy if your monitor draws its own."),
            "~client.crosshair false;client.crosshair true", "f4"),

        new("hud", BindGroup.View, new("Спрятать интерфейс", "Hide the interface"),
            new("Убирает полоски, ячейки и подсказки для чистого скриншота. Второе нажатие возвращает.",
                "Removes bars, slots and hints for a clean screenshot. Press again to bring them back."),
            "~graphics.hud false;graphics.hud true", "f9"),
        new("quiet", BindGroup.View, new("Приглушить игру", "Turn the game down"),
            new("Звуки игры становятся тише, голоса остаются. Спасает в вертолёте и рядом с карьером.",
                "Game sounds get quieter, voices stay. A relief in a helicopter or next to a quarry."),
            "~audio.game 0.15;audio.game {volume}", "f10"),
        new("voices", BindGroup.View, new("Выключить голоса", "Mute voices"),
            new("Глушит голосовой чат всех вокруг. Второе нажатие включает обратно.", "Silences everyone's voice chat. Press again to hear them."),
            "~audio.voices 0;audio.voices 1", "f11"),

        new("dropstack", BindGroup.Items, new("Выбросить всю стопку", "Drop the whole stack"),
            new("Выбрасывает то, что в руках, целиком, без инвентаря.", "Drops everything in your hand without opening the inventory."),
            "+dropitemstack", "backspace"),
        new("pick", BindGroup.Items, new("Взять в руки то, на что смотрю", "Take what I am looking at"),
            new("Смотрите на стену или ящик, нажимаете, и такой же предмет из инвентаря оказывается в руках.", "Look at a wall or a box, press, and the same item from your inventory is in your hand."),
            "inventory.selectitem", "mouse2"),
        new("mark", BindGroup.Items, new("Отметить место на карте", "Mark this spot"),
            new("Ставит метку там, где вы стоите. Пригодится для тайника или трупа.", "Puts a map marker where you stand, for a stash or a body."),
            "+markcurrentpos", "numpad7"),
        new("kill", BindGroup.Items, new("Быстрая смерть", "Kill yourself"),
            new("Команда kill одним сочетанием, чтобы возродиться на спальнике. Лучше ставить с Ctrl: случайно не нажмёте.",
                "The kill command on one shortcut, to respawn at a sleeping bag. Use Ctrl with it so you do not press it by accident."),
            "kill", "[leftctrl+delete]"),
        new("leave", BindGroup.Items, new("Выйти с сервера", "Leave the server"),
            new("Сразу отключает от сервера. Персонаж останется спать там, где стоял.", "Disconnects at once. Your character stays asleep where it stood."),
            "client.disconnect", "[leftctrl+end]"),
    };

    /// <summary>Actions offered in the builder.</summary>
    public static IReadOnlyList<(Loc Name, string Command)> Actions { get; } = new (Loc, string)[]
    {
        (new("Вперёд", "Forward"), "+forward"), (new("Бег", "Sprint"), "+sprint"), (new("Прыжок", "Jump"), "+jump"), (new("Присесть", "Crouch"), "+duck"),
        (new("Удар или выстрел", "Attack"), "+attack"), (new("Прицелиться", "Aim"), "+attack2"), (new("Перезарядка", "Reload"), "+reload"), (new("Использовать", "Use"), "+use"),
        (new("Фонарик или мод оружия", "Light or weapon mod"), "lighttoggle"), (new("Режим огня", "Fire mode"), "+firemode"), (new("Убрать предмет из рук", "Holster"), "+holsteritem"),
        (new("Ячейка 1", "Slot 1"), "+slot1"), (new("Ячейка 2", "Slot 2"), "+slot2"), (new("Ячейка 3", "Slot 3"), "+slot3"), (new("Ячейка 4", "Slot 4"), "+slot4"), (new("Ячейка 5", "Slot 5"), "+slot5"), (new("Ячейка 6", "Slot 6"), "+slot6"),
        (new("Карта", "Map"), "+map"), (new("Инвентарь", "Inventory"), "inventory.toggle"), (new("Крафт", "Crafting"), "inventory.togglecrafting"), (new("Жесты", "Gestures"), "+gestures"), (new("Голос", "Voice"), "+voice"), (new("Метка (пинг)", "Ping"), "+ping"),
        (new("Выбросить один предмет", "Drop one"), "+dropitemsingle"), (new("Выбросить стопку", "Drop stack"), "+dropitemstack"),
        (new("Бежать вперёд без удержания", "Forward, no hold"), "buttons.forward"), (new("Бег без удержания", "Sprint, no hold"), "buttons.sprint"), (new("Удар без удержания", "Attack, no hold"), "buttons.attack"), (new("Присед без удержания", "Crouch, no hold"), "buttons.duck"),
        (new("Скрыть интерфейс", "Interface off"), "graphics.hud false"), (new("Показать интерфейс", "Interface on"), "graphics.hud true"),
        (new("Звук игры тише", "Game sound low"), "audio.game 0.15"), (new("Звук игры громче", "Game sound full"), "audio.game 1"),
    };

    /// <summary>Commands every player needs: warn harder before replacing them.</summary>
    public static bool IsEssential(string command) =>
        Regex.IsMatch(command, @"(^|;)\s*\+(forward|backward|left|right|jump|attack2?|use|reload|slot[1-6]|voice)\b|inventory\.toggle\b|chat\.open|consoletoggle");

    /// <summary>What a command does in plain words, as far as we know it.</summary>
    public static string? Explain(string command, bool ru)
    {
        string c = command.Trim();
        if (All.FirstOrDefault(b => !b.Command.Contains('{') && b.Command == c) is { } r) return r.Title.Get(ru);
        if (Regex.Match(c, @"^craft\.add (-?\d+) (\d+)$").Success) return ru ? "Быстрый крафт" : "Quick craft";
        if (Regex.Match(c, @"^swaptoseat (\d)$") is { Success: true } s) return (ru ? "Пересесть на место " : "Move to seat ") + (int.Parse(s.Groups[1].Value) + 1);
        var parts = c.TrimStart('~').Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Known.TryGetValue(p, out var l) ? l.Get(ru) : Actions.FirstOrDefault(a => a.Command == p).Name?.Get(ru)).ToList();
        return parts.Count > 0 && parts.All(p => p is not null) ? string.Join(", ", parts.Select((p, i) => i == 0 ? p! : char.ToLower(p![0]) + p[1..]).Distinct()) : null;
    }

    private static readonly Dictionary<string, Loc> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["+backward"] = new("Назад", "Backward"), ["+left"] = new("Влево", "Left"), ["+right"] = new("Вправо", "Right"), ["+attack3"] = new("Дополнительный удар", "Alternate attack"),
        ["+altlook"] = new("Осмотреться", "Free look"), ["+hoverloot"] = new("Быстро забрать", "Quick loot"), ["+focusmap"] = new("Карта на себя", "Centre map"), ["+pets"] = new("Команды питомцу", "Pet commands"),
        ["chat.open"] = new("Чат", "Chat"), ["clan.toggleclan"] = new("Клан", "Clan"), ["inventory.examineheld"] = new("Осмотреть предмет", "Inspect item"), ["swapseats"] = new("Пересесть", "Swap seats"),
        ["+invprev"] = new("Предыдущая ячейка", "Previous slot"), ["+invnext"] = new("Следующая ячейка", "Next slot"), ["+nextskin"] = new("Следующий скин", "Next skin"), ["+prevskin"] = new("Предыдущий скин", "Previous skin"),
        ["+snapping"] = new("Привязка при стройке", "Snap while building"), ["+zoomincrease"] = new("Прицел ближе", "Scope in"), ["+zoomdecrease"] = new("Прицел дальше", "Scope out"), ["openreport"] = new("Жалоба", "Report"),
        ["inventory.swaphotbar"] = new("Поменять ряд быстрых ячеек", "Swap hotbar row"), ["+wireslackup"] = new("Провод свободнее", "More wire slack"), ["+wireslackdown"] = new("Провод туже", "Less wire slack"), ["+compass"] = new("Компас", "Compass"), ["kill"] = new("Быстрая смерть", "Kill yourself"),
    };
}

/// <summary>An item from the player's own copy of the game (Bundles\items).</summary>
public sealed record CraftItem(int Id, string ShortName, string Name, string IconPath, int Amount)
{
    public string Command(int amount) => $"craft.add {Id} {Math.Clamp(amount, 1, 9999)}";
}

public static class CraftItems
{
    // short name, sensible amount, Russian name. Ids and icons come from the installed game, so they always match it.
    private static readonly (string Short, int Amount, string Ru)[] List =
    {
        ("bandage", 3, "Бинт"), ("syringe.medical", 2, "Медицинский шприц"), ("largemedkit", 1, "Большая аптечка"),
        ("ammo.rifle", 30, "Патроны 5.56"), ("ammo.pistol", 30, "Пистолетные патроны"), ("ammo.shotgun", 10, "Картечь 12 калибра"), ("arrow.wooden", 10, "Деревянные стрелы"), ("ammo.rocket.basic", 1, "Ракета"),
        ("ammo.rifle.explosive", 10, "Разрывные 5.56"), ("explosive.satchel", 1, "Сумка с зарядом"), ("grenade.beancan", 1, "Граната из банки"), ("grenade.f1", 1, "Граната F1"), ("explosive.timed", 1, "C4"),
        ("gunpowder", 100, "Порох"), ("lowgradefuel", 20, "Топливо низкого качества"), ("explosives", 1, "Взрывчатка"),
        ("barricade.wood.cover", 1, "Деревянное укрытие"), ("ladder.wooden.wall", 1, "Лестница"), ("door.hinged.metal", 1, "Железная дверь"), ("lock.code", 1, "Кодовый замок"), ("sleepingbag", 1, "Спальный мешок"),
        ("building.planner", 1, "План строительства"), ("hammer", 1, "Киянка"), ("cupboard.tool", 1, "Шкаф"), ("stonehatchet", 1, "Каменный топор"), ("stone.pickaxe", 1, "Каменная кирка"), ("spear.wooden", 1, "Деревянное копьё"), ("bow.hunting", 1, "Охотничий лук"), ("torch", 1, "Факел"),
    };

    public static List<CraftItem> Load(string gameDir, bool ru)
    {
        var result = new List<CraftItem>();
        string dir = Path.Combine(gameDir, "Bundles", "items");
        foreach (var (s, amount, name) in List)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, s + ".json")));
                result.Add(new CraftItem(doc.RootElement.GetProperty("itemid").GetInt32(), s, ru ? name : doc.RootElement.GetProperty("Name").GetString() ?? s, Path.Combine(dir, s + ".png"), amount));
            }
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or FormatException or UnauthorizedAccessException) { /* not in this version of the game */ }
        }
        return result;
    }
}

/// <summary>Changes binds with a backup, a journal for undo and the same "wait until Rust closes" queue as the graphics settings.</summary>
public sealed class Binder
{
    public string KeysPath { get; }
    public ChangeJournal Journal { get; }
    private readonly BackupService _backups;

    public Binder(string keysPath, BackupService backups, ChangeJournal journal) { KeysPath = keysPath; _backups = backups; Journal = journal; }

    public BindsFile Load() => BindsFile.Load(KeysPath);

    /// <summary>The command the key has, or will have once Rust closes. Null = free.</summary>
    public string? Effective(BindsFile f, string key) =>
        Journal.Pending.TryGetValue(Keys.Normalize(key), out var p) ? (p.Length == 0 ? null : p) : f.Get(key);

    /// <summary>All binds including queued ones.</summary>
    public List<(string Key, string Command)> EffectiveAll(BindsFile f)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, c) in f.All) d[Keys.Normalize(k)] = c;
        foreach (var (k, c) in Journal.Pending) if (c.Length == 0) d.Remove(k); else d[k] = c;
        return d.Select(x => (x.Key, x.Value)).ToList();
    }

    public string? KeyOf(BindsFile f, string command) => EffectiveAll(f).Where(b => b.Command == command).Select(b => b.Key).FirstOrDefault();

    /// <summary>An empty command removes the bind.</summary>
    public void Change(IReadOnlyDictionary<string, string> changes, bool gameRunning)
    {
        if (gameRunning)
        {
            var now = Load();
            foreach (var (key, cmd) in changes)
            {
                string k = Keys.Normalize(key);
                if ((now.Get(k) ?? "") == cmd) Journal.Pending.Remove(k); else Journal.Pending[k] = cmd;
            }
            Journal.Save();
            return;
        }
        SafeFile.WithRetry(() => { Write(changes); return true; });
    }

    private void Write(IReadOnlyDictionary<string, string> changes)
    {
        var f = Load();
        var todo = changes.Select(c => (Key: Keys.Normalize(c.Key), Before: f.Get(c.Key) ?? "", After: c.Value.Trim())).Where(c => c.Before != c.After).ToList();
        if (todo.Count == 0) return;
        foreach (var c in todo) { if (c.After.Length == 0) f.Remove(c.Key); else f.Set(c.Key, c.After); }
        _backups.Create(KeysPath, "binds");
        SafeFile.WriteAtomic(KeysPath, f.ToBytes());
        var check = Load();
        if (todo.Any(c => (check.Get(c.Key) ?? "") != c.After)) throw new IOException("Verification of keys.cfg failed.");
        foreach (var c in todo) Journal.Record(c.Key, c.Before, c.After);
        Journal.Save();
    }

    public void ApplyPending()
    {
        var batch = new Dictionary<string, string>(Journal.Pending);
        Journal.Pending.Clear();
        try { Change(batch, gameRunning: false); Journal.Save(); }
        catch { foreach (var (k, v) in batch) Journal.Pending.TryAdd(k, v); Journal.Save(); throw; }
    }

    /// <summary>Everything RustTune changed that the player has not changed since, back to what it was.</summary>
    public Dictionary<string, string> UndoAll()
    {
        var f = Load();
        return Journal.Entries.Where(e => Journal.IsOurs(e.Key, f.Get(e.Key) ?? "")).ToDictionary(e => e.Key, e => e.Value.Before);
    }
}
