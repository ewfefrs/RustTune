using System.Globalization;

namespace RustTune.Core;

/// <summary>Which way a value has to move to give more FPS.</summary>
public enum Direction { Exact, LowerIsFaster, HigherIsFaster }

public enum Preset
{
    /// <summary>Everything that gives FPS without spoiling the picture.</summary>
    Recommended,
    /// <summary>Every switch on.</summary>
    Maximum,
}

public enum Category { World, Light, Screen, Fights, Picture, Messages, Menus }

public sealed record Loc(string Ru, string En)
{
    public string Get(bool ru) => ru ? Ru : En;
}

/// <param name="Key">Rust console variable, exactly as it appears in client.cfg.</param>
/// <param name="On">Value RustTune sets.</param>
/// <param name="Stock">Value of the game's own "High" preset (or the game default). Used for switching off when the player's own value is unknown.</param>
public sealed record Setting(string Key, string On, string Stock)
{
    /// <summary>The numbers are modes or limits, so "more" or "less" says nothing: only the exact value counts as on.</summary>
    public bool Literal { get; init; }

    public Direction Direction =>
        Literal || !Values.Number(On, out var on) || !Values.Number(Stock, out var stock) || on == stock ? Direction.Exact
        : on < stock ? Direction.LowerIsFaster : Direction.HigherIsFaster;

    /// <summary>True when value a gives at least as much FPS as value b.</summary>
    public bool AtLeastAsFast(string a, string b)
    {
        if (Values.Same(a, b)) return true;
        if (Direction == Direction.Exact || !Values.Number(a, out var x) || !Values.Number(b, out var y)) return false;
        return Direction == Direction.LowerIsFaster ? x <= y : x >= y;
    }

    /// <summary>The player's value counts as "on" when it is at least as fast as ours.</summary>
    public bool IsOn(string current) => AtLeastAsFast(current, On);
}

