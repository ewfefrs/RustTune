namespace RustTune.Core;

/// <summary>
/// Settings that are about comfort, not FPS. They are never part of a graphics preset,
/// and undoing graphics does not touch them (and the other way round).
/// </summary>
public static class ComfortCatalog
{
    public static readonly IReadOnlyDictionary<Category, Loc> Categories = new Dictionary<Category, Loc>
    {
        [Category.Picture] = new("Картинка", "Picture"),
        [Category.Messages] = new("Сообщения на экране", "On-screen messages"),
        [Category.Menus] = new("Меню и карта", "Menus and map"),
    };

    public static IReadOnlyList<Tweak> All { get; } = new Tweak[]
    {
        New("shake", Category.Picture,
            new("Камера не качается", "Steady camera"),
            new("Убирает покачивание при ходьбе и рывок экрана, когда в вас попали.",
                "Removes the sway while walking and the screen kick when you are hit."),
            new("Целиться после попадания спокойнее.", "Aiming after taking a hit is calmer."),
            new Setting("client.headbob", "False", "True"), new Setting("client.hurtpunch", "False", "True")),
        New("body", Category.Picture,
            new("Не показывать своё тело", "Hide your own body"),
            new("Если посмотреть вниз, вы не увидите ног и туловища.",
                "Looking down no longer shows your legs and torso."),
            new("Лут под ногами ничем не закрыт. Другие игроки видят вас как обычно.",
                "Nothing covers loot at your feet. Other players see you as usual."),
            new Setting("legs.enablelegs", "False", "True")),
        New("hurt", Category.Picture,
            new("Без красной пелены при ранении", "No red overlay when hurt"),
            new("Кровь по краям экрана больше не закрывает обзор.",
                "Blood around the screen edges no longer blocks the view."),
            new("О ранении напомнит только полоска здоровья, следите за ней.",
                "Only the health bar tells you that you are hurt, so keep an eye on it."),
            new Setting("effects.hurtoverlay", "False", "True")),
        New("strobe", Category.Picture,
            new("Без мигающего света", "No flashing lights"),
            new("Выключает стробоскопы на базах и сдерживает мигание ламп под музыку.",
                "Turns off strobe lights at bases and limits lamps that flash to music."),
            new("Стробоскопом вас больше не ослепить. Полезно и тем, кому плохо от мигания.",
                "A strobe can no longer blind you. Also helps if flashing makes you unwell."),
            new Setting("strobelight.forceoff", "True", "False"), new Setting("global.limitflashing", "True", "False")),

        New("tips", Category.Messages,
            new("Без подсказок для новичков", "No beginner tips"),
            new("Плашки в духе «нажмите E, чтобы открыть».", "Boxes such as “press E to open”."),
            new("Если играете недавно, лучше оставить.", "Better to keep them if you are new to the game."),
            new Setting("gametip.showgametips", "False", "True")),
        New("events", Category.Messages,
            new("Без уведомлений о событиях сервера", "No server event messages"),
            new("Всплывающие сообщения о событиях на карте.", "Pop-up messages about events on the map."),
            new("О событии можно и не узнать, если не смотреть на карту.",
                "You may miss an event unless you check the map."),
            new Setting("gametip.server_event_tips", "False", "True")),
        New("errors", Category.Messages,
            new("Без красных ошибок поверх игры", "No red errors over the game"),
            new("Окно с техническими ошибками игры, которое вылезает на экран.",
                "The panel with the game's technical errors that pops up on screen."),
            new("Сами ошибки по-прежнему видны в консоли по F1.", "The errors are still listed in the F1 console."),
            new Setting("console.erroroverlay", "False", "True")),

        New("craft", Category.Menus,
            new("Быстрый крафт без паузы", "Quick craft without the pause"),
            new("После каждого нажатия игра полсекунды не принимает клики в списке быстрого крафта. Пауза убирается.",
                "After each click the quick craft list ignores you for half a second. This removes the pause."),
            new("Список может сдвинуться прямо под курсором, тогда закажете не то.",
                "The list may move under the cursor, and you will queue the wrong item."),
            new Setting("inventory.quickcraft_button_delay", "0", "0.5")),
        New("radial", Category.Menus,
            new("Круговое меню по нажатию", "Radial menu on a tap"),
            new("Меню действий открывается одним нажатием и остаётся открытым. Держать клавишу не нужно.",
                "The action menu opens with one tap and stays open. No need to hold the key."),
            new("Чтобы закрыть его, нажмите клавишу ещё раз.", "Press the key again to close it."),
            new Setting("input.radial_menu_mode", "1", "0") { Literal = true }),
        New("bags", Category.Menus,
            new("Спальники не видны на карте", "No sleeping bags on the map"),
            new("Убирает с карты значки ваших спальников и кроватей.", "Removes your sleeping bag and bed icons from the map."),
            new("Удобно, если вы стримите или показываете экран: по карте не найти базу.",
                "Useful when you stream or share your screen: the map does not give your base away."),
            new Setting("client.showsleepingbagsonmap", "False", "True")),
        New("menu", Category.Menus,
            new("60 FPS в главном меню", "60 FPS in the main menu"),
            new("В меню игра рисует столько кадров, сколько может, и зря греет видеокарту.",
                "In the menu the game draws as many frames as it can and heats the graphics card for nothing."),
            new("Тише и прохладнее, пока вы ждёте в меню. На сервере ничего не меняется.",
                "Quieter and cooler while you wait in the menu. Nothing changes on a server."),
            new Setting("fps.limitinmenu", "True", "False"), new Setting("fps.menulimit", "60", "0") { Literal = true }),
    };

    private static readonly HashSet<string> Keys = new(All.SelectMany(t => t.Settings).Select(s => s.Key), StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the game setting belongs to this page and not to graphics.</summary>
    public static bool Owns(string key) => Keys.Contains(key);

    private static Tweak New(string id, Category c, Loc title, Loc what, Loc notice, params Setting[] s) =>
        new(id, c, Preset.Maximum, title, what, notice, s);
}
