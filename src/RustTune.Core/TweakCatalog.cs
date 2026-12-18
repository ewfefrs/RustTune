using System.Globalization;

namespace RustTune.Core;

/// <summary>Which way a value has to move to give more FPS.</summary>
public enum Direction
{
    /// <summary>Only the exact value counts (on/off settings).</summary>
    Exact,
    /// <summary>Smaller numbers are faster (quality, distance, counts).</summary>
    LowerIsFaster,
    /// <summary>Bigger numbers are faster (gc.buffer).</summary>
    HigherIsFaster,
}

public enum Level
{
    /// <summary>Little or no visible change, removes pure overhead.</summary>
    Safe = 1,
    /// <summary>Small visual cuts for a solid CPU gain. Recommended.</summary>
    Balanced = 2,
    /// <summary>Maximum FPS. The picture gets noticeably simpler.</summary>
    Aggressive = 3,
}

/// <param name="Key">Rust console variable as it appears in client.cfg.</param>
/// <param name="TitleEn">Short human title (English).</param>
/// <param name="TitleRu">Short human title (Russian).</param>
/// <param name="En">Plain-language explanation: what it is, why it helps, what you will notice (English).</param>
/// <param name="Ru">Plain-language explanation (Russian).</param>
/// <param name="CpuImpact">How much it helps a CPU-bound PC: 1 (little) .. 3 (a lot).</param>
/// <param name="VisualCost">How much it changes the picture: 0 (nothing) .. 3 (very visible).</param>
/// <param name="Safe">Value applied from the Safe level up (null = not part of that level).</param>
/// <param name="Balanced">Value applied from the Balanced level up.</param>
/// <param name="Aggressive">Value applied at the Aggressive level.</param>
/// <param name="Off">Stock-like value used when the switch is turned off and no better original is known.</param>
public sealed record Tweak(
    string Key, string TitleEn, string TitleRu, string En, string Ru, int CpuImpact, int VisualCost,
    string? Safe, string? Balanced, string? Aggressive, string Off)
{
    /// <summary>The lowest level this tweak belongs to (decides the group it is shown in).</summary>
    public Level Group => Safe is not null || Key == "gc.buffer" ? Level.Safe : Balanced is not null ? Level.Balanced : Level.Aggressive;

    /// <summary>The value this tweak sets at the given level, or null if it is not part of that level.</summary>
    public string? ValueFor(Level level, int ramGb)
    {
        if (Key == "gc.buffer")
            return GcBufferFor(ramGb);

        return level switch
        {
            Level.Aggressive => Aggressive ?? Balanced ?? Safe,
            Level.Balanced => Balanced ?? Safe,
            _ => Safe,
        };
    }

    /// <summary>
    /// The value a switch sets when turned on in the given mode. If the tweak is not part of that mode,
    /// its mildest optimized value is used (never jump straight to the harshest one).
    /// </summary>
    public string OnValue(Level mode, int ramGb) =>
        ValueFor(mode, ramGb) ?? ValueFor(Group, ramGb) ?? ValueFor(Level.Aggressive, ramGb)!;

    /// <summary>Every value that counts as "this optimization is on".</summary>
    public IReadOnlySet<string> OnValues(int ramGb) =>
        new[] { ValueFor(Level.Safe, ramGb), ValueFor(Level.Balanced, ramGb), ValueFor(Level.Aggressive, ramGb) }
            .Where(v => v is not null).Select(v => v!).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Derived from the catalog: if the optimized numbers are below the stock one, lower is faster.</summary>
    public Direction Direction
    {
        get
        {
            if (Key == "gc.buffer") return Direction.HigherIsFaster;
            var on = new[] { Safe, Balanced, Aggressive }.Where(v => v is not null).ToList();
            if (on.Count == 0 || !Num(Off, out double off) || !on.All(v => Num(v, out _))) return Direction.Exact;
            Num(on[0], out double first);
            return first < off ? Direction.LowerIsFaster : Direction.HigherIsFaster;
        }
    }

    public static bool Num(string? s, out double d) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);

    /// <summary>Equal as numbers ("1" == "1.0") or, otherwise, as text ignoring case ("True" == "true").</summary>
    public static bool Same(string? a, string? b)
    {
        if (a is null || b is null) return a == b;
        if (Num(a, out var x) && Num(b, out var y)) return Math.Abs(x - y) < 1e-9;
        return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when value <paramref name="a"/> gives at least as much FPS as value <paramref name="b"/>.</summary>
    public bool AtLeastAsFast(string a, string b)
    {
        if (Same(a, b)) return true;
        if (Direction == Direction.Exact || !Num(a, out var x) || !Num(b, out var y)) return false;
        return Direction == Direction.LowerIsFaster ? x <= y : x >= y;
    }

    /// <summary>
    /// The switch shows "on" when the current value is at least as fast as the mildest optimized value,
    /// so a player who already set e.g. a shorter view distance than ours is not "un-optimized" by us.
    /// </summary>
    public bool IsOn(string? current, int ramGb) =>
        current is not null && OnValues(ramGb).Any(v => AtLeastAsFast(current, v));

    /// <summary>
    /// The garbage-collector buffer should be generous but must never starve the OS,
    /// so it scales with installed RAM.
    /// </summary>
    public static string GcBufferFor(int ramGb) => ramGb switch
    {
        >= 24 => "4096",
        >= 15 => "2048",
        >= 10 => "1024",
        _ => "512",
    };
}

