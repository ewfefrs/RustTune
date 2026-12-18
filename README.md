# RustTune

**Free, open-source optimizer for the game Rust (Facepunch) on Windows.**
**Бесплатный open-source оптимизатор для игры Rust (Facepunch) на Windows.**

[English](#english) · [Русский](#русский)

---

## English

Rust is limited mostly by the CPU and RAM speed. RustTune removes avoidable work in a few clicks, and **every change is backed up and reversible**.

**Download:** grab `RustTune.exe` from [Releases](https://github.com/ewfefrs/RustTune/releases/latest) and run it. No installation needed (Windows 10/11, 64-bit).

**Feedback / bug reports:** bronlowfred@gmail.com or [GitHub Issues](https://github.com/ewfefrs/RustTune/issues). Please mention your RustTune version and, for errors, attach `%LOCALAPPDATA%\RustTune\error.log`.

### Features

| Tab | What it does |
|---|---|
| **Optimization** | A card with an on/off switch for every setting, written for normal people: what it is, why it helps, what you will notice, how much FPS it gives and how much it changes the picture. Flip a switch and it works. One-click presets (Safe / **Recommended** / Maximum FPS) and "Undo everything". If Rust is running, changes are queued and applied the moment you close the game. |
| **Game priority** | One switch that adds `-high` to Rust's launch options in Steam (your other options are kept). |
| **System check** | Power plan, Game Mode, Xbox background recording, page file, RAM, wrong-GPU problems. One-click fixes for the power plan and GPU choice. |
| **Background apps** | Closes programs from a fixed allow-list (clip recorders, Overwolf, torrent clients, …) that eat CPU/RAM while you play. Nothing outside the list is ever touched. |
| **Backups** | Every write makes a timestamped copy first. Your very first original `client.cfg` is kept forever. One-click restore. |

Languages: English and Russian (auto-detected, switchable).

### Safety, in plain words

* **No administrator rights, no telemetry, no network access of its own, no auto-updates.** (The feedback buttons only open your email app or browser.) Read the code: it is small.
* Edits **only values of lines that already exist** in `client.cfg`; lines are never added or removed, formatting and line endings are preserved byte-for-byte, writes are atomic, and the result is read back and verified.
* Steam's `localconfig.vdf` is changed with a single surgical text edit (one value or one new line) and verified by re-parsing; Steam must be closed.
* It does **not** touch the game process memory, game files or anti-cheat. It is not a cheat.
* No change without a backup (`%LOCALAPPDATA%\RustTune\backups`, newest 40 kept, plus your very first original forever).
* **It never makes a setting you chose yourself slower or "un-optimizes" it.** If your view distance is already shorter than ours, or you turned something off yourself, presets leave it alone.
* RustTune keeps a small journal of what *it* changed (value before → after). "Undo everything" puts back exactly those values and nothing you changed yourself in the game menu.
* If Rust is running, changes are queued and applied right after the game closes (and after it has finished writing its own config). The queue survives a restart of RustTune.
* Files that are not valid UTF-8 are refused rather than "repaired"; a read-only `client.cfg` stays read-only; a file briefly locked by the game is retried.
* Only one copy of RustTune runs at a time. Unexpected errors are logged to `%LOCALAPPDATA%\RustTune\error.log` instead of crashing.

### FAQ

* **Windows SmartScreen / antivirus warns about RustTune.exe.** The release is not code-signed (certificates cost money) and is a self-extracting single file, which some antivirus engines flag by habit. You can read the source and build it yourself with the commands below.
* **My changes disappeared.** Rust rewrites `client.cfg` when it closes, which is why RustTune waits for the game to close. If you change the same settings in the game menu afterwards, your in-game choice wins.
* **A card is grey.** That setting does not exist in your game version (Facepunch renames things sometimes); it is skipped.

### Honest expectations

These settings remove avoidable CPU work. They cannot turn a weak CPU into a strong one. Gains depend on your PC, the server and base size: measure with the in-game counter (`F1` → `perf 1`) before and after. The presets only use well-known Rust console variables; if a future Rust build renames one, it is simply skipped (the UI tells you).

### Build

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet test
dotnet run --project src/RustTune.App
# single-file release build
dotnet publish src/RustTune.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist
```

### Project layout

```
src/RustTune.Core   all logic (cfg editing, tweak catalog, backups, Steam, system checks) - no UI
src/RustTune.App    WPF window
tests/              xunit tests for the core
```

Adding a setting = one entry in `src/RustTune.Core/TweakCatalog.cs`. Pull requests welcome.

### License

MIT. Not affiliated with Facepunch Studios or Valve.

---

## Русский

Rust упирается в процессор и скорость памяти. RustTune за несколько кликов убирает лишнюю работу, а **любое изменение сохраняется в бэкап и откатывается**.

**Скачать:** возьмите `RustTune.exe` в [Releases](https://github.com/ewfefrs/RustTune/releases/latest) и запустите. Установка не нужна (Windows 10/11, 64-бит).

**Отзывы и ошибки:** bronlowfred@gmail.com или [GitHub Issues](https://github.com/ewfefrs/RustTune/issues). Укажите версию RustTune, а при ошибках приложите `%LOCALAPPDATA%\RustTune\error.log`.

### Возможности

| Вкладка | Что делает |
|---|---|
| **Оптимизация** | Карточка с переключателем на каждую настройку, написанная для обычных людей: что это, зачем нужно, что вы заметите, сколько даёт FPS и насколько меняет картинку. Включили переключатель — и работает. Профили в один клик (Безопасно / **Рекомендуем** / Максимум FPS) и «Вернуть как было». Если Rust запущен, изменения ставятся в очередь и применяются сразу после выхода из игры. |
| **Приоритет игры** | Один переключатель добавляет `-high` в параметры запуска Rust в Steam (остальные параметры сохраняются). |
| **Проверка системы** | План питания, игровой режим, фоновая запись Xbox, файл подкачки, ОЗУ, запуск не на той видеокарте. Исправление плана питания и выбора видеокарты в один клик. |
| **Фоновые программы** | Закрывает программы из фиксированного списка (запись клипов, Overwolf, торренты и т.д.), которые грузят процессор и память. Ничего вне списка не трогается. |
| **Бэкапы** | Перед любой записью делается копия с датой. Самый первый оригинал `client.cfg` хранится всегда. Восстановление в один клик. |

### Безопасность простыми словами

* **Без прав администратора, без телеметрии, без своего доступа в сеть, без автообновлений.** (Кнопки отзыва лишь открывают вашу почту или браузер.) Код маленький, его можно прочитать.
* Меняет **только значения уже существующих строк** `client.cfg`; строки не добавляются и не удаляются, форматирование и переводы строк сохраняются байт в байт, запись атомарная, результат читается обратно и проверяется.
* `localconfig.vdf` Steam правится одной точечной правкой текста и проверяется повторным разбором; Steam должен быть закрыт.
* **Не** трогает память процесса, файлы игры и античит. Это не чит.
* Никаких изменений без бэкапа (`%LOCALAPPDATA%\RustTune\backups`, хранятся 40 последних и навсегда — самый первый оригинал).
* **Никогда не ухудшает настройку, которую вы выставили сами.** Если у вас дальность уже меньше нашей или вы сами что-то выключили — профили это не трогают.
* RustTune ведёт маленький журнал того, что менял *он сам* (было → стало). «Вернуть как было» возвращает ровно эти значения и не трогает то, что вы меняли в меню игры.
* Если Rust запущен, изменения ставятся в очередь и применяются сразу после закрытия игры (когда она допишет свой конфиг). Очередь переживает перезапуск RustTune.
* Файлы не в UTF-8 не «чинятся», а не трогаются; `client.cfg` только для чтения остаётся только для чтения; если файл на секунду занят игрой — запись повторяется.
* Одновременно работает только одна копия RustTune. Неожиданные ошибки пишутся в `%LOCALAPPDATA%\RustTune\error.log`, а не роняют программу.

### Частые вопросы

* **SmartScreen или антивирус ругается на RustTune.exe.** Сборка не подписана сертификатом (он платный) и упакована в один файл, что некоторые антивирусы помечают по привычке. Код открыт — можно собрать самому командами ниже.
* **Мои изменения пропали.** Rust перезаписывает `client.cfg` при выходе, поэтому RustTune ждёт закрытия игры. Если потом поменять те же настройки в меню игры — победит выбор в игре.
* **Карточка серая.** Такой настройки нет в вашей версии игры (Facepunch иногда переименовывает их) — она пропускается.

### Честные ожидания

Настройки убирают лишнюю нагрузку на процессор, но слабый процессор в сильный не превратят. Результат зависит от ПК, сервера и размера базы: сравнивайте по счётчику в игре (`F1` → `perf 1`) до и после. В профилях только известные консольные переменные Rust; если в новой версии игры какая-то переименована, она просто пропускается (интерфейс об этом скажет).

### Сборка

Нужен [.NET 10 SDK](https://dotnet.microsoft.com/download). Команды — в английском разделе выше.

### Лицензия

MIT. Проект не связан с Facepunch Studios и Valve.
