# CLAUDE.md — «Сполох» (Spolokh)

Раніше гра звалася Medieval Settlement; репозиторій, solution і збірка C# лишили стару назву.

2D top-down симулятор середньовічного поселення. Godot 4 .NET + C#.
Повне ТЗ: `docs/GDD.md`. Архітектура: `docs/ARCHITECTURE.md`.
План: `docs/ROADMAP.md`. Що реально працює: `docs/STATUS.md`.

## Структура

```
src/Settlement.Core/        чистий C#: математика, ID, RNG, час, події, дефініції
src/Settlement.Simulation/  чистий C#: стан світу та ігрові системи
src/Settlement.Presentation/ чистий C#: вигляд без Godot (ізо-проєкція, тіла будівель, дані вигляду)
tests/Settlement.Tests/     xUnit-тести Core і Simulation
tools/Settlement.Balance/   замірник балансу: гравець-скрипт на багатьох картах
tools/Settlement.Pictures/  малюнки з гри для установника й сайту (PNG, ICO, BMP)
tools/release/              збірка гри для гравців: скрипт, установник Windows, ліцензії
game/                       Godot-проєкт (тільки презентація: рендер, ввід, UI)
data/defs/                  JSON-дефініції ресурсів, будівель, рецептів, технологій, рас
data/visuals/               JSON вигляду (висоти, дахи, кольори) — симуляція їх не читає
docs/                       ТЗ, архітектура, план, статус
site/                       сайт гри (звичайні HTML/CSS/JS; списки, іконки й уся вікі з даних гри)
```

## Середовище

* Godot **4.8 .NET** (не звичайна збірка без C#!), .NET SDK **10.0.405** LTS (закріплено в `global.json`).
* Target Framework усіх проєктів: **`net10.0`**, C# 14. Не знижувати TFM:
  GodotSharp 4.8 вимагає net10.0. Деталі: `docs/ARCHITECTURE.md` §9.
* Godot-проєкт: `<Project Sdk="Godot.NET.Sdk/4.8.0">`. Версія SDK повинна
  збігатися з версією редактора.
* Консольний виконуваний файл Godot (встановлено через winget):
  `%LOCALAPPDATA%\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_Microsoft.Winget.Source_8wekyb3d8bbwe\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe`
  (аліаси `godot` / `godot_console` доступні в PATH після перезапуску оболонки).

## Команди

```
dotnet build MedievalSettlement.sln          # збирає й game/
dotnet test  MedievalSettlement.sln          # unit-тести Core і Simulation
dotnet run -c Release --project tools/Settlement.Balance -- --seeds=1-40 --styles=careful,slow   # баланс їжі (стиль raider воює, --battles показує штурми; ще --days --start --soil --peaceful --csv --defs)
GODOT=<шлях> tools/release/build.sh [windows|linux]   # зібрана гра й установник у dist/ (потрібні шаблони експорту й NSIS)
dotnet run --project tools/Settlement.Pictures -- site site   # оновити сайт і вікі з data/defs (-- wiki site: лише сторінки вікі)
godot --path game                            # запустити гру
godot --path game -- --seed=777              # гра з фіксованою картою
godot --path game -- --autotest --seed=777 --shots=<папка>   # наскрізний UI-тест, код виходу 0 = успіх
godot --path game -- --bench [--shots=<папка>] [--crowd-only]  # замір FPS (рядки BENCH у виводі)
godot --path game -- --autotest --panels                      # усі панелі на трьох розмірах вікна й у трьох масштабах
godot --path game -- --autotest --bell                        # лише загиблі, поранені, дзвін і звук (~1–2 хв)
godot --path game -- --autotest --deals                       # лише угоди з фракціями (~1–2 хв)
godot --path game -- --showcase --seed=777 --shots=<папка>  # знімки біомів, переходів, доріг, будівель, людей
                                                            # (--only=buildings, people або interiors — лише їх)
godot --path game --write-movie film.avi --fixed-fps 30 -- --film --scenes=title,build   # сцени відео (STATUS, «Як зняти відео»)
```

* `godot` = консольний exe Godot (шлях вище). Перед запуском гри виконати `dotnet build`.
* Наскрізний тест (`game/src/Debug/AutoTest.cs`) керує грою лише справжніми подіями
  вводу. Нова функція в UI → додати в нього перевірку. Перед комітом він має проходити.
* Простори імен у Core: `Geometry`, `Randomness` (не `Math`/`Random`, щоб не затіняти `System`).

## Обов'язкові правила

1. **Ніякої ігрової логіки в `game/`.** Godot-шар читає стан/події симуляції й
   надсилає команди. `Settlement.Core`, `Settlement.Simulation` і `Settlement.Presentation`
   не посилаються на Godot. Залежності тільки `game → Presentation → Simulation → Core`
   (`game` читає й Simulation напряму); Simulation і Core не знають про Presentation.
2. **Детермінованість.** У симуляції заборонені `DateTime.Now`, `System.Random`
   без seed, `Guid.NewGuid()`, ітерація по `HashSet`/`Dictionary`, від порядку
   якої залежить результат, і `float`-розрахунки, що залежать від кадру.
   Використовувати RNG світу з seed і номер тіку.
3. **Час** — тільки через тіки `GameClock`. Ніякого `delta` кадру в системах.
   Кожна нова система повинна коректно поводитися на паузі та прискоренні.
4. **Дії гравця — тільки команди**, що застосовуються на початку тіку.
5. **Без хардкоду балансу.** Числа, вартості, рецепти, характеристики — у
   `data/defs/*.json`. Нові раси/будівлі/ресурси додаються даними.
6. **Системи не викликають одна одну напряму**: спільний стан, `EventBus`,
   інтерфейси. Циклічні залежності між модулями заборонені; шари Simulation
   (дані → World → Systems/Commands → Engine) перевіряє `ArchitectureTests`.
7. **Стан, що зберігається,** проєктувати серіалізовним з першого дня
   (прості дані, ID замість посилань на об'єкти).
8. **Тести:** кожна система симуляції має unit-тести; баг → спершу тест,
   що його відтворює. Перед комітом `dotnet build` і `dotnet test` зелені.
9. **Чесність статусу.** Заборонено видавати заглушки за реалізовані механіки.
   Тимчасові рішення позначаються `// TEMP:` з поясненням і записом у
   `docs/STATUS.md`. Нереалізоване — чітко "не реалізовано".
10. **Один етап за раз** (див. ROADMAP). Не починати наступний етап, поки
    критерії поточного не виконані й не перевірені.

## Git

* Гілка `main` завжди збирається і проходить тести.
* Робота над етапом/фічею — у гілці `stage-N-<назва>` або `feat/<назва>`.
* Маленькі осмислені коміти; повідомлення англійською в наказовому способі
  (`Add building collision check`). Завершений етап — тег `stage-N`.
* Не комітити `.godot/`, `bin/`, `obj/`, збереження, локальні налаштування.

## Стиль коду

* C# 14, `nullable enable`, попередження як помилки.
* Простори імен = шляхи папок (`Settlement.Simulation.Buildings`).
* Класи симуляції — без статичного змінного стану.
* Коментарі в коді — англійською; документація в `docs/` — українською.
