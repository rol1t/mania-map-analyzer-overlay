# macOS (experimental) / macOS (экспериментально)

## Install and connect

Use macOS 12 or newer. Choose `osx-arm64` for Apple Silicon or `osx-x64` for Intel, extract the ZIP, and move `Mania Map Analyzer Overlay.app` to `/Applications`. No separate .NET runtime or WebView2 installation is required; the app uses the system WebKit engine.

## Connect osu!lazer

For a step-by-step guide to the API key and optional play ratings, see [ManiaTracker API setup](MANIA_TRACKER_SETUP.md).

Use osu!lazer 2026.1115.0 or newer. If the game is already open, close it, then select **Launch lazer** in the launcher to enable its local connection. If the launcher opens a folder picker, choose the folder containing the extracted osu!lazer application. The launcher remembers its location.

Open the launcher from Finder and choose **Settings → API key → Get a key**. Sign in with osu! on the Mania Tracker website and create a key. Return to the launcher, select **Paste** and then **Save and connect**. The launcher saves the key in macOS Keychain and reconnects. You can use **API key** again to replace it.

The macOS launcher uses **ManiaTracker API** automatically and shows it under **Settings → Data source**. It follows the selected chart in lazer and displays the site's chart MSD and DAN at the played speed. The cache reuses chart ratings for seven days per map and speed. Previously saved play ratings are available. See [the feature summary](../README.md#mania-tracker-ratings) for score and mod coverage.

## Capabilities and limits

| Feature | macOS |
|---|---|
| Native launcher, language selection, documentation | Available |
| Local osu!lazer map selection, chart MSD and DAN | ManiaTracker API source |
| Preset preview for osu!lazer maps | Default, Radar, Mania Tracker Like, and Lazer Graphite |
| Floating desktop overlay, click-through, global shortcuts | Available with all four skins |
| osu!stable exclusive-fullscreen integration | Windows only; Stable FS is disabled |
| Launcher updates | Download and replace the `.app` manually |

Settings, logs, custom CSS, user presets, and extracted resources live under `~/Library/Application Support/ManiaMapAnalyzerOverlay`. Replacing the `.app` preserves them. The app does not write mutable data into `/Applications`.

Select **Open overlay**. Drag the toolbar to move the widget and use its edges or corners to resize it. **Lock widget** passes clicks through to the game. Press **Control+Shift+F9** to toggle editing and **Control+Shift+F10** to restore the launcher. Both actions are also in the app icon's Dock menu. To save a diagnostic copy of `application.log`, select **Settings → Export log** in the launcher.

CI packages use ad-hoc signatures. They are not Developer ID signed or notarized by Apple. If Gatekeeper blocks a trusted download, first try opening it, then approve that app through **System Settings → Privacy & Security → Open Anyway**. Do not disable Gatekeeper globally. Public distribution with normal Gatekeeper acceptance requires the maintainer's Apple Developer signing identity and notarization.

## Build and verify

On a Mac with the .NET 8 SDK pinned by `global.json`:

```bash
# Apple Silicon; substitute osx-x64 for Intel.
bash scripts/build.sh --runtime osx-arm64 --output artifacts/payload
bash scripts/package.sh --runtime osx-arm64
pwsh -NoProfile -File tests/Packaging/verify-package.ps1 -RuntimeIdentifier osx-arm64
```

Native UI `.dylib` files stay beside the launcher for signing. After extracting the ZIP, the test checks the `.app` signature, executable architecture, embedded resources and updater. It opens the launcher and checks the fixed ManiaTracker API label, the loading page and a card with sample MSD and DAN in WKWebView. The test uses sample data and runs in GitHub Actions on both architectures. The [release guide](RELEASING.md#automated-checks-before-a-release) explains how to start a run and find its logs.

Manual checks cover opening the downloaded app from Finder, any Gatekeeper prompt, connecting to a running copy of osu!lazer, both languages and skin previews, and reconnecting from the status bar.

## Установка и ограничения

Нужна macOS 12 или новее. Для Mac с чипом Apple выбирайте `osx-arm64`, для Intel — `osx-x64`. Распакуйте архив и перенесите `.app` в `/Applications`. Отдельная установка .NET или WebView2 не нужна.

Откройте лаунчер из Finder и нажмите **Запустить lazer**. Если игра уже запущена, сначала закройте её. Если лаунчер открыл окно выбора папки, укажите папку с распакованным приложением osu!lazer. Лаунчер запомнит расположение игры. Для настройки доступа нажмите **Настройки → Ключ API → Получить ключ**, войдите через osu! и создайте ключ на сайте. Вернитесь в лаунчер, нажмите **Вставить → Сохранить и подключить**. Лаунчер сохранит ключ в Связке ключей macOS и переподключится. Он автоматически использует **ManiaTracker API** и показывает MSD и DAN выбранной карты. Кэш действует семь дней для каждой пары «карта и скорость».

Настройки, журнал, пресеты и CSS находятся в `~/Library/Application Support/ManiaMapAnalyzerOverlay` и сохраняются при замене `.app`. Обновления устанавливаются вручную из архива для своего процессора.

Нажмите **Открыть оверлей**. Перемещайте виджет за полоску, меняйте размер за края и углы. Кнопка **Закрепить** пропускает клики в игру. Сочетание **Control+Shift+F9** переключает редактирование, **Control+Shift+F10** возвращает в лаунчер. Оба действия есть и в меню значка в Dock. Кнопка **Настройки → Выгрузить журнал** сохраняет диагностическую копию `application.log`.

Сборки CI имеют локальную ad-hoc подпись без нотариализации Apple. Если macOS блокирует доверенную сборку, после первой попытки запуска разрешите именно это приложение в **Системные настройки → Конфиденциальность и безопасность → Всё равно открыть**. GitHub Actions проверяет запуск окна и загрузку страницы на Apple Silicon и Intel. Запуск из Finder и анализ с подключённой игрой проверяются вручную.
