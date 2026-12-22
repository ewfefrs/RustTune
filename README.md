# RustTune

![RustTune](docs/screenshot.png)

[Русский](#русский) · [English](#english)

## Русский

Бесплатная программа, которая настраивает графику Rust ради FPS и показывает на записи из игры, что при этом меняется.

**[Скачать RustTune.exe](https://github.com/ewfefrs/RustTune/releases/latest)** (Windows 10 и 11, 64 бита, установка не нужна)

- 18 настроек с переключателями. У каждой написано, что это и что вы заметите.
- Два готовых набора. Для них измерен прирост и снято сравнение «было / стало».
- Бинды: 16 готовых (автобег, приближение, журнал боя и другие), быстрый крафт с выбором предмета по иконке и свой бинд из нескольких действий. Видно, какая клавиша занята и чем.
- Удобство: 11 скрытых настроек и мелочей. Камера не качается, нет красной пелены при ранении, нет подсказок и ошибок поверх игры, быстрый крафт без паузы.
- Замер FPS: Rust прогоняет свой бенчмарк, RustTune читает результат и показывает, что настройки дали именно у вас.
- «Вернуть как было» возвращает то, что поменял RustTune. Ваши собственные настройки остаются.
- Если Rust запущен, изменения применятся, когда вы из него выйдете: игра перезаписывает свой файл при закрытии.
- Изначальные настройки: при первом запуске запоминаются файлы настроек, бинды, избранные серверы, параметры запуска Steam, план питания и выбор видеокарты. Видно, что с тех пор изменилось, и всё это возвращается одной кнопкой.
- Перед каждым изменением сохраняется копия `client.cfg` или `keys.cfg`.

### Замеры

| | «Высокие» | Рекомендуемый | Максимум FPS |
|---|---|---|---|
| FPS в мире | 83 | 117 | 122 |
| Кадр у видеокарты, мс | 11,7 | 7,7 | 7,0 |

Ryzen 5 5600G, RTX 3060, 1920×1080, сборка игры 133287. Встроенный бенчмарк Rust `client.benchmark BiomeBenchmark`, 45 точек, по одному прогону на набор. Эталон снят в другом запуске игры, поэтому цифры приблизительные.

В рейде на сто человек (`BaseRaidBenchmark`) всё упирается в процессор: «Максимум FPS» разгрузил видеокарту примерно на четверть, но FPS остался в пределах погрешности.

Видео пока есть у обоих наборов, теней и травы. Отдельные настройки по одной не измерены.

### Вопросы

**Забанят ли за это?** RustTune меняет только `client.cfg`, `keys.cfg` и, если вы попросите, параметр запуска `-high` в Steam. Память и файлы игры он не трогает. Это не чит, но обещать что-либо за Facepunch мы не можем.

**Windows предупреждает о неизвестном издателе.** Файл не подписан сертификатом. Код открыт, программу можно собрать самому.

**Настройка серая.** В вашей версии Rust её нет.

Ошибки и идеи: bronlowfred@gmail.com или [Issues](https://github.com/ewfefrs/RustTune/issues). Файл с ошибками лежит в `%LOCALAPPDATA%\RustTune\error.log`.

RustTune бесплатный. Если хочется поблагодарить, оставить пожелание или что-нибудь подарить, вот [профиль автора в Steam](https://steamcommunity.com/profiles/76561199578347302/).

## English

A free program that tunes Rust's graphics for FPS and shows, in footage from the game, what changes.

**[Download RustTune.exe](https://github.com/ewfefrs/RustTune/releases/latest)** (Windows 10 and 11, 64-bit, no installation)

- 18 settings with switches, each with a note on what it is and what you will notice.
- Two presets with a measured gain and a before/after comparison.
- Binds: 16 ready-made ones (auto-run, zoom, combat log and more), quick craft picked by item icon, and your own bind built from several actions. It shows which keys are taken and by what.
- Comfort: 11 hidden settings and small annoyances. Steady camera, no red overlay when hurt, no tips or errors over the game, quick craft without the pause.
- Measure: Rust runs its own benchmark, RustTune reads the result and shows what the settings gave on your computer.
- "Undo everything" puts back what RustTune changed. Your own settings stay.
- If Rust is running, changes apply when you quit it, because the game rewrites its file on exit.
- Original settings: the first start saves the settings files, binds, favourite servers, Steam launch options, power plan and graphics card choice. You see what has changed since and put it back with one button.
- A copy of `client.cfg` or `keys.cfg` is saved before every change.

Measured with Rust's own benchmark on a Ryzen 5 5600G and RTX 3060 at 1920×1080: 83 FPS on High, 117 with Recommended, 122 with Maximum FPS. One run per preset, reference from a different game session, so the numbers are approximate. In a hundred-player raid the processor is the limit and FPS stayed within the measuring error.

Bugs and ideas: bronlowfred@gmail.com or [Issues](https://github.com/ewfefrs/RustTune/issues).

RustTune is free. If you would like to say thanks, leave a wish or send a gift, here is [the author's Steam profile](https://steamcommunity.com/profiles/76561199578347302/).

### Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet test
dotnet publish src/RustTune.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
```

A setting is one entry in `src/RustTune.Core/TweakCatalog.cs`; its clip goes to `src/RustTune.App/Clips/<id>.mp4` and `.jpg`, "before" on top and "after" below.

MIT license. Not affiliated with Facepunch Studios or Valve. Game footage belongs to Facepunch Studios.
