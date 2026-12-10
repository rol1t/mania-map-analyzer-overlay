# Mania Map Analyzer Overlay

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)
![macOS](https://img.shields.io/badge/macOS-12%2B%20experimental-555555?logo=apple)
![Avalonia](https://img.shields.io/badge/UI-Avalonia-8b5cf6)
![Version](https://img.shields.io/github/v/release/rol1t/mania-map-analyzer-overlay?label=version&color=ff4f9b)
![License](https://img.shields.io/badge/license-MIT-4cbe89)

**Mania Map Analyzer Overlay** analyzes osu!mania performance on your computer. On Windows and macOS it can read installed osu!lazer and osu!stable charts and saved plays, calculate ratings offline, and show your progress in the launcher or your latest attempt in the overlay.

![The same osu!mania chart in four widget skins: Default, Radar, Mania Tracker Like, and Lazer Graphite.](docs/images/widget-themes.gif)

## Features

The launcher opens on **Home** with the **Balance** layout. The selected map is on the right. Its cover shows the available difficulty timelines, with RC in red and LN in blue. Use **Hide chart** above the card to show the cover on its own. The choice applies across Home presets and is restored at launch. On the left is the selected player’s latest saved attempt on that difficulty, including its recorded mods and client. When the panels stack, the attempt comes first. Three short lists suggest installed maps. Warm-up and For a pass use the selected player’s skill profile. PP farm uses the minimum PP set in Practice maps. Each dice button changes only its own list. **More** opens the corresponding practice category. For a new library, use **Analyze local replays** to build a profile and prepare the chart cache in **Practice maps**.

**Customize home** is available on Home and in the widget settings. Choose Balance, What to play, After play, Compact or My board. Each preset remembers its sections, section order, accent and number of maps per list (one to three). Reset restores the selected preset. Widget skins are selected separately on the **Widget** tab.

All five Home presets adapt to the available window space. Recommendations use the same card as Practice maps with tighter spacing on Home. The card includes artwork, map metrics, chips, and the PP and accuracy forecast when available. Extra height enlarges the selected-map banner, replay timing plot and recommendation rows. Sections stack when the window becomes narrow. Home scrolls vertically when the visible sections, including wrapped labels and chips, exceed the available height at their normal text size. My board places each group of recommendations in a horizontal strip on wider windows. The profile shows the player's Overall MSD and DAN ratings. The selected map shows its own RC and LN DAN estimates. **Chart peak** identifies the chart's highest-rated skill at the displayed speed. **Your limit** identifies the skill with the smallest margin against the player's rating.

- **My progress → Rating** shows all seven 4K skill ratings and their daily trajectories alongside Overall. **Practice maps** searches installed difficulties near the selected player’s limit. The widget estimates playability at the current rate. Vibro maps show an MSD warning and a target KPS when the note pattern supports one.
- **My progress** shows a local player's history by chart and day, with separate key modes, a 4K player rating using Etterna’s seven-skill formula, estimated RC and LN DAN, and daily activity by calendar week. Run **Analyze local replays** once after upgrading to populate the seven score-specific ratings for older plays. [Offline workflow and rating definitions (RU)](docs/LOCAL_PROGRESS_RU.md)
- Local beatmap analysis for osu!lazer and osu!stable.
- Five built-in widget skins and support for user HTML skin folders, with a live preview, MSD skillsets, dan estimates, and the difficulty timeline.
- Score-specific MinaCalc rating after a completed osu!mania play. The displayed value is an estimate based on the final game accuracy and the played rate.
- Transparent desktop widget with proportional resizing and automatic hiding during play.
- Bundled chart calculators, launcher update checks, and English and Russian launcher UI.

## Installation and first launch

Download the application package for your platform from [GitHub Releases](https://github.com/rol1t/mania-map-analyzer-overlay/releases). Windows and Linux archives contain one self-contained launcher executable; macOS archives contain an `.app` bundle with that launcher, native UI libraries, and bundle metadata.

Windows:

1. Extract **`Mania Map Analyzer Overlay.exe`** anywhere convenient.
2. Run it directly; no adjacent DLL or resource folders are required.

Linux (experimental):

1. Extract the single **`Mania Map Analyzer Overlay`** binary from the `.tar.gz` package.
2. Mark it executable if necessary and run it.

macOS 12+ (experimental):

1. Choose **`osx-arm64`** for Apple Silicon (M-series) or **`osx-x64`** for Intel.
2. Extract the `.zip` and drag **`Mania Map Analyzer Overlay.app`** to `/Applications`.
3. Open the app. Development/CI packages are ad-hoc signed, without Apple notarization; macOS may require approving the app in **System Settings → Privacy & Security → Open Anyway** after the first attempt.
4. For live updates from a normal Finder or Dock launch, enable the connection once as described in [macOS setup](docs/MACOS.md). For historical analysis, open **My progress → Analyze local replays**. The game can be closed.

On first launch the application extracts its bundled calculators. Select your game library and player. Import saved plays under **My progress** to build the player profile used for practice recommendations and the widget’s playability estimate.

## Errors and logs

Errors are shown in the launcher and written with their operation and full stack trace to `application.log` in the per-user data directory (`%LOCALAPPDATA%\ManiaMapAnalyzerOverlay` on Windows, `$XDG_DATA_HOME/ManiaMapAnalyzerOverlay` or `~/.local/share/ManiaMapAnalyzerOverlay` on Linux, `~/Library/Application Support/ManiaMapAnalyzerOverlay` on macOS). The standalone updater uses the same log and shows a Windows error dialog when an update fails. The launcher also protects the native overlay window-procedure boundary so an interaction failure is logged instead of terminating the process.

## Overlay controls

Select a skin in the left-hand list to preview it with the current map. Click **Open overlay** (**Открыть оверлей**) to open a separate widget window. The launcher stays available for browsing scores, changing skins and previewing the current map. Click **× Close overlay** (**Закрыть оверлей**) to close the widget. The launcher remembers the selected skin, so on the next launch you can open the overlay directly. The active game client and connection status appear at the bottom.

| Action | Control |
|---|---|
| Toggle click-through/input | `Ctrl+Shift+F9` |
| Close the overlay | `Ctrl+Shift+F10` |
| Move the widget | Drag the center while osu! is inactive and input is enabled |
| Resize the widget | Drag an edge or corner while input is enabled, or use `Ctrl` + mouse wheel |
| Use a skin button | Click it in the launcher preview or while overlay input is enabled |

The widget scales as you drag and fits within the current monitor's work area. It applies the saved scale again when there is enough room on the monitor.

When osu! is inactive, the desktop overlay becomes an ordinary activatable edit window and appears in the taskbar/task switcher so WebView2 can receive drag and resize input reliably. When osu! is the active window, the overlay returns to a protected tool-window state and interaction is disabled so an accidental click cannot focus the widget or minimize the game. Disable the overlay when it is not needed to keep resource use low.

## Skins

The launcher uses the Lazer Graphite palette. Open **Settings → Accent colour** to choose a highlight for the launcher, progress screens and dialogs. The selection is saved locally.

Select **Map Card** for the cover-led card with prominent difficulty metrics, DAN estimates and skill chips. It is the default widget skin. **Classic** retains the previous descending skill bars and difficulty timeline. **Radar** shows the skill radar and full-width difficulty timeline, and **Mania Tracker Like** uses a compact rating card with horizontal skill bars. Classic and Mania Tracker Like show the numeric DAN estimate beside the level when the source supplies it. Radar shows each available level on a square tile with its course badge and tier suffix. **Lazer Graphite** fits chart MSD and the available DAN levels side by side in a 360 × 131 card. Visible chips and the last-play footer add their own rows. The footer is at least 33 pixels tall. Older Radar settings continue to select Radar. Presets from the old custom format open with Map Card, and their files stay on disk.

### Make a copy of a built-in skin

1. In **Settings → Open built-in skins…** (**Настройки → Встроенные скины…**), copy the entire **Map Card**, **Classic**, **Radar**, **Mania Tracker Like**, or **Lazer Graphite** folder.
2. Open **Settings → Open skins folder…**, paste the folder, and give the copy your own name.
3. Choose **Reload skins**, then select the copy in the skin list. Edit its files and use **Reload skins** again to preview your changes.

The launcher renders the original and your copy through the same HTML skin API. The folder name appears in the skin list. Edit `index.html` for markup, `style.css` for the theme, and `render.js` or `skin.js` for drawing and data handling. Radar and Mania Tracker Like include an editable `base.css` shared by those layouts at build time. The three illustrated skins include DAN images and their path map in `dan-assets.json`. Lazer Graphite draws its ranks as text. A new version installs its own originals. Your copies live in the user skins folder across updates.

### Generate a skin with AI

1. Open **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**) and attach `README.txt` from that folder to your AI chat. It contains the full [English skin generation prompt](docs/SKIN_PROMPT_EN.txt), including widget fields, units, availability by source and a JSON example. The launcher refreshes the marked prompt when it changes and keeps any notes outside the markers. The built-in skins folder also contains a plain copy named `README.txt`.
2. Describe the widget in your own words. One sentence is enough. For example, “Хочу узкую полоску над игровым полем. На ней только название трека и мой MSD последнего прохождения. Цифра должна читаться на стриме”. You can attach a visual reference. If you want to change an existing skin, also attach a ZIP of its folder and say which details you want to keep.
3. Unpack the generated folder into **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**). Check that the path is `skins/<name>/index.html`, then choose **Reload skins** (**Обновить список скинов**) and select its name.

### HTML folder skins

Open **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**). Create a subfolder with the name you want to see in the skin list and place an `index.html` inside it. Choose **Reload skins** (**Обновить список скинов**), then select the name. Reload again after editing files. To remove a skin, remove its folder and reload. If the selected folder is missing, the launcher displays Default. Restoring the folder and reloading brings the saved selection back.

| Platform | Skins directory |
| --- | --- |
| Windows | `%LOCALAPPDATA%\ManiaMapAnalyzerOverlay\skins` |
| macOS | `~/Library/Application Support/ManiaMapAnalyzerOverlay/skins` |
| Linux | `$XDG_DATA_HOME/ManiaMapAnalyzerOverlay/skins` or `~/.local/share/ManiaMapAnalyzerOverlay/skins` |

A folder skin owns its entire document. Use HTML, CSS, ES modules, Canvas, SVG, fonts, audio or images with ordinary relative URLs. Assets next to the HTML take precedence. The launcher also supplies `./skin-api.js` and the built-in DAN artwork under `./dan-images/`, for example `./dan-images/reform/1.svg`. A file at the same relative path in the skin overrides the bundled asset. Folder skins run in a separate browser frame. Each skin controls its own layout and the launcher handles the outer window, resizing and PNG capture on Windows.

This complete `index.html` displays a map title and its last play MSD. Importing the helper is optional.

```html
<!doctype html>
<meta charset="utf-8">
<style>
  body { margin: 0; padding: 12px 18px; background: #20202a; color: white; font: 18px system-ui; }
  h1 { font-size: 20px; margin: 0 0 4px; }
</style>
<h1></h1><output></output>
<script type="module">
  import { subscribe, setSize } from "./skin-api.js";
  setSize(420, 100);
  subscribe(({ beatmap, difficulty, language }) => {
    const ru = language === "ru";
    document.querySelector("h1").textContent = beatmap?.title || (ru ? "Ожидание карты" : "Waiting for a map");
    document.querySelector("output").textContent = difficulty?.performanceMsd == null
      ? (ru ? "Нет результата" : "No saved play")
      : difficulty.performanceMsd.toFixed(2) + " MSD";
  });
</script>
```

`subscribe(callback)` delivers the latest available state and subsequent snapshots and returns an unsubscribe function. `setSize(width, height)` specifies the design viewport in CSS pixels before the user's overlay scale. The initial viewport is 480 × 260. The preview scales to fit the available width and height. Skins can also listen for a parent-window message with `event.data.type === "mania:state"` and read `event.data.state`. Sending `{type: "mania:ready"}` to the parent requests the latest snapshot. Install the listener before sending the request.

### Buttons in a skin

Use ordinary HTML buttons and attach their `click` handlers once. The current `./skin-api.js` enables pointer input automatically. For a copied skin with an older local helper, or a skin that reads messages directly, add `<script type="module" src="./skin-input.js"></script>` to its HTML. The launcher supplies this module.

```html
<button type="button" aria-expanded="false" aria-controls="details">Details</button>
<section id="details" hidden>Last play: <output>—</output> MSD</section>
<script type="module">
  import { subscribe } from "./skin-api.js";
  const button = document.querySelector('[aria-controls="details"]');
  const details = document.getElementById("details");
  subscribe(state => {
    const msd = state.difficulty?.performanceMsd;
    details.querySelector("output").textContent = Number.isFinite(msd) ? msd.toFixed(2) : "—";
  });
  button.addEventListener("click", () => {
    details.hidden = !details.hidden;
    button.setAttribute("aria-expanded", String(!details.hidden));
  });
</script>
```

Buttons, links, form controls and `<summary>` receive their normal pointer events. Put `data-skin-interactive` on a custom control such as a clickable canvas to reserve its whole area for the skin. Keep controls clear of the overlay's outer resize handles. The background still supports dragging on Windows, and Ctrl+wheel adjusts the overlay scale. Windows protects game input while osu! is active. On macOS, unlock the widget to use its controls.

To try a working example, copy the [Rating Switch](examples/folder-skins/Rating%20Switch) folder into your skins directory and choose **Reload skins → Rating Switch**. Its button switches between chart MSD and the last play, keeping your choice as new snapshots arrive.

### Widget state reference for skin authors

All HTML skins receive the same version 1 contract. Read the camelCase fields directly from the `state` argument to `subscribe`. The launcher handles game connections, API requests, caching and score matching. The skin chooses the layout, assets, labels and which metrics to show.

#### Example state

This abbreviated JSON is a sample for a preview. The selected chart is at 0.95× in osu!lazer. Its **chart MSD** is 16.80. The **last rated play** was at 1.00× and earned 17.12 MSD with 97.04% accuracy. These two ratings and rates can change independently.

```json
{
  "schemaVersion": 1,
  "source": "lazer",
  "language": "en",
  "overlayMode": true,
  "analysisPending": false,
  "modeTags": [],
  "beatmap": {
    "id": "1234567", "setId": "123456", "artist": "Example Artist",
    "title": "Night Drive", "version": "Insane", "mapper": "Example Mapper",
    "bpmLabel": "175", "overallDifficulty": 8, "backgroundUrl": ""
  },
  "gameplay": { "isPlaying": false },
  "difficulty": {
    "chartRate": 0.95, "keys": 4, "lnPercent": 0,
    "starRating": 3.61, "unit": "SR", "starRatingProvider": "osu!lazer",
    "starRatingAlgorithm": "osu!lazer", "msdProvider": "MinaCalc",
    "performanceMsd": 17.12, "performanceAccuracy": 0.9704, "performanceRate": 1,
    "performanceProvider": "MinaCalc · replay",
    "performancePassed": true,
    "performanceDan": { "systemId": "rc-dan", "value": "Reform 4", "numericValue": 4.05 },
    "performanceAccuracyTimeline": [
      { "timeMs": 1200, "accuracy": 1 }, { "timeMs": 38500, "accuracy": 0.963 },
      { "timeMs": 82000, "accuracy": 0.9704 }
    ]
  },
  "skills": [
    { "id": "skills.overall", "label": "Overall", "value": 16.8, "valueLabel": "16.80" },
    { "id": "skills.stream", "label": "Stream", "value": 16.71, "valueLabel": "16.71" },
    { "id": "skills.technical", "label": "Technical", "value": 16.23, "valueLabel": "16.23" }
  ],
  "ranks": [
    { "systemId": "rc-dan", "label": "RC DAN", "value": "3++", "numericValue": 3.34, "isPrimary": true }
  ]
}
```

#### Field availability by source

Paths start at `state`. In rows that start with `beatmap.`, `gameplay.` or `difficulty.`, the other names in that cell share the same parent. A dash means the source supplies no value of its own. Even supported fields can be null, absent or empty on an individual update.

| Fields | Local source |
| --- | --- |
| `source`, `beatmap`, `gameplay` | Selected library (`lazer`, `stable` or `etterna`), available chart metadata and game state. |
| `skills`, `ranks`, `difficulty.chartRate`, `msdProvider`, `riceTimeline`, `lnTimeline` | Local chart and calculator output at the selected rate. Availability depends on the chart and calculator. |
| `difficulty.scrollVelocity`, `difficulty.practice` | Built-in widgets show an SV chip for light, hard and memory-like speed changes at the selected rate. Its tooltip gives the change count and speed spread. The practice chip uses the local player profile. |
| `difficulty.performanceMsd`, `performanceAccuracy`, `performanceRate`, `performanceProvider`, `performanceDan`, `performanceAccuracyTimeline` | Latest matching local result. Timing samples require a compatible replay or previously saved samples. |

**Reading the values**

- **Skin context.** `source` identifies the integration. It follows the selected local game library. `language` selects English or Russian, and `overlayMode` distinguishes the floating widget from the preview. Localized text is available in `labels.overallMsdLabel` and `labels.resultLabels` (`label`, `latest`, `latestCompact`, `unavailable`, `dan`, `accuracyTimeline`).
- **Practice and vibro.** All built-in skins accept optional `difficulty.practice` (`tier` is `clearable`, `passable` or `dont-even-try`, `margin` in skill points, `skill` is the limiting axis). Available with a matched local chart and at least three rated 4K charts for the selected game and player. An optional `difficulty.vibro` object replaces the forecast on gimmick charts. Its nullable `targetKps` counts all key presses in the busiest sustained repeated-key window and `laneKps` counts the busiest key in the same second. Local game libraries and headless analysis can calculate both; a lazer title match alone supplies the warning. Hide absent values and clear the chip on pending states.
- **Skills and chart DAN.** Find chart MSD with `state.skills?.find(s => s.id === "skills.overall")?.value`. For 4K, the standard breakdown includes Stream, Jumpstream, Handstream, Stamina, JackSpeed, Chordjack and Technical. For 7K, Prism supplies Chordstream, Bracket, Jack, Technical and Delay, plus LN when the chart qualifies for an LN rating. The IDs are `skills.chordstream`, `skills.bracket`, `skills.jack`, `skills.technical`, `skills.delay` and `skills.ln`. Both modes use `skills.overall`. Iterate the returned entries so partial ratings and mode changes render correctly. Use the numeric `value` to sort or scale bars. Producers use different scales for `normalizedValue`. In `ranks[]`, use `systemId` (`rc-dan` or `ln-dan`) for artwork, `value` for the display name, `numericValue` for the optional numeric estimate and `isPrimary` to identify the chart's main ladder.
- **Graphs and units.** Chart difficulty series contain `{ durationMs, points: [{ timeMs, value }] }` in the analyzer's own difficulty units. `difficulty.timeline` is the older name for the Rice series. Play accuracy is a separate array of `{ timeMs, accuracy }`. Times are milliseconds from the start of the map. Both `performanceAccuracy` and its graph use fractions, so multiply by 100 for display. `beatmap.bpmLabel` is display text and can contain a range.
- **Last play.** The launcher restores the latest saved attempt for the selected chart across restarts. Label it with `performanceRate` and `performanceProvider`. The launcher matches the completed score to its chart and replay files in the local lazer library. Timing recovery currently supports 4K Rice without Mirror at OD 0–10. When only hit judgements are usable, the result can show `MinaCalc · estimate` with no accuracy graph.
- **Live play.** In `realtime`, read `mapTimeMs`, `score`, `accuracy`, `health`, `combo`, `maxCombo` and `mods`. `timing` contains sample count, mean, median and standard deviation in ms, unstable rate (UR) and early/late percentages. `performance` contains hit and miss counts for the attempt and recent window. `realtimeReplay` summarizes live offsets and is provisional. `pauseCoach` can include section or column summaries and timing insights when enough samples exist. A replay used to rate a submitted lazer score populates `difficulty.performance*`.
- **Loading and missing data.** Render each snapshot as the current state. Check `analysisPending` for a loading placeholder. Use `Number.isFinite(value)` for numeric fields so a real zero, such as 0% LN, stays visible. Hide an empty series or unavailable metric and clear the previous chart's content on a map change. Reserve space for optional rows or graphs if you want the widget to keep a stable size.

Script loading and rendering errors inside a folder skin appear in the launcher with the skin name. Built-in skins confirm readiness after their first successful state render.

The [folder skin host](assets/overlay/runtime/folder-skin-host.js), [analysis model](src/Core/Analysis/AnalysisSnapshot.cs) and [native view state](src/Application/OverlayViewState.cs) define the payload. The previous CSS-only editor remains paused and its files stay in the separate `custom-skins` directory.

### Built-in skin results

The built-in skins display **Last play MSD** for the selected chart, with the saved play's accuracy and rate. The overlay remembers the most recent rated play for each chart across restarts, including plays at different rates. A play without a rating leaves the saved result in place. If there is no saved rating and the new play falls below the supported score goal, the results screen shows **Unavailable**. The chart's MSD is displayed separately in the difficulty summary.

In osu!lazer, the speed next to the chart difficulty is the current osu!lazer selection. The last play can have a different speed, shown in its own result line.

Default and Radar plot rice and long-note difficulty over playback time when the local chart supplies enough notes. Radar appends the last play below the full-width difficulty timeline. When a chart has no timeline, the result sits directly below the radar and summary. Mania Tracker Like has a 520 × 464 base size and places the result below the skill bars, with the accuracy graph next to the play MSD. Both display the estimated play DAN and cumulative accuracy graph when those data are available. The graph and DAN are saved with the rated result. Results saved before these fields were added still display their original MSD, accuracy and rate. The compact Default result stays under the map title.

Radar and Lazer Graphite keep their chart metrics in place as the result appears or disappears below them. Default and Mania Tracker Like use fixed-size cards. The launcher shows which active game client is supplying map data.

After a widget or analyzer error, the launcher retries after one second. If three quick attempts fail, it retries every 15 seconds while the problem persists. When the widget finishes loading, it displays the latest available map state even if the selection has stayed the same. In the launcher, hover over **Copy last error** to see a summary or click it to copy the full report. The button stays available after recovery and only appears in the launcher. On Windows, a quiet overlay gets a responsiveness check before the app treats it as frozen. On Windows with WebView2, click **Copy PNG** in the launcher to copy the current widget card, including its charts and saved result. Press `Ctrl+V` in a chat or an image editor to paste it.

For osu!mania the overlay converts final judgements to a score goal using Mania Tracker's published calibration and rates the chart at that goal with local MinaCalc. On 6–8K the goal uses ScoreV2 accuracy while the local engine remains MinaCalc.

The launcher rates selected charts and completed plays from the local library. Local chart MSD comes from MinaCalc (Prism for 7K chart skills), local chart DAN from Sunny, and play DAN uses that chart rating and the completed score.

The launcher reads the matching score and chart revision from `client.realm` in read-only mode, including a store relocated in lazer settings. For supported 4K rice plays it checks replay timings against the judgement counts. When exact timing is unavailable, play MSD uses the saved judgements.

**My progress → Analyze local replays** imports existing osu!mania plays from installed lazer and stable libraries. If several players appear, select your name and start the import. Each replay is analyzed locally and cached by score ID, chart revision and calculator version. Selecting a chart shows the most recent saved attempt by time, including MSD, eligible play DAN and accuracy. A saved failed attempt shows its accuracy. You can cancel and resume an import. The game can be closed while importing.

The launcher reuses chart ratings, practice results, replay scores and replay timing details across restarts and application updates. Each result uses the version of its calculation model. A chart revision, rate or mod selection identifies a distinct input. A change to a calculation model refreshes its saved results when they are next requested. Replay import reports calculated and cached scores separately.

## Local osu!mania library

Open **My progress → Analyze local plays**. The library combines lazer and stable results for the same player and key count. Each attempt under **By chart** shows its client. You can skip the initial import and return later. The rating view shows Overall and seven 4K skills beside their history. Select a row to toggle its line. Daily plays opens on the current Monday–Sunday week. Use the arrows to browse earlier weeks.

**Practice maps** offers clear targets, challenges, warm-ups and PP farming. Set **Minimum PP** to filter the list. The app predicts PP and 320-weighted accuracy for each map and places the highest predicted score first. This score also sets the maximum value of the filter. With **Only clearable** turned off, the app can suggest maps up to 0.5 MSD beyond the usual passable skill threshold and labels those picks as a stretch. Select All, NM, HT or DT to filter by speed. Cards show estimated PP, speed and the limiting skill. Green denotes HT (0.75×), red DT (1.5×) and grey NM (1×). Open **⋯** for DAN estimates, the SR/MSD ratio and skill margin. Click an osu! card with an online difficulty ID to open it in the game client. **Exclude SV** requires a known constant scroll speed.

| Game | Chart and score storage | Live selection |
| --- | --- | --- |
| osu!lazer | Local Realm and content-addressed files | Start lazer from the launcher |
| osu!stable | Local osu!.db, scores.db and saved .osr files | On Windows the launcher reads the selected mania difficulty directly from the running client and shows it at 1× on Home and in the overlay. Saved plays carry their actual mods and rate. |

PP farming considers installed Ranked and Approved osu! difficulties. It compares NM, Daycore (Half Time in stable) and Nightcore using rate-specific SR, MSD and available RC/LN DAN estimates. The local skin state exposes optional `gameClient` (lazer or stable) and `difficulty.scrollVelocity` with level (none, light, hard, memory-like), change count and speed spread. [Local setup and rating decisions (RU)](docs/LOCAL_PROGRESS_RU.md)

## Connecting osu!lazer

Use osu!lazer 2026.1115.0 or newer. While disconnected, the overlay checks the local game WebSocket once per second. A stable gameplay window can supply the active map while a connected lazer client is idle. To enable the socket for future launches, open **Settings → osu!lazer connection**:

- **Windows:** select **Enable normal launches**. This sets the current user's `OSU_WEBSOCKET_SERVER=1` environment variable.
- **macOS:** select **Enable normal launches**. This sets the variable for the current GUI session and installs a per-user LaunchAgent for subsequent logins. Launch the game from Finder or the Dock.
- **Linux, Flatpak:** select **Enable for Flatpak** for the installed `sh.ppy.osu` application. Start osu! from its usual menu entry.
- **Linux, AppImage or native binary:** select **Add a game menu shortcut…** and choose the executable. Start **osu!lazer (Overlay)** from the applications menu. From a terminal you can also run `OSU_WEBSOCKET_SERVER=1 ./osu.AppImage`.

Restart the game once if it was already running without its socket. After that either app can start first. Select a mania chart to see its rating. To undo the one-time setup, remove the Windows user variable, or on macOS remove `~/Library/LaunchAgents/io.github.rol1t.mania-map-analyzer.lazer.plist` and run `launchctl unsetenv OSU_WEBSOCKET_SERVER`. On Linux use `flatpak override --user --unset-env=OSU_WEBSOCKET_SERVER sh.ppy.osu` or remove `io.github.rol1t.ManiaMapAnalyzer.Lazer.desktop` from your user applications directory.

## Platform notes

- Windows 10/11 is the primary supported platform. The transparent desktop overlay and global hotkeys are primarily supported on Windows. Windows may require the Microsoft Edge WebView2 Runtime.
- Linux packages are experimental. Desktop environments, WebKit dependencies, fullscreen behavior, and overlay capabilities can vary.
- macOS 12+ packages are experimental and target Apple Silicon and Intel separately. The launcher uses WebKit and the local osu!lazer library. Default and Radar can also be opened as a floating widget. The app's Dock menu can unlock the widget or close the overlay. See [macOS setup and limitations](docs/MACOS.md).
- Launcher updates on Linux and macOS are installed by downloading and replacing the application package; the Windows updater is not invoked. User data is preserved.

## Development

Use the .NET 10 SDK version pinned in [`global.json`](global.json) to build. Running the test suite requires the .NET 8 ASP.NET Core Runtime. Released packages are compressed, self-contained single-file applications and do not require a separate .NET runtime.

Open [`ManiaMapAnalyzerOverlay.sln`](ManiaMapAnalyzerOverlay.sln) in Visual Studio or JetBrains Rider. Select **`ManiaMapAnalyzerOverlay.Avalonia`** as the startup project; the updater project is a helper and should not be started directly.

Analyzer integrations use a versioned, source-neutral contract; see [`docs/ANALYZER_ADAPTERS.md`](docs/ANALYZER_ADAPTERS.md).
The DAN calculation source, Mania Tracker reference comparison, ladder semantics, and badge provenance are documented in [`docs/DAN_ESTIMATES.md`](docs/DAN_ESTIMATES.md).

From a terminal:

```powershell
dotnet restore .\ManiaMapAnalyzerOverlay.sln
dotnet build .\ManiaMapAnalyzerOverlay.sln --configuration Debug
dotnet run --project .\src\Avalonia\ManiaMapAnalyzerOverlay.Avalonia.csproj --configuration Debug
```

For a local Windows regression run, use `.\scripts\test-windows.ps1` in Windows-container mode or `.\scripts\test-windows.ps1 -Native` on the host. The suite writes test results and performance measurements to `artifacts/windows-regression/`. A separate replay comparison measures osu! frame times on the host GPU. [Windows test guide (Русский)](docs/WINDOWS_TESTS_RU.md)

Build a Windows release package with PowerShell:

```powershell
.\scripts\build.ps1
$version = (Get-Content .\VERSION -Raw).Trim()
.\scripts\package-installer.ps1 -Version $version -RuntimeIdentifier win-x64
```

Build and package Linux with Bash:

```bash
./scripts/build.sh --runtime linux-x64 --output artifacts/payload
version="$(tr -d '\r\n' < VERSION)"
./scripts/package.sh --version "$version" --runtime linux-x64
```

Build and package macOS **on a Mac** (use `osx-x64` on Intel):

```bash
bash ./scripts/build.sh --runtime osx-arm64 --output artifacts/payload
bash ./scripts/package.sh --runtime osx-arm64
```

The result is `artifacts/Mania-Map-Analyzer-Overlay-<version>-osx-arm64.zip`, containing an ad-hoc signed `.app`. CI builds, tests, and verifies the packaged embedded runtime separately on native Apple Silicon and Intel runners. Developer ID signing/notarization is a separate maintainer release step.

Runtime setup and updates are implemented in C#. The PowerShell and Bash files under `scripts/` are developer and CI packaging tools, not user launchers.

## Credits and licensing

This project integrates [ManiaMapAnalyser](https://github.com/LeoBlackMT/osumania_map_analyser), [Avalonia](https://avaloniaui.net/), and [Avalonia.Controls.WebView](https://github.com/AvaloniaUI/Avalonia.Controls.WebView). Their license texts are included in [`LICENSES/`](LICENSES/). The Companella layout is an original adaptation based on a visual reference supplied by the project owner; it does not include Companella source code.

The packaged DAN badge catalog was copied from the public [`aleju03/mania-hub`](https://github.com/aleju03/mania-hub) repository at the commit recorded in its [asset attribution](assets/overlay/runtime/dan-images/ATTRIBUTION.md). The source repository did not provide a root software or artwork license at copy time, so those images are **not** relicensed by this project's MIT license and carry an unresolved redistribution risk.

Launcher source, repository-authored scripts, and documentation are available under the [MIT License](LICENSE).

Windows and portable builds link [OsuMemoryDataProvider 0.12.3](https://github.com/Piotrekol/ProcessMemoryDataFinder/tree/37f67c010dc51ecab8e550ab6325d6899272bc2c) and [ProcessMemoryDataFinder 0.10.2](https://github.com/Piotrekol/ProcessMemoryDataFinder/tree/122dd102fe272de30471cf1f317805cb49ac23a4). The combined launcher is distributed under [GPL-3.0-or-later](LICENSES/OsuMemoryDataProvider-GPL-3.0.txt). The Windows build script packages the launcher and the map reader in one executable.

## AI disclosure

The launcher integration, UI iterations, localization, packaging, and documentation were developed with assistance from **OpenAI Codex**. Product decisions and acceptance testing were performed by the project owner.
