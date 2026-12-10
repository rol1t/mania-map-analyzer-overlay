# macOS (experimental) / macOS (экспериментально)

## Install and connect

Use macOS 12 or newer. Choose `osx-arm64` for Apple Silicon or `osx-x64` for Intel, extract the ZIP, and move `Mania Map Analyzer Overlay.app` to `/Applications`. No separate .NET runtime or WebView2 installation is required; the app uses the system WebKit engine.

## Connect osu!lazer

Use osu!lazer 2026.1115.0 or newer. In **Settings → osu!lazer connection**, choose **Enable normal launches** once. Restart an already-open game once, then launch from Finder or the Dock as usual. The launcher probes the local socket about once a second when a connection is possible. A slow socket attempt can take longer. Map analysis uses the installed library and bundled calculators.

Select **osu!mania** as the game library. Play a chart while connected or import your saved plays from **My progress**. The launcher reads chart files, scores and available replays from the local library.

## Capabilities and limits

| Feature | macOS |
|---|---|
| Native launcher, language selection, documentation | Available |
| Local osu!lazer map selection, chart MSD and DAN | Local library and bundled calculators |
| Preset preview for osu!lazer maps | Map Card, Classic, Radar, Mania Tracker Like, and Lazer Graphite |
| Floating desktop overlay, click-through, global shortcuts | Available with all five skins |
| Display captured by a game | Use Borderless when the system compositor hides desktop windows |
| Launcher updates | Download and replace the `.app` manually |

Settings, logs, custom CSS, user presets, and extracted resources live under `~/Library/Application Support/ManiaMapAnalyzerOverlay`. Replacing the `.app` preserves them. The app does not write mutable data into `/Applications`.

If the app quits at startup, put `Collect Startup Log.command` beside the extracted `.app` and open the command. It captures this launch's console output, new application log entries, a .NET method trace and the matching macOS crash report when available. After a failed launch on a build with diagnostic profile support, it retries with a temporary application data directory. Quit the app if the window stays open. The command writes a `Mania-startup-….zip` to the Desktop, or to your home folder if the Desktop is unavailable.

Select **Open overlay**. Drag the toolbar to move the widget and use its edges or corners to resize it. **Lock widget** passes clicks through to the game. Press **Control+Shift+F9** to toggle editing and **Control+Shift+F10** to close the overlay. Both actions are also in the app icon's Dock menu. To save a diagnostic copy of `application.log`, select **Settings → Export log** in the launcher.

CI packages use ad-hoc signatures. They are not Developer ID signed or notarized by Apple. If Gatekeeper blocks a trusted download, first try opening it, then approve that app through **System Settings → Privacy & Security → Open Anyway**. Do not disable Gatekeeper globally. Public distribution with normal Gatekeeper acceptance requires the maintainer's Apple Developer signing identity and notarization.

## Build and verify

On a Mac with the .NET 10 SDK pinned by `global.json`:

```bash
# Apple Silicon; substitute osx-x64 for Intel.
bash scripts/build.sh --runtime osx-arm64 --output artifacts/payload
bash scripts/package.sh --runtime osx-arm64
pwsh -NoProfile -File tests/Packaging/verify-package.ps1 -RuntimeIdentifier osx-arm64
```

Native UI `.dylib` files stay beside the launcher for signing. After extracting the ZIP, the test checks the `.app` signature, executable architecture, embedded resources and updater. It opens the launcher and checks the loading page and a card with sample MSD and DAN in WKWebView. The test uses sample data and runs in GitHub Actions on both architectures. The [release guide](RELEASING.md#automated-checks-before-a-release) explains how to start a run and find its logs.

Manual checks cover opening the downloaded app from Finder, any Gatekeeper prompt, connecting to a running copy of osu!lazer, both languages and skin previews, and reconnecting from the status bar.

## Установка и ограничения

Нужна macOS 12 или новее. Для Mac с чипом Apple выбирайте `osx-arm64`, для Intel — `osx-x64`. Распакуйте архив и перенесите `.app` в `/Applications`. Отдельная установка .NET или WebView2 не нужна.

Один раз выберите **Настройки → Подключение к osu!lazer → Подключаться при обычном запуске**. Если игра уже открыта, перезапустите её. Дальше открывайте игру из Finder или Dock в любом порядке с оверлеем. Лаунчер проверяет локальное соединение примерно раз в секунду, когда игра доступна для подключения. При медленном ответе сокета попытка может занять дольше. Для расчёта MSD и DAN выберите библиотеку osu!mania. Анализ использует локальные карты и встроенные калькуляторы. Сохранённые прохождения можно обработать во вкладке «Мой прогресс».

Настройки, журнал, пресеты и CSS находятся в `~/Library/Application Support/ManiaMapAnalyzerOverlay` и сохраняются при замене `.app`. Обновления устанавливаются вручную из архива для своего процессора.

Если приложение закрывается при запуске, положите `Collect Startup Log.command` рядом с распакованным `.app` и откройте скрипт. Он собирает вывод Терминала, свежие записи журнала, трассировку методов .NET и доступный отчёт macOS об этом запуске. После сбоя в сборке с поддержкой диагностики скрипт повторит запуск с временным профилем. Если окно останется открытым, завершите приложение. Архив `Mania-startup-….zip` появится на рабочем столе или в домашней папке, если рабочий стол недоступен.

Нажмите **Открыть оверлей**. Перемещайте виджет за полоску, меняйте размер за края и углы. Кнопка **Закрепить** пропускает клики в игру. Сочетание **Control+Shift+F9** переключает редактирование, **Control+Shift+F10** закрывает оверлей. Оба действия есть и в меню значка в Dock. Кнопка **Настройки → Сохранить журнал…** сохраняет диагностическую копию `application.log`.

На Apple Silicon проверяйте сборку `osx-arm64`. Сначала сравните Borderless и Fullscreen при родном разрешении, в том числе смену Space с закреплённым виджетом. Если Fullscreen захватывает дисплей и системный композитор скрывает внешние окна, используйте Borderless. В Windows для osu!stable также подходит Windowed или Borderless. Эксклюзивный Fullscreen зависит от того, показывает ли система сторонние окна.

Для отдельного диагностического прогона запустите исполняемый файл внутри `.app` с переменной `MMA_OVERLAY_METRICS=1`. При обычном закрытии `application.log` получит одну сводку `Local overlay timings` с объёмом JSON, задержкой диспетчера, сериализацией и временем выполнения скриптов. Для замера времени кадра игры используйте Metal System Trace и одинаковый отрезок реплея. Сравните игру без лаунчера, с лаунчером и с закреплённым виджетом. Повторите каждую пару трижды по 60–120 секунд и сравните p99 и число кадров длиннее двух целевых интервалов. Для отката замените `.app` предыдущей сборкой.

Сборки CI имеют локальную ad-hoc подпись без нотариализации Apple. Если macOS блокирует доверенную сборку, после первой попытки запуска разрешите именно это приложение в **Системные настройки → Конфиденциальность и безопасность → Всё равно открыть**. GitHub Actions проверяет запуск окна и загрузку страницы на Apple Silicon и Intel. Запуск из Finder и анализ с подключённой игрой проверяются вручную.
