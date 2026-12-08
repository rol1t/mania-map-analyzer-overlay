# Mania Map Analyzer Overlay

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)
![macOS](https://img.shields.io/badge/macOS-12%2B%20experimental-555555?logo=apple)
![Avalonia](https://img.shields.io/badge/UI-Avalonia-8b5cf6)
![Version](https://img.shields.io/github/v/release/rol1t/mania-map-analyzer-overlay?label=version&color=ff4f9b)
![License](https://img.shields.io/badge/license-MIT-4cbe89)

**Mania Map Analyzer Overlay** is a lightweight Avalonia desktop launcher for osu!mania. It starts and supervises [tosu](https://github.com/tosuapp/tosu), displays live beatmap analysis, and provides a customizable overlay without requiring the user to start a console script.

![The same osu!mania chart in four widget skins: Default, Radar, Mania Tracker Like, and Lazer Graphite.](docs/images/widget-themes.gif)

## Features

- Live beatmap analysis for osu!stable, osu!lazer, and Etterna through the ManiaMapAnalyser desktop bridge.
- Four built-in widget skins and support for user HTML skin folders, with a live preview, MSD skillsets, dan estimates, and the difficulty timeline.
- Score-specific MinaCalc rating after a completed osu!mania play. The displayed value is an estimate based on the final game accuracy and the played rate.
- Transparent desktop widget with proportional resizing and automatic hiding during play.
- Automatic tosu and ManiaMapAnalyser setup, update checks, and English and Russian launcher UI.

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
4. Start osu!lazer as described in [macOS setup](docs/MACOS.md). Open the launcher and choose **Settings → API key → Get a key** to connect Mania Tracker.

On first launch, the application deploys its bundled resources to the per-user data directory. On Windows and Linux, the **tosu** source attaches to a compatible tosu API with the ManiaMapAnalyser addon at `127.0.0.1:24050`. When the port is free, the launcher downloads the compatible components, verifies their SHA-256 hashes, and starts its own instance. An external tosu service missing the addon is reported as incompatible and left running. Initial managed-component preparation requires a network connection.

The launcher stops only a tosu process that it started itself. An instance which was already running remains alive when the application exits or reconnects. If preparation fails, use **Restart** to retry it from the GUI.

In **tosu** mode, the launcher checks for newer application and component releases and offers the update from the GUI.

## Errors and logs

Errors are shown in the launcher and written with their operation and full stack trace to `application.log` in the per-user data directory (`%LOCALAPPDATA%\ManiaMapAnalyzerOverlay` on Windows, `$XDG_DATA_HOME/ManiaMapAnalyzerOverlay` or `~/.local/share/ManiaMapAnalyzerOverlay` on Linux, `~/Library/Application Support/ManiaMapAnalyzerOverlay` on macOS). The standalone updater uses the same log and shows a Windows error dialog when an update fails. The launcher also protects the native overlay window-procedure boundary so an interaction failure is logged instead of terminating the process.

## Overlay controls

Select a skin in the left-hand list to preview it with the current map. Click **Open overlay** (**Открыть оверлей**) to use it in a windowed or borderless game. The launcher remembers the selected skin, so on the next launch you can open the overlay directly. The active game client and connection status appear at the bottom.

| Action | Control |
|---|---|
| Toggle click-through/input | `Ctrl+Shift+F9` |
| Leave overlay mode | `Ctrl+Shift+F10` |
| Move the widget | Drag the center while osu! is inactive and input is enabled |
| Resize the widget | Drag an edge or corner while input is enabled, or use `Ctrl` + mouse wheel |
| Use a skin button | Click it in the launcher preview or while overlay input is enabled |

The widget scales as you drag and fits within the current monitor's work area. It applies the saved scale again when there is enough room on the monitor.

When osu! is inactive, the desktop overlay becomes an ordinary activatable edit window and appears in the taskbar/task switcher so WebView2 can receive drag and resize input reliably. When osu! is the active window, the overlay returns to a protected tool-window state and interaction is disabled so an accidental click cannot focus the widget or minimize the game. Disable the overlay when it is not needed to keep resource use low.

## Skins

Select **Default** for descending skill bars, **Radar** for the skill radar and full-width difficulty timeline, or **Mania Tracker Like** for a compact rating card with horizontal skill bars. Default and Mania Tracker Like show the numeric DAN estimate beside the level when the source supplies it. Radar shows each available level on a square tile with its course badge and tier suffix. **Lazer Graphite** fits chart MSD and the available DAN levels side by side in a 360 × 131 card. Its last-play footer adds 33 pixels when a result is available. Older Radar settings continue to select Radar. Presets from the old custom format open with Default, and their files stay on disk.

### Make a copy of a built-in skin

1. In **Settings → Open built-in skins…** (**Настройки → Встроенные скины…**), copy the entire **Default**, **Radar**, **Mania Tracker Like**, or **Lazer Graphite** folder.
2. Open **Settings → Open skins folder…**, paste the folder, and give the copy your own name.
3. Choose **Reload skins**, then select the copy in the skin list. Edit its files and use **Reload skins** again to preview your changes.

The launcher renders the original and your copy through the same HTML skin API. The folder name appears in the skin list. Edit `index.html` for markup, `style.css` for the theme, and `render.js` or `skin.js` for drawing and data handling. Radar and Mania Tracker Like include an editable `base.css` shared by those layouts at build time. The three illustrated skins include DAN images and their path map in `dan-assets.json`. Lazer Graphite draws its ranks as text. A new version installs its own originals. Your copies live in the user skins folder across updates.

### Generate a skin with AI

1. Open **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**) and attach `README.txt` from that folder to your AI chat. It contains the full [English skin generation prompt](docs/SKIN_PROMPT_EN.txt), including widget fields, units, availability by source and a JSON example. The launcher refreshes the marked prompt when it changes and keeps any notes outside the markers. The built-in skins folder also contains a plain copy named `README.txt`.
2. Describe the widget in your own words. One sentence is enough. For example, “Хочу узкую полоску над игровым полем. На ней только название трека и мой MSD последнего прохождения. Цифра должна читаться на стриме”. You can attach a visual reference. If you want to change an existing skin, also attach a ZIP of its folder and say which details you want to keep.
3. Unpack the generated folder into **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**). Check that the path is `skins/<name>/index.html`, then choose **Reload skins** (**Перечитать скины**) and select its name.

### HTML folder skins

Open **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**). Create a subfolder with the name you want to see in the skin list and place an `index.html` inside it. Choose **Reload skins** (**Перечитать скины**), then select the name. Reload again after editing files. To remove a skin, remove its folder and reload. If the selected folder is missing, the launcher displays Default. Restoring the folder and reloading brings the saved selection back.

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

This abbreviated JSON is a sample for a preview. The selected chart is at 0.95× in ManiaTracker API mode. Its **chart MSD** is 16.80. The **last rated play** was at 1.00× and earned 17.12 MSD with 97.04% accuracy. These two ratings and rates can change independently.

```json
{
  "schemaVersion": 1,
  "source": "mania-tracker",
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
    "starRatingAlgorithm": "osu!lazer", "msdProvider": "ManiaTracker API",
    "performanceMsd": 17.12, "performanceAccuracy": 0.9704, "performanceRate": 1,
    "performanceProvider": "MinaCalc · replay",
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

| Field | tosu (`tosu`) | ManiaTracker API (`mania-tracker`) | Etterna (`etterna`) |
| --- | --- | --- | --- |
| `schemaVersion`, `source`, `language`, `overlayMode`, `analysisPending`, `labels` | Launcher | Launcher | Launcher |
| `beatmap.id`, `artist`, `title`, `version` (difficulty name) | Selected osu! chart | lazer selection | Bridge metadata and a local `etterna-…` ID |
| `beatmap.setId`, `mapper`, `bpmLabel`, `overallDifficulty` (OD) | Map metadata | lazer metadata | — |
| `beatmap.healthDrain` (map HP setting), `backgroundUrl` | Map metadata and tosu background endpoint | — | — |
| `gameplay.isPlaying` | Game state | lazer while connected | Bridge game state |
| `gameplay.state`, `isPaused`, `isFocused` | Game state, pause and focus when known | — | Selection, playing or results state only |
| `modeTags[]` | Visible analyzer tags for this chart, including SV when available | Empty | Empty |
| `difficulty.chartRate` (speed multiplier) | — | Selected lazer rate | — |
| `difficulty.keys`, `lnPercent` (0–100) | Analyzer or Tracker enrichment | Tracker chart metadata | Local analyzer |
| `difficulty.starRating`, `unit`, `starRatingProvider`, `starRatingAlgorithm` | Analyzer or map SR | lazer SR | Local analyzer |
| `difficulty.starLabel` (formatted SR text) | When supplied by the analyzer | — | When supplied by the analyzer |
| `skills[]` (Overall MSD and skill breakdown), `ranks[]` (chart DAN) | 4K MinaCalc, 7K Prism 0.26, or Tracker enrichment | Tracker's published skills and DAN for the selected rate | Local analysis of the converted chart, including Prism for 7K |
| `difficulty.msdProvider` | Local calculator name or `ManiaTracker API` | `ManiaTracker API` when rated | Local calculator name when rated |
| `difficulty.riceTimeline`, `lnTimeline` | Local analyzer series | — | Local analyzer series |
| `difficulty.performanceMsd`, `performanceAccuracy`, `performanceRate`, `performanceProvider` | Rated play recorded via tosu | Saved result or newly matched submitted lazer score | Overall SSR, Wife accuracy and rate from the Etterna result bridge |
| `difficulty.performanceDan` (estimated play DAN) | Eligible rated osu! play | Eligible rated osu! play | — |
| `difficulty.performanceAccuracyTimeline` | Accuracy samples recorded during play | Saved samples or accuracy recovered from a supported replay | — |
| `realtime`, `realtimeReplay`, `replay`, `pauseCoach` | Live telemetry and timing summaries when available | — | State updates only, no hit timings or score telemetry |

**Reading the values**

- **Skin context.** `source` identifies the integration. Both osu!stable and osu!lazer can use `tosu`. `language` selects English or Russian, and `overlayMode` distinguishes the floating widget from the preview. Localized text is available in `labels.overallMsdLabel` and `labels.resultLabels` (`label`, `latest`, `latestCompact`, `unavailable`, `dan`, `accuracyTimeline`).
- **Skills and chart DAN.** Find chart MSD with `state.skills?.find(s => s.id === "skills.overall")?.value`. For 4K, the standard breakdown includes Stream, Jumpstream, Handstream, Stamina, JackSpeed, Chordjack and Technical. For 7K, Prism supplies Chordstream, Bracket, Jack, Technical and Delay, plus LN when the chart qualifies for an LN rating. The IDs are `skills.chordstream`, `skills.bracket`, `skills.jack`, `skills.technical`, `skills.delay` and `skills.ln`. Both modes use `skills.overall`. Iterate the returned entries so partial ratings and mode changes render correctly. Use the numeric `value` to sort or scale bars. Producers use different scales for `normalizedValue`. In `ranks[]`, use `systemId` (`rc-dan` or `ln-dan`) for artwork, `value` for the display name, `numericValue` for the optional numeric estimate and `isPrimary` to identify the chart's main ladder.
- **Graphs and units.** Chart difficulty series contain `{ durationMs, points: [{ timeMs, value }] }` in the analyzer's own difficulty units. `difficulty.timeline` is the older name for the Rice series. Play accuracy is a separate array of `{ timeMs, accuracy }`. Times are milliseconds from the start of the map. Both `performanceAccuracy` and its graph use fractions, so multiply by 100 for display. `beatmap.bpmLabel` is display text and can contain a range.
- **Last play.** The launcher restores the latest rated result for the selected chart across restarts. Label it with `performanceRate` and `performanceProvider`. In Tracker mode, a new result requires a matching submitted score. The launcher tries the local lazer replay first, then the online replay. Timing recovery currently supports 4K Rice without Mirror at OD 0–10. When only hit judgements are usable, the result can show `MinaCalc · estimate` with no accuracy graph. Etterna's [result bridge](#etterna) supplies the final accuracy and SSR.
- **Live play.** In `realtime`, read `mapTimeMs`, `score`, `accuracy`, `health`, `combo`, `maxCombo` and `mods`. `timing` contains sample count, mean, median and standard deviation in ms, unstable rate (UR) and early/late percentages. `performance` contains hit and miss counts for the attempt and recent window. `realtimeReplay` summarizes live offsets and is provisional. `pauseCoach` can include section or column summaries and timing insights when enough samples exist. A replay used to rate a submitted lazer score populates `difficulty.performance*`.
- **Loading and missing data.** Render each snapshot as the current state. Check `analysisPending` for a loading placeholder. Use `Number.isFinite(value)` for numeric fields so a real zero, such as 0% LN, stays visible. Hide an empty series or unavailable metric and clear the previous chart's content on a map change. Reserve space for optional rows or graphs if you want the widget to keep a stable size.

Script loading and rendering errors inside a folder skin appear in the launcher with the skin name. Built-in skins confirm readiness after their first successful state render.

The [folder skin host](assets/overlay/runtime/folder-skin-host.js), [analysis model](src/Core/Analysis/AnalysisSnapshot.cs) and [native view state](src/Application/OverlayViewState.cs) define the payload. The previous CSS-only editor remains paused and its files stay in the separate `custom-skins` directory.

### Built-in skin results

The built-in skins display **Last play MSD** for the selected chart, with the saved play's accuracy and rate. The overlay remembers the most recent rated play for each chart across restarts, including plays at different rates. A play without a rating leaves the saved result in place. If there is no saved rating and the new play falls below the supported score goal, the results screen shows **Unavailable**. The chart's MSD is displayed separately in the difficulty summary.

In ManiaTracker API mode, the speed next to the chart difficulty is the current osu!lazer selection. The last play can have a different speed, shown in its own result line.

Radar appends the last play below the full-width difficulty timeline. When a chart has no timeline, the result sits directly below the radar and summary. Mania Tracker Like has a 520 × 464 base size and places the result below the skill bars, with the accuracy graph next to the play MSD. Both display the estimated play DAN and cumulative accuracy graph when those data are available. The graph and DAN are saved with the rated result. Results saved before these fields were added still display their original MSD, accuracy and rate. The compact Default result stays under the map title.

Radar and Lazer Graphite keep their chart metrics in place as the result appears or disappears below them. Default and Mania Tracker Like use fixed-size cards. The launcher shows which active game client is supplying map data.

After a widget or analyzer error, the launcher retries after one second. If three quick attempts fail, it retries every 15 seconds while the problem persists. When the widget finishes loading, it displays the latest available map state even if the selection has stayed the same. In the launcher, hover over **Copy last error** to see a summary or click it to copy the full report. The button stays available after recovery and only appears in the launcher. On Windows, a quiet overlay gets a responsiveness check before the app treats it as frozen. On Windows with WebView2, click **Copy PNG** in the launcher to copy the current widget card, including its charts and saved result. Press `Ctrl+V` in a chat or an image editor to paste it.

For osu!mania the overlay converts final judgements to a score goal using Mania Tracker's published calibration and rates the chart at that goal with local MinaCalc. On 6–8K the goal uses ScoreV2 accuracy while the local engine remains MinaCalc.

In **ManiaTracker API** mode, select **Settings → osu! API** to enable post-play ratings from osu!lazer. Enter your osu! user ID and the Client ID and Client Secret of an [osu! OAuth application](https://osu.ppy.sh/home/account/edit#new-oauth-application). The callback URL can be left blank. The launcher polls recent submitted scores for the completed attempt and saves the latest rated play per chart.

For supported 4K rice plays, the launcher checks newly saved files in the current osu!lazer store before trying the replay download. On Windows and macOS, this includes a store moved through the game settings. The reconstructed judgements must match the submitted score before replay timing is used for the rating and accuracy graph. If exact timing is unavailable, the launcher estimates play MSD from the submitted judgements.

## Etterna

1. Install the ManiaMapAnalyser desktop shell and its Etterna Lua bridge by following the [upstream bridge setup](https://github.com/LeoBlackMT/osumania_map_analyser/blob/main/docs/shell-guide.md).
2. Start the desktop shell alongside this overlay. This overlay listens for Etterna chart selections on the local shell WebSocket on port 24061. Keep the overlay's tosu and ManiaMapAnalyser components running to host the analysis engine.
3. Select an Etterna chart. The bridge supplies the selected difficulty and rate. The overlay uses the upstream SM/SSC converter and switches back to tosu when the Etterna source disconnects or reports that Etterna has exited.

For Etterna's own score-specific rating, set `MMA_ETTERNA_ROOT` to the absolute path of your Etterna installation before launching the overlay. Copy [mania_overlay_result.lua](assets/etterna/mania_overlay_result.lua) into both the `ScreenGameplay decorations` and `ScreenEvaluation decorations` folders of your Etterna theme. In each folder's `default.lua`, add `t[#t + 1] = LoadActor("mania_overlay_result.lua")` before `return t`. This reads the game's Overall SSR and Wife accuracy from each newly completed play. When upgrading, replace both Lua copies. The bridge keeps the latest play per chart in `Save/ManiaOverlayLast-*.txt`, so you can leave evaluation immediately or select a different rate. The packaged copy is under `Assets/etterna` in the overlay's extracted runtime assets.

## Mania Tracker ratings

See the [ManiaTracker API setup guide](docs/MANIA_TRACKER_SETUP.md) for Windows, macOS and Linux, including a Russian walkthrough and play-rating setup.

On macOS the launcher uses **ManiaTracker API** automatically. On Windows, select it under **Settings → Data source**. The launcher restarts automatically and reopens Settings with the **API key** button below the source. Choose **API key → Get a key**, sign in with osu! in your browser, then paste and save the key in the launcher. The key goes into macOS Keychain or Windows Credential Manager. On Linux, create a key in your browser and start the launcher with `MANIA_TRACKER_KEY` in its environment. Switching sources preserves that environment. [Mania Tracker developer page](https://mania-tracker.com/developers)

Use osu!lazer 2026.1115.0 or newer. On Windows and macOS, click **Launch lazer** to start the game with its local WebSocket enabled. Close a copy of osu!lazer that was started without the WebSocket before using this button. On Linux, launch the game with `OSU_WEBSOCKET_SERVER=1`. Lazer supplies the selected map and mods over the local connection. The launcher sends the online beatmap ID and speed to Mania Tracker and displays the exact-rate chart MSD and DAN when available, along with osu!lazer's star rating.

The local cache stores successful chart ratings for seven days per online beatmap ID and speed, including between launches. The status line identifies cached results. Temporary failures are retried sooner, and a rate-limit response pauses new requests for the time specified by the API.

Tracker chart ratings require an online map ID and supported mods. The tosu source also uses `MANIA_TRACKER_KEY` and the same cache for supported chart ratings. See [DAN estimates](docs/DAN_ESTIMATES.md) for algorithm details.

## Platform notes

- Windows 10/11 is the primary supported platform. The transparent desktop overlay and global hotkeys are primarily supported on Windows. Windows may require the Microsoft Edge WebView2 Runtime.
- Linux packages are experimental. The Avalonia desktop shell and tosu lifecycle are available, but desktop environments, WebKit dependencies, fullscreen behavior, and overlay capabilities can vary.
- macOS 12+ packages are experimental and target Apple Silicon and Intel separately. The launcher uses WebKit and ManiaTracker API for osu!lazer ratings. Default and Radar can also be opened as a floating widget. The app's Dock menu can unlock the widget or restore the launcher. See [macOS setup and limitations](docs/MACOS.md).
- Launcher updates on Linux and macOS are installed by downloading and replacing the application package; the Windows updater is not invoked. User data is preserved.

## Development

Requirements: the .NET 8 SDK version pinned in [`global.json`](global.json). Released packages are compressed, self-contained single-file applications and do not require a separate .NET runtime.

Open [`ManiaMapAnalyzerOverlay.sln`](ManiaMapAnalyzerOverlay.sln) in Visual Studio or JetBrains Rider. Select **`ManiaMapAnalyzerOverlay.Avalonia`** as the startup project; the updater project is a helper and should not be started directly.

Analyzer integrations use a versioned, source-neutral contract; see [`docs/ANALYZER_ADAPTERS.md`](docs/ANALYZER_ADAPTERS.md).
The DAN calculation source, Mania Tracker reference comparison, ladder semantics, and badge provenance are documented in [`docs/DAN_ESTIMATES.md`](docs/DAN_ESTIMATES.md).
The observed tosu state contract, full `GameState` enum, visibility policy, and diagnostics are documented in [`docs/TOSU_GAME_STATES.md`](docs/TOSU_GAME_STATES.md).

From a terminal:

```powershell
dotnet restore .\ManiaMapAnalyzerOverlay.sln
dotnet build .\ManiaMapAnalyzerOverlay.sln --configuration Debug
dotnet run --project .\src\Avalonia\ManiaMapAnalyzerOverlay.Avalonia.csproj --configuration Debug
```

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

This project integrates [tosu](https://github.com/tosuapp/tosu), [ManiaMapAnalyser](https://github.com/LeoBlackMT/osumania_map_analyser), [Avalonia](https://avaloniaui.net/), and [Avalonia.Controls.WebView](https://github.com/AvaloniaUI/Avalonia.Controls.WebView). Their license texts are included in [`LICENSES/`](LICENSES/). The Companella layout is an original adaptation based on a visual reference supplied by the project owner; it does not include Companella source code.

The packaged DAN badge catalog was copied from the public [`aleju03/mania-hub`](https://github.com/aleju03/mania-hub) repository at the commit recorded in its [asset attribution](assets/overlay/runtime/dan-images/ATTRIBUTION.md). The source repository did not provide a root software or artwork license at copy time, so those images are **not** relicensed by this project's MIT license and carry an unresolved redistribution risk.

Launcher source, repository-authored scripts, and documentation are available under the [MIT License](LICENSE).

## AI disclosure

The launcher integration, UI iterations, localization, packaging, and documentation were developed with assistance from **OpenAI Codex**. Product decisions and acceptance testing were performed by the project owner.