public static class Values
{
    public static bool Number(string? s, out double d) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d);

    /// <summary>Equal as numbers ("1" == "1.0") or as text ignoring case ("True" == "true").</summary>
    public static bool Same(string? a, string? b)
    {
        if (a is null || b is null) return a == b;
        if (Number(a, out var x) && Number(b, out var y)) return Math.Abs(x - y) < 1e-6;
        return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>One switch in the list. It may change several related game settings at once.</summary>
/// <param name="Id">Stable id: also the name of the comparison clip and of the measurement.</param>
/// <param name="What">What the setting is and why it costs FPS.</param>
/// <param name="Notice">What the player will see after switching it on.</param>
public sealed record Tweak(
    string Id, Category Category, Preset From, Loc Title, Loc What, Loc Notice, params Setting[] Settings);

public static class TweakCatalog
{
    public static readonly IReadOnlyDictionary<Category, Loc> Categories = new Dictionary<Category, Loc>
    {
        [Category.World] = new("Мир", "World"),
        [Category.Light] = new("Небо, свет и тени", "Sky, light and shadows"),
        [Category.Screen] = new("Экранные эффекты", "Screen effects"),
        [Category.Fights] = new("Бои, погода, люди", "Fights, weather, players"),
    };

    public static IReadOnlyList<Tweak> All { get; } = new Tweak[]
    {
        // ---------------------------------------------------------------- world
        new("distance", Category.World, Preset.Maximum,
            new("Дальность прорисовки 1000 м", "Draw distance 1000 m"),
            new("Всё, что дальше километра, игра не рисует. На «Высоких» граница стоит на 1600 м.",
                "The game stops drawing anything past one kilometre. On High the limit is 1600 m."),
            new("Дальние горы и постройки пропадают из вида. Игроков на таком расстоянии и так не разглядеть.",
                "Distant hills and buildings disappear. You could not make out players at that range anyway."),
            new Setting("graphics.drawdistance", "1000", "1600")),
        new("trees", Category.World, Preset.Recommended,
            new("Деревья попроще", "Simpler trees"),
            new("Деревья раньше переходят на облегчённые модели, а дальние превращаются в плоские картинки.",
                "Trees switch to lighter models sooner, and far ones become flat images."),
            new("Вблизи деревья те же. На средней дистанции крона чуть грубее.",
                "Trees next to you look the same. At mid range the crowns are a little rougher."),
            new Setting("tree.quality", "50", "140"), new Setting("tree.meshes", "40", "70")),
        new("models", Category.World, Preset.Recommended,
            new("Предметы и постройки попроще", "Simpler objects and buildings"),
            new("Камни, бочки, стены и монументы раньше переходят на модели с меньшим числом полигонов.",
                "Rocks, barrels, walls and monuments switch to lower-polygon models sooner."),
            new("Мелкие детали пропадают уже в паре десятков метров.",
                "Small details vanish a few dozen metres away."),
            new Setting("mesh.quality", "50", "140")),
        new("lod", Category.World, Preset.Maximum,
            new("Детализация падает раньше", "Detail drops off sooner"),
            new("Общий множитель: на каком расстоянии любой объект меняет модель на упрощённую.",
                "A global multiplier for the distance at which any object swaps to a simpler model."),
            new("При движении заметнее, как объекты «перещёлкиваются».",
                "While moving you will notice objects popping between versions more often."),
            new Setting("graphics.lodbias", "0.5", "0.9")),
        new("grass", Category.World, Preset.Recommended,
            new("Трава реже и ближе", "Shorter-range, thinner grass"),
            new("Меньше травинок, и рисуются они только рядом с вами.",
                "Fewer blades, and they are only drawn near you."),
            new("Поля выглядят лысее, зато в траве легче заметить лут и лежащего игрока.",
                "Fields look barer, but loot and prone players are easier to spot."),
            new Setting("grass.quality", "30", "70")),
        new("decor", Category.World, Preset.Recommended,
            new("Меньше мелочи на земле", "Less clutter on the ground"),
            new("Камушки, ветки, кустики и прочий мусор, который ни на что не влияет.",
                "Pebbles, twigs, small bushes and other litter that has no gameplay effect."),
            new("Земля чище. Собираемые ресурсы не пропадают.",
                "The ground is cleaner. Resources you can pick up stay."),
            new Setting("decor.quality", "20", "70")),
        new("ground", Category.World, Preset.Recommended,
            new("Плоская земля без рельефа", "Flat ground without relief"),
            new("Отключает имитацию объёма на текстуре земли и упрощает сам ландшафт вдали.",
                "Turns off the fake depth on ground textures and simplifies distant terrain."),
            new("Песок и камни под ногами выглядят более плоскими.",
                "Sand and stones under your feet look flatter."),
            new Setting("graphics.parallax", "0", "1"), new Setting("terrain.quality", "40", "70")),

        // ---------------------------------------------------------------- light
        new("clouds", Category.Light, Preset.Recommended,
            new("Облака низкого качества", "Low-quality clouds"),
            new("Объёмные облака целиком считает видеокарта. На «Высоких» стоит третья ступень из четырёх, здесь первая.",
                "The graphics card computes the volumetric clouds. High uses step three of four, this uses step one."),
            new("Облака мягче и расплывчатее. На земле ничего не меняется.",
                "Clouds are softer and blurrier. Nothing changes on the ground."),
            new Setting("graphics.volumetric_clouds", "1", "3")),
        new("shadows", Category.Light, Preset.Recommended,
            new("Простые тени", "Simple shadows"),
            new("Тени ниже разрешением, без размытия и только в пределах 100 м вместо 600 м.",
                "Lower-resolution shadows, no soft edges, and only within 100 m instead of 600 m."),
            new("Края теней резче, вдали теней нет.",
                "Shadow edges are harder and distant shadows are gone."),
            new Setting("graphicssettings.shadowqualitypreset", "0", "2"),
            new Setting("graphicssettings.shadowmapresolution", "0", "2"),
            new Setting("graphicssettings.numshadowcascades", "2", "4"),
            new Setting("graphicssettings.shadowdistance", "100", "600"),
            new Setting("graphics.shadowmode", "2", "3"),
            new Setting("graphics.shadowlights", "1", "2"),
            new Setting("graphics.grassshadowsenabled", "False", "True")),
        new("contact", Category.Light, Preset.Recommended,
            new("Без контактных теней", "No contact shadows"),
            new("Тонкая полоска тени там, где предмет касается земли. Считается отдельным проходом по всему экрану.",
                "The thin line of shadow where an object touches the ground. It is a separate full-screen pass."),
            new("Предметы чуть слабее «стоят» на земле.",
                "Objects look slightly less grounded."),
            new Setting("graphics.contactshadows", "False", "True")),
        new("ao", Category.Light, Preset.Maximum,
            new("Без затемнения в углах", "No darkening in corners"),
            new("Ambient occlusion: мягкая тень в складках, под кустами и в углах комнат.",
                "Ambient occlusion: the soft shade in crevices, under bushes and in room corners."),
            new("Картинка площе, зато в тёмных углах базы видно лучше.",
                "The picture is flatter, but dark corners of a base are easier to see into."),
            new Setting("effects.ao", "False", "True")),
        new("water", Category.Light, Preset.Recommended,
            new("Простая вода", "Simple water"),
            new("Отключает зеркальные отражения: ради них игра рисует часть сцены второй раз.",
                "Turns off mirror reflections, for which the game draws part of the scene a second time."),
            new("Вода матовая, берег в ней не отражается.",
                "Water is matte and the shore is not mirrored in it."),
            new Setting("reflection.planarreflections", "False", "True"),
            new Setting("water.quality", "0", "2"), new Setting("water.reflections", "0", "2")),

        // ---------------------------------------------------------------- screen
        new("camera", Category.Screen, Preset.Recommended,
            new("Чистый экран", "Clean screen"),
            new("Свечение ярких мест, лучи солнца, «грязь» на линзе и затемнение по краям кадра.",
                "Glow around bright spots, sun rays, dirt on the lens and dark screen edges."),
            new("Солнце и лампы меньше слепят, края экрана светлее.",
                "The sun and lamps blind you less, and the screen edges are brighter."),
            new Setting("effects.bloom", "False", "True"), new Setting("effects.shafts", "False", "True"),
            new Setting("effects.lensdirt", "False", "True"), new Setting("effects.vignet", "False", "True")),

        // ---------------------------------------------------------------- fights
        new("debris", Category.Fights, Preset.Recommended,
            new("Меньше обломков", "Fewer debris pieces"),
            new("Каждый обломок стены или двери — отдельный предмет с физикой. В рейде их сотни.",
                "Every chunk of a wall or door is a separate object with physics. A raid makes hundreds of them."),
            new("Стены разваливаются на меньшее число кусков.",
                "Walls break into fewer pieces."),
            new Setting("effects.maxgibs", "100", "1000")),
        new("particles", Category.Fights, Preset.Recommended,
            new("Меньше дыма и искр", "Less smoke and fewer sparks"),
            new("Частицы в эффектах взрывов, костров и попаданий.",
                "Particles in explosions, campfires and hits."),
            new("Дым после взрыва жиже, сквозь него лучше видно.",
                "Smoke after an explosion is thinner and easier to see through."),
            new Setting("particle.quality", "40", "70")),
        new("rain", Category.Fights, Preset.Recommended,
            new("Простой дождь", "Simple rain"),
            new("Новая погода считает мокрые поверхности и блики в каплях. По словам разработчиков, стоит и процессора, и видеокарты.",
                "The new weather computes wet surfaces and light in the drops. By the developers' own note it costs both CPU and GPU."),
            new("В дождь поверхности не блестят. В сухую погоду разницы нет.",
                "Surfaces do not glisten in the rain. No difference in dry weather."),
            new Setting("graphics.advancedweather", "False", "True")),
        new("feet", Category.Fights, Preset.Recommended,
            new("Ноги дальних игроков без подстройки", "No foot placement for far players"),
            new("Игра подгоняет ступни каждого игрока под рельеф. Дальше 10 метров это не разглядеть.",
                "The game fits every player's feet to the terrain. Beyond 10 metres you cannot see it."),
            new("Практически ничего. Полезно там, где вокруг много людей.",
                "Practically nothing. Helps where many people are around."),
            new Setting("player.footikdistance", "10", "30")),
        new("bend", Category.Fights, Preset.Maximum,
            new("Трава не приминается", "Grass does not bend"),
            new("Трава расступается перед игроками и машинами. Без этого видеокарте чуть легче.",
                "Grass parts in front of players and vehicles. Without it the graphics card has slightly less to do."),
            new("По шевелению травы больше не заметить того, кто в ней ползёт.",
                "You can no longer spot someone crawling by the moving grass."),
            new Setting("grass.displacement", "False", "True")),
    };

    public static Tweak Get(string id) => All.First(t => t.Id == id);
}