/// <summary>
/// The list of known-safe Rust client variables. All of them can be changed in-game too;
/// RustTune just changes them in one go, with a backup. Only keys that already exist in
/// the user's client.cfg are touched.
/// </summary>
public static class TweakCatalog
{
    public static IReadOnlyList<Tweak> All { get; } = new List<Tweak>
    {
        // ======== Group 1: pure overhead, the picture does not change ==============================
        new("gc.buffer",
            "Fewer micro-freezes", "Меньше микро-подвисаний",
            "Every few seconds the game cleans up unused memory and the picture freezes for a split second. This gives that cleanup more room (the size is chosen for your RAM), so the freezes become rarer.",
            "Раз в несколько секунд игра «убирает мусор» из памяти, и картинка на долю секунды замирает. Мы даём этой уборке больше места (размер подбирается под вашу ОЗУ), и подвисаний становится меньше.",
            3, 0, "4096", null, null, "256"),
        new("graphics.hlod",
            "Simpler far-away buildings", "Далёкие постройки проще для процессора",
            "Far-away buildings and rocks are merged into simple shapes, so the processor has far fewer separate objects to draw. Nothing changes up close.",
            "Далёкие постройки и скалы объединяются в простые формы, и процессору нужно рисовать гораздо меньше отдельных предметов. Вблизи ничего не меняется.",
            3, 0, "True", null, null, "False"),
        new("graphics.collapserenderers",
            "Glue small parts together", "Склеивание мелких деталей",
            "Objects made of many tiny parts are drawn as one piece. Fewer drawing commands means a higher FPS. The picture stays the same.",
            "Предметы из множества мелких деталей рисуются как единое целое. Меньше команд на отрисовку — выше FPS. Картинка остаётся той же.",
            2, 0, "True", null, null, "False"),
        new("graphics.aggressiveshadowlod",
            "Simple models in shadows", "Простые модели в тенях",
            "Shadows are cast by simplified versions of objects. You cannot tell the difference by eye, but the processor does less work.",
            "Тени отбрасывают упрощённые версии предметов. На глаз разницы не видно, а работы для процессора меньше.",
            2, 0, "True", null, null, "False"),
        new("graphics.aggressiveshadowlodwearable",
            "Simple clothing in shadows", "Простая одежда в тенях",
            "Same idea for the clothes and armor of players: their shadows use simpler models.",
            "То же самое для одежды и брони игроков: тени от них строятся по упрощённым моделям.",
            1, 0, "True", null, null, "False"),
        new("rgbeffects.enabled",
            "Stop RGB lighting control from the game", "Не управлять RGB-подсветкой из игры",
            "Rust can change the lights of Razer / SteelSeries keyboards and mice and spends resources on it. Turn this on to save them. Only affects those devices' lighting while you play.",
            "Rust умеет менять подсветку клавиатур и мышей Razer / SteelSeries и тратит на это ресурсы. Включите, чтобы их сэкономить. Затрагивает только подсветку этих устройств во время игры.",
            1, 0, "False", null, null, "True"),
        new("reflection.planarreflections",
            "Turn off mirror reflections", "Отключить зеркальные отражения",
            "Reflections on water and glass make the game draw the whole scene a second time, which is very heavy for the processor. Without them those surfaces look a little plainer.",
            "Отражения на воде и стекле заставляют игру рисовать всю сцену второй раз, а это очень тяжело для процессора. Без них такие поверхности выглядят чуть проще.",
            3, 1, "False", null, null, "True"),
        new("player.footikdistance",
            "Simpler footsteps of far players", "Упрощённые шаги далёких игроков",
            "Players' legs adapt to uneven ground only when they are close to you. Further away a standard walking animation is used. You will hardly notice.",
            "Ноги игроков подстраиваются под неровности земли только когда они рядом с вами. Дальше используется обычная анимация ходьбы. Вы вряд ли заметите.",
            2, 0, "10", null, "5", "30"),
        new("effects.maxgibs",
            "Fewer debris pieces", "Меньше осколков и обломков",
            "Explosions and kills throw fewer small pieces. In big fights this saves a lot of FPS.",
            "Взрывы и убийства разбрасывают меньше мелких обломков. В больших замесах это сильно спасает FPS.",
            2, 1, "100", null, "25", "1000"),
        new("grass.displacement",
            "Grass does not bend", "Трава не приминается",
            "Grass no longer bends when you or others walk through it. Looks slightly less alive, costs less.",
            "Трава больше не приминается, когда вы или другие игроки идут по ней. Выглядит чуть менее живо, зато дешевле.",
            2, 1, "False", null, null, "True"),

        // ======== Group 2: small visual cuts ========================================================
        new("tree.quality",
            "Simpler trees", "Деревья проще",
            "Trees are a huge part of everything the processor has to draw. Lowering their detail and distance gives a solid FPS gain, especially in forests.",
            "Деревья — огромная часть всего, что должен рисовать процессор. Снижение их детализации и дальности даёт хороший прирост FPS, особенно в лесу.",
            3, 2, null, "100", "50", "200"),
        new("mesh.quality",
            "Simpler models in the distance", "Модели вдали проще",
            "Objects switch to low-detail versions earlier. Up close everything looks the same, far away it is a bit blockier.",
            "Предметы раньше переключаются на версии попроще. Вблизи всё выглядит так же, вдали — чуть угловатее.",
            3, 2, null, "100", "50", "200"),
        new("particle.quality",
            "Fewer particles", "Меньше частиц",
            "Less smoke, sparks and dust in effects. Fights with lots of effects run more smoothly.",
            "Меньше дыма, искр и пыли в эффектах. Бои с множеством эффектов идут плавнее.",
            2, 1, null, "50", "25", "100"),
        new("graphics.contactshadows",
            "No tiny contact shadows", "Без мелких контактных теней",
            "Turns off the tiny extra shadows where objects touch each other or the ground. Barely visible.",
            "Отключает мелкие дополнительные тени в местах, где предметы касаются друг друга или земли. Почти незаметно.",
            1, 1, null, "False", null, "True"),

        // ======== Group 3: maximum FPS ==============================================================
        new("graphics.drawdistance",
            "Shorter view distance", "Меньше дальность прорисовки",
            "The game draws the world only up to a shorter distance. The biggest single FPS gain, and also the most visible: far objects pop in later.",
            "Мир рисуется на меньшую дальность. Самый большой прирост FPS и самая заметная потеря: далёкие объекты появляются позже.",
            3, 3, null, null, "1000", "2000"),
        new("graphics.lodbias",
            "Low-detail models sooner", "Раньше переключаться на простые модели",
            "Objects drop to their simple versions at a shorter distance. More FPS, a bit blockier mid-range.",
            "Предметы быстрее переходят на простые версии. FPS выше, на средней дальности картинка чуть угловатее.",
            2, 2, null, null, "0.5", "1"),
        new("grass.quality",
            "Much less grass", "Намного меньше травы",
            "Grass is thinned out a lot. Big gain on open fields, but you also lose grass as cover.",
            "Траву сильно прореживают. Большой прирост на открытых полях, но и укрытие в траве пропадает.",
            2, 2, null, null, "25", "100"),
        new("decor.quality",
            "Fewer small decorations", "Меньше мелких декораций",
            "Fewer small stones, plants and clutter lying around. The world looks emptier but runs faster.",
            "Меньше мелких камней, растений и мусора на земле. Мир выглядит пустее, но работает быстрее.",
            2, 2, null, null, "50", "100"),
        new("graphics.shadowlights",
            "No shadows from lamps", "Без теней от ламп",
            "Lamps, flashlights and other light sources stop casting shadows. Noticeably less work, but nights look flatter.",
            "Лампы, фонари и другие источники света перестают отбрасывать тени. Работы заметно меньше, но ночью картинка плоскее.",
            2, 2, null, null, "0", "1"),
        new("effects.ao",
            "No extra darkening in corners", "Без затемнения в складках",
            "Turns off the soft darkening in corners and gaps (ambient occlusion). Scenes look a little flatter.",
            "Отключает мягкое затемнение в углах и щелях (ambient occlusion). Сцены выглядят чуть более плоскими.",
            1, 2, null, null, "False", "True"),
        new("effects.shafts",
            "No sun rays", "Без лучей света",
            "Turns off the visible beams of sunlight through trees and clouds (god rays).",
            "Отключает видимые лучи солнца сквозь деревья и облака.",
            1, 2, null, null, "False", "True"),
        new("sss.enabled",
            "Simpler skin", "Кожа проще",
            "Turns off the soft light-through-skin effect on characters. Hard to notice in a fight.",
            "Отключает эффект просвечивания света сквозь кожу персонажей. В бою заметить трудно.",
            1, 1, null, null, "False", "True"),
        new("effects.lensdirt",
            "No dirt on the lens", "Без «грязи» на объективе",
            "Turns off the dirty-lens effect when you look at bright lights.",
            "Отключает эффект грязного объектива при взгляде на яркий свет.",
            1, 1, null, null, "False", "True"),
    };

    public static Tweak? Find(string key) =>
        All.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));
}
