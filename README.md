# Mania Map Analyzer Overlay

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)
![macOS](https://img.shields.io/badge/macOS-12%2B%20experimental-555555?logo=apple)
![Linux](https://img.shields.io/badge/Linux-experimental-555555?logo=linux)
[![Latest release](https://img.shields.io/github/v/release/rol1t/mania-map-analyzer-overlay?label=latest%20release&color=ff4f9b)](https://github.com/rol1t/mania-map-analyzer-overlay/releases/latest)
[![License](https://img.shields.io/badge/source-MIT-4cbe89)](#credits-and-licensing)

**Mania Map Analyzer Overlay** helps you plan and review osu!mania practice sessions. It uses your installed maps and saved scores to suggest what to play next, identify the skills a map tests and show where you hit early or late.

The app combines your osu!lazer and osu!stable history for the same player and key mode. You can review saved plays, build a 4K skill profile and browse recommendations with osu! closed. Local analysis works without tosu or a Mania Tracker API key. The floating overlay is optional.

[Download](https://github.com/rol1t/mania-map-analyzer-overlay/releases) · [First launch](#installation-and-first-launch) · [Practice maps](#practice-maps) · [Replay analysis](#review-a-play) · [Overlay](#overlay-controls) · [Skin authors](#skin-author-guide) · [Build](#development) · [Русский гайд](docs/LOCAL_PROGRESS_RU.md)

> This guide follows the 3.0.0 development branch. Check the release notes for the features included in your download. The app supports English and Russian.

## A practice session

| What you want to do | Where to go |
| --- | --- |
| Find a comfortable first map | **Home → Warm-up** suggests short maps within your current skill range. |
| Work on a difficult pattern | Choose **Focus on a skill** in [Initial setup](#choose-a-goal), then open **My progress → Practice maps → At your limit**. |
| Understand a map before playing | Select it in osu! and check **Home** for the difficulty timeline, the most demanding skill and your last attempt. |
| Find out where you lost accuracy | Open **Replay details** on a saved attempt to inspect hit timing, misses and individual keys when replay data is available. |
| See whether practice is paying off | In **My progress → Rating**, select a 4K skill to see how it changed over time. |

## Installation and first launch

Download the archive for your platform from [GitHub Releases](https://github.com/rol1t/mania-map-analyzer-overlay/releases). Release builds include the calculators and .NET runtime.

| Platform | Installation |
| --- | --- |
| Windows 10/11 | Extract and run `Mania Map Analyzer Overlay.exe`. Windows is the primary supported platform. The widget may require Microsoft Edge WebView2 Runtime. |
| macOS 12+ · experimental | Choose `osx-arm64` for Apple Silicon or `osx-x64` for Intel. Extract the ZIP and move `Mania Map Analyzer Overlay.app` to `/Applications`. See the [macOS guide](docs/MACOS.md) for signing, first launch and permissions. |
| Linux · experimental | Extract the `.tar.gz` archive, mark `Mania Map Analyzer Overlay` executable if necessary and run it. WebKit dependencies and overlay support vary by desktop environment. |

On a fresh installation, **Initial setup** walks you through four steps. You can reopen it at **Settings → Initial setup**.

1. **Local data.** Check the detected folders. If a library is missing, choose the folder containing `client.realm` for lazer or `osu!.db` for stable. Enable **Prepare the installed map catalog** to search your maps. Enable **Analyze my plays** and choose your player name for personal recommendations. Select **Start preparation** or **Continue without processing**.
2. **Preparation.** If you started a scan, check how many maps and plays the app has processed. Choose **Continue in background** to set your goal while it finishes.
3. **Your goal.** Choose how you want to use the app. The goal determines which practice settings you see.
4. **Ready.** Review the choices and select **Get started**.

### Choose a goal

| Goal | What to set |
| --- | --- |
| **PP farming** | Set a minimum PP target. The app uses prepared maps and available score history to estimate accuracy and PP. |
| **Skill development and DAN practice** | Choose a key mode, difficulty range, duration and note type. Train on harder maps, focus on one 4K skill or save a target DAN for reference. Training uses NM at 1×. The app has no DAN course catalog. |
| **Map analysis only for now** | Start with the selected map and its ratings. You can prepare your library and add a player profile later. |

If you analyze plays without preparing the whole catalog, the app processes only the maps needed for those plays. You can fill in the rest later with **My progress → Practice maps → Prepare map cache**. To import saved attempts separately, use **My progress → Analyze local plays**.

## Home

The default **Balance** layout pairs the selected difficulty with the latest saved attempt whose chart revision, client, key count, rate and mods can be verified. Results with different or unknown conditions stay separate. The map card follows your current selection, and the attempt retains the client, mods and speed you actually played.

The red **RC** line shows regular-note difficulty over time. The blue **LN** line shows long-note difficulty. Use **Hide chart** to see the cover on its own or **Show chart** to restore the available lines. This choice applies across Home presets and survives a restart.

### Read the map card

| Label | What it tells you |
| --- | --- |
| **MSD** | The overall difficulty of the selected chart at the displayed speed. |
| **SR** and **LN** | The osu! star rating and the share of notes that are long notes. |
| **RC DAN** and **LN DAN** | Estimated levels for regular notes and long notes. A chart can have a rating on one or both scales. |
| **Chart peak** | The chart's highest-rated skill at this speed. |
| **Your limit** | The main skill where your 4K rating leaves the smallest margin against the chart. |

For example, suppose a chart peaks at **22.03 Stamina** and also requires **21.93 Technical**. With 24.00 Stamina you have 1.97 points to spare. With 21.00 Technical you are 0.93 points short. If that is your largest shortfall, **Your limit** is Technical. To work on it, choose **Skill development and DAN practice → Focus on a skill → Technical** in Initial setup.

The 4K comparison considers skills rated at least 70% of the chart peak. A **Vibro** warning can replace the forecast when rapid repeats distort MSD. Some patterns also have a target in key presses per second.

### Make Home your own

**Customize home** offers **Balance**, **What to play**, **After play**, **Compact** and **My board**. Each preset remembers visible sections, order, accent and one to three maps per list. **Reset this preset** only affects the current layout. Sections stack on narrower windows.

Use the dice button to refresh one list. **More** opens the corresponding category in **My progress → Practice maps**. The **For a pass** list opens **At your limit**. The **Warm-up** and **First pass** lists each have an independent **Exclude cleared** toggle; it hides difficulties with a recorded clear for that chart in any client or speed variant. To use your chosen widget skin in place of the standard map card, enable **Show widget on Home**.

## Practice maps

Open **My progress → Practice maps** to search installed difficulties. For personalized 4K suggestions, select the same player you chose in **Initial setup** and analyze rated passes on **at least three different 4K charts**. Replaying a single map at multiple rates still counts as one chart.

| Category | How to use it |
| --- | --- |
| **Warm-up** | Start with a map up to five minutes long where you have a comfortable skill margin. Familiar maps can appear. |
| **First pass** | Find a chart without a recorded pass under matching play conditions. |
| **At your limit** | Try a challenge close to your current level. With training filters and too little history, you can browse by chart MSD while you build a profile. |
| **For a clear** | Pick a manageable map without a recorded clear at 96% stable-equivalent accuracy. |
| **PP farm** | Compare installed Ranked and Approved maps at NM (1×), HT (0.75×) and DT (1.5×). Adjust **Minimum PP** and check the predicted accuracy beside each estimate. |

For a clear target, a qualifying result is an NM pass at 1× with at least 96% stable-equivalent accuracy. A confirmed pass at 95% earns **Almost clear**. For lazer plays, the app can show lazer accuracy first and stable-equivalent accuracy alongside it. Progress uses recorded accomplishments independently from the latest attempt and the current workload. A map passed at a slower rate can still be a useful target.

- **Only clearable** narrows PP farm results using your available skill and DAN estimates. Turn it off to browse before your profile is ready. A **Stretch** label marks a more ambitious target.
- **Exclude cleared** is available separately on Home’s **Warm-up** and **First pass** lists.
- **Exclude SV** keeps maps with a known constant scroll speed. Use **⋯** to inspect your limiting skill and margin when available. PP farm cards also show available DAN estimates and the SR/MSD ratio there.
- Click a map with an online difficulty ID to open it in your osu! client. Your system needs an application associated with `osu://` links.

## My progress

### Review a play

On **Home**, open **Replay details** for the latest attempt on the selected difficulty. To review an earlier score, use **My progress → By chart**, find the difficulty and select an attempt. **By day** shows activity and results across the archive.

When a compatible local replay and its map are available, inspect hit error over time, accuracy by hand and the key breakdown. Hover over a hit or use the arrow keys to inspect its offset. Miss positions reconstructed from keypresses are estimates. The recorded score provides the miss count.

Home compares your attempt with the previous one on the same difficulty, client, mods and speed. Accuracy changes are in percentage points. Play MSD changes are percentages. A saved result can still show accuracy and judgements when exact timing is unavailable.

**Passed** means the game recorded a pass. On a passed attempt with an osu!stable accuracy value, **Almost clear** means at least 95% but below 96%, and **Cleared** means 96% or higher at the rate you played. In lazer, the app shows the original score accuracy first and the stable equivalent separately when available.

### Understand the ratings

| Value | What changes it |
| --- | --- |
| **Chart MSD** | The map, mods and playback rate. Selecting a faster rate can change this value before you play. |
| **Play MSD** | The result you achieved at the recorded rate. The local calculator uses replay data or saved judgements where supported. |
| **Player rating** | Your eligible 4K results across different charts. The app uses Etterna's seven-skill calculation and tracks each skill over time. |

In **My progress → Rating**, select **Overall** or any skill to toggle its history. Use the week arrows to browse daily activity. The 4K skills are Stream, Jumpstream, Handstream, Stamina, JackSpeed, Chordjack and Technical. The 7K chart breakdown uses Prism's Chordstream, Bracket, Jack, Technical, Delay and, when applicable, LN. The seven-skill player rating is specific to 4K.

Chart and play DAN values are estimates. See [how DAN is calculated](docs/DAN_ESTIMATES.md), the [Russian guide to local analysis](docs/LOCAL_PROGRESS_RU.md) and the [Overall comparison (RU)](docs/OVERALL_COMPARISON_RU.md) for details.

## Local osu!mania library

The app detects available clients automatically. A running game is needed for live map selection. Saved plays can be imported with the game closed.

| Client | Local data | Live selection |
| --- | --- | --- |
| osu!lazer | `client.realm`, chart files and available replays. The app reads the database in read-only mode and supports relocated storage. | [Enable the local connection](#connecting-osulazer) once. The map card follows the current difficulty and speed. |
| osu!stable | `osu!.db`, `scores.db`, the Songs directory and saved `.osr` files. | On Windows, the app reads the selected difficulty directly at 1×. A saved attempt keeps its actual mods and speed. |

If both clients are open, an active stable session can supply the map while lazer is idle. For the same player and key mode, **My progress** combines results from both clients and labels the source on each attempt.

Analysis runs locally. You can cancel an import and reuse completed results. The app caches chart ratings, practice data, score calculations and replay timing across restarts. If a calculator changes, use **Analyze local plays** to refresh older results. Update checks and downloads use the network.

## Connecting osu!lazer

Use osu!lazer 2026.1115.0 or newer. For a live connection, open **Settings → osu!lazer connection** and follow the instructions for your platform.

| Platform | One-time setup |
| --- | --- |
| Windows | Select **Enable normal launches**. This sets `OSU_WEBSOCKET_SERVER=1` for your user account. |
| macOS | Select **Enable normal launches**. This sets the variable for the current session and installs a per-user LaunchAgent for future logins. Launch lazer from Finder or the Dock. |
| Linux · Flatpak | Select **Enable for Flatpak** for `sh.ppy.osu`. Start osu! from its usual menu entry. |
| Linux · AppImage or native | Select **Add a game menu shortcut…** and choose the executable. Start **osu!lazer (Overlay)** from the applications menu. You can also run `OSU_WEBSOCKET_SERVER=1 ./osu.AppImage` in a terminal. |

Restart lazer once if it was already running. After that either app can start first. Select an osu!mania difficulty and check **Home**. The launcher checks for the local WebSocket periodically while disconnected.

To undo the setup, remove the Windows user variable. On macOS, remove `~/Library/LaunchAgents/io.github.rol1t.mania-map-analyzer.lazer.plist` and run `launchctl unsetenv OSU_WEBSOCKET_SERVER`. On Linux, run `flatpak override --user --unset-env=OSU_WEBSOCKET_SERVER sh.ppy.osu` or remove `io.github.rol1t.ManiaMapAnalyzer.Lazer.desktop` from your user applications directory.

## Overlay controls

Open **Widget** to preview a skin with the current map. **Open overlay** puts it in a separate transparent window. You can keep using Home and My progress while the overlay is open. **Close overlay** closes only the widget. The launcher remembers the skin you selected.

| Action | Control |
| --- | --- |
| Toggle editing and click-through | `Ctrl+Shift+F9` |
| Close the overlay | `Ctrl+Shift+F10` |
| Move the widget | Drag the center on Windows while osu! is inactive, or drag the toolbar on macOS. |
| Resize | Drag an edge or corner with editing enabled. On Windows you can also use `Ctrl` + mouse wheel. |
| Use a skin button | Click it in the launcher preview or enable widget editing. |
| Share the current card on Windows | Select **Copy PNG** in the launcher with WebView2 available. Paste it into a chat or editor. |

On Windows the overlay passes clicks through while osu! is active. Switch away from the game to reposition the widget. On macOS, **Lock widget** passes clicks through. The Dock menu also lets you edit or close the widget.

### Platform notes

- If fullscreen mode hides the overlay, try Borderless. On Linux, window management and global shortcuts depend on the desktop environment.
- On macOS, all five built-in skins support the floating widget. See [macOS setup and limitations](docs/MACOS.md).
- On macOS and Linux, download and replace the application package to update. Settings, custom skins and cached results live in your user data directory.

## Skins

![The same osu!mania difficulty in several built-in widget skins.](docs/images/widget-themes.gif)

| Skin | What it shows |
| --- | --- |
| **Map Card** (default) | Cover artwork, chart metrics, DAN estimates and skills. |
| **Classic** | Descending skill bars and the difficulty timeline. |
| **Radar** | A skill radar, DAN badges and a full-width difficulty timeline. |
| **Mania Tracker Like** | A compact rating card with horizontal skill bars. |
| **Lazer Graphite** | Chart MSD and both DAN levels side by side in a compact layout. |

To use the Radar skin on Home, select **Widget → Radar**, then enable **Home → Show widget on Home**. Turn it off to restore the standard **Selected map** card. **Settings → Accent colour** changes the launcher highlight independently of the widget skin.

### Built-in skin results

The widget can show the last rated play for the selected difficulty, including its accuracy and rate. For example, the selected map can be at 0.95× while the saved play is at 1×. The last rated play can differ from the latest attempt on Home if a newer attempt has no rating.

Radar and Mania Tracker Like can show play DAN and cumulative accuracy when available. Older results keep their saved values even if the graph is missing. Local chart MSD uses MinaCalc, with Prism for 7K chart skills. The app uses Sunny for chart DAN and the recorded result for play DAN. Play MSD uses the local MinaCalc calculation at the played rate. For 6–8K, the score goal uses ScoreV2 accuracy.

## Errors and logs

| Problem | What to check |
| --- | --- |
| Home shows **Waiting for a map** | Select an osu!mania difficulty. For lazer, check the [local connection](#connecting-osulazer) and restart the game after enabling it. Live stable selection requires Windows. |
| Suggestions are empty | Prepare the map cache, check the player and key mode, and review the filters in **Settings → Initial setup**. For personal suggestions, enable **Analyze my plays** and check that three different 4K charts have rated passes. |
| The score is there but timing is missing | Check that the matching map revision and replay are installed. Unsupported mods or a mismatch between reconstructed hits and saved judgements can limit the available details. |
| A widget stops updating | The app attempts to recover automatically. Select **Copy last error** for the report and **Reconnect** if recovery stops. |

Use **Settings → Export log** to save a copy of `application.log`. The Windows updater writes to the same log. The `skins` and `play-msd` subfolders hold custom skins and local play history.

| Platform | User data directory |
| --- | --- |
| Windows | `%LOCALAPPDATA%\ManiaMapAnalyzerOverlay` |
| macOS | `~/Library/Application Support/ManiaMapAnalyzerOverlay` |
| Linux | `$XDG_DATA_HOME/ManiaMapAnalyzerOverlay` or `~/.local/share/ManiaMapAnalyzerOverlay` |

## Skin author guide

Start with a copy of a built-in skin or a folder containing `index.html`. The same HTML API powers the preview and the floating widget. You can also use the [skin generation prompt](docs/SKIN_PROMPT_EN.txt) or the [Rating Switch example](examples/folder-skins/Rating%20Switch).

### Make a copy of a built-in skin

1. In **Settings → Open built-in skins…** (**Настройки → Встроенные скины…**), copy the entire **Map Card**, **Classic**, **Radar**, **Mania Tracker Like**, or **Lazer Graphite** folder.
2. Open **Settings → Open skins folder…**, paste the folder, and give the copy your own name.
3. Choose **Reload skins**, then select the copy in the skin list. Edit its files and use **Reload skins** again to preview your changes.

The launcher renders the original and your copy through the same HTML skin API. The folder name appears in the skin list. Edit `index.html` for markup, `style.css` for the theme, and `render.js` or `skin.js` for drawing and data handling. Map Card, Radar and Mania Tracker Like include an editable `base.css`. The illustrated skins include DAN images and their path map in `dan-assets.json`. Lazer Graphite draws its ranks as text. A new version installs its own originals. Your copies live in the user skins folder across updates.

### Generate a skin with AI

1. Open **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**) and attach `README.txt` from that folder to your AI chat. It contains the full [English skin generation prompt](docs/SKIN_PROMPT_EN.txt), including widget fields, units, availability by source and a JSON example. The launcher refreshes the marked prompt when it changes and keeps any notes outside the markers. The built-in skins folder also contains a plain copy named `README.txt`.
2. Describe the widget in your own words. One sentence is enough. For example, “Хочу узкую полоску над игровым полем. На ней только название трека и мой MSD последнего прохождения. Цифра должна читаться на стриме”. You can attach a visual reference. If you want to change an existing skin, also attach a ZIP of its folder and say which details you want to keep.
3. Unpack the generated folder into **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**). Check that the path is `skins/<name>/index.html`, then choose **Reload skins** (**Обновить список скинов**) and select its name.

### HTML folder skins

Open **Settings → Open skins folder…** (**Настройки → Открыть папку скинов…**). Create a subfolder with the name you want to see in the skin list and place an `index.html` inside it. Choose **Reload skins** (**Обновить список скинов**), then select the name. Reload again after editing files. To remove a skin, remove its folder and reload. If the selected folder is missing, the launcher falls back to Map Card. Restoring the folder and reloading brings the saved selection back.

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

All HTML skins receive the same version 1 contract. Read the camelCase fields directly from the `state` argument to `subscribe`. The launcher handles client connections, local analysis, caching and score matching. The skin chooses the layout, assets, labels and which metrics to show.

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
| `source`, `beatmap`, `gameplay` | The active osu! client (`lazer` or `stable`), available chart metadata and game state. The shared contract also recognizes `etterna`. |
| `skills`, `ranks`, `difficulty.chartRate`, `msdProvider`, `riceTimeline`, `lnTimeline` | Local chart and calculator output at the selected rate. Availability depends on the chart and calculator. |
| `difficulty.scrollVelocity`, `difficulty.practice`, `difficulty.chartConditionsKnown` | Built-in widgets show SV details and practice workload when available. When `chartConditionsKnown` is false, the active speed and mods are unknown. |
| `difficulty.personalPractice` | Optional achievement, goal, reference values and forecast for the selected conditions. Fields can be available independently from `difficulty.practice`. |
| `difficulty.performanceMsd`, `performanceAccuracy`, `performanceDisplayAccuracy`, `performanceStableAccuracy`, `performanceRate`, `performanceProvider`, `performanceDan`, `performanceAccuracyTimeline` | Latest matching local result. Timing samples require a compatible replay or previously saved samples. |

**Reading the values**

- **Skin context.** `source` identifies the integration. For osu!mania, the launcher chooses the active client automatically. The optional `gameClient` field can identify lazer or stable. `language` selects English or Russian, and `overlayMode` distinguishes the floating widget from the preview. Localized text is available in `labels.overallMsdLabel` and `labels.resultLabels` (`label`, `latest`, `latestCompact`, `unavailable`, `dan`, `accuracyTimeline`).
- **Workload and vibro.** In optional `difficulty.practice`, `tier` is `clearable`, `passable` or `dont-even-try`. Built-in skins label these Comfortable, Challenging and Stretch. `margin` is in skill points and `skill` is the limiting axis. This estimate needs a matched chart and at least three rated 4K charts. The optional `difficulty.vibro` object suppresses the forecast. Its nullable `targetKps` counts all presses in the busiest sustained repeated-key window and `laneKps` counts presses on the busiest key in the same second. A title-only match supplies the warning. Hide absent values while loading.
- **Skills and chart DAN.** Find chart MSD with `state.skills?.find(s => s.id === "skills.overall")?.value`. For 4K, the standard breakdown includes Stream, Jumpstream, Handstream, Stamina, JackSpeed, Chordjack and Technical. For 7K, Prism supplies Chordstream, Bracket, Jack, Technical and Delay, plus LN when the chart qualifies for an LN rating. The IDs are `skills.chordstream`, `skills.bracket`, `skills.jack`, `skills.technical`, `skills.delay` and `skills.ln`. Both modes use `skills.overall`. Iterate the returned entries so partial ratings and mode changes render correctly. Use the numeric `value` to sort or scale bars. Producers use different scales for `normalizedValue`. In `ranks[]`, use `systemId` (`rc-dan` or `ln-dan`) for artwork, `value` for the display name, `numericValue` for the optional numeric estimate and `isPrimary` to identify the chart's main ladder.
- **Personal practice.** `personalPractice.achievement` is `passed`, `almost` or `cleared` when a matching result is recorded. `goal` is `pass` or `clear` when a next goal is known. `bestAccuracy` is the best comparable passed accuracy as a fraction, independent of `bestMsd`. `pointsToClear` is in percentage points. `peakSource` is `minacalc-527` or `displayed-chart`; `workloadSource` is `minacalc-527` when present. `variantAttempts` and `profileCharts` count attempts and charts. An optional `forecast` reports pass and clear estimates plus its evidence counts.
- **Graphs and units.** Chart difficulty series contain `{ durationMs, points: [{ timeMs, value }] }` in the analyzer's own difficulty units. `difficulty.timeline` is the older name for the Rice series. Play accuracy is a separate array of `{ timeMs, accuracy }`. Times are milliseconds from the start of the map. `performanceAccuracy` stays raw client accuracy. Prefer `performanceDisplayAccuracy` for the main display when present. `performanceStableAccuracy` supplies the optional stable comparison. Accuracy values and samples are fractions. `beatmap.bpmLabel` is display text and can contain a range.
- **Last play.** The launcher restores the latest saved result for the selected chart and only combines it with the chart card when the chart revision, client, keys, rate and mods match. Label it with `performanceRate` and `performanceProvider`. Timing recovery currently supports 4K Rice without Mirror at OD 0–10. When only hit judgements are usable, the result can show `MinaCalc · estimate` with no accuracy graph.
- **Optional live fields.** Check availability before rendering any live panels. In `realtime`, read `mapTimeMs`, `score`, `accuracy`, `health`, `combo`, `maxCombo` and `mods`. `timing` contains sample count, mean, median and standard deviation in ms, unstable rate (UR) and early/late percentages. `performance` contains hit and miss counts for the attempt and recent window. `realtimeReplay` summarizes live offsets and is provisional. `pauseCoach` can include section or column summaries and timing insights when enough samples exist. A replay used to rate a submitted lazer score populates `difficulty.performance*`.
- **Loading and missing data.** Render each snapshot as the current state. Check `analysisPending` for a loading placeholder. Use `Number.isFinite(value)` for numeric fields so a real zero, such as 0% LN, stays visible. Hide an empty series or unavailable metric and clear the previous chart's content on a map change. Reserve space for optional rows or graphs if you want the widget to keep a stable size.

Script loading and rendering errors inside a folder skin appear in the launcher with the skin name. Built-in skins confirm readiness after their first successful state render.

The [folder skin host](assets/overlay/runtime/folder-skin-host.js), [analysis model](src/Core/Analysis/AnalysisSnapshot.cs) and [native view state](src/Application/OverlayViewState.cs) define the payload. The previous CSS-only editor remains paused and its files stay in the separate `custom-skins` directory.

## Development

Use the .NET 10 SDK version pinned in [`global.json`](global.json) to build. Running the test suite requires the .NET 8 ASP.NET Core Runtime. Released packages are compressed, self-contained single-file applications and do not require a separate .NET runtime.

Open [`ManiaMapAnalyzerOverlay.sln`](ManiaMapAnalyzerOverlay.sln) in Visual Studio or JetBrains Rider. Select **`ManiaMapAnalyzerOverlay.Avalonia`** as the startup project. The updater runs as a helper.

Analyzer integrations use a versioned contract described in [`docs/ANALYZER_ADAPTERS.md`](docs/ANALYZER_ADAPTERS.md).
The DAN calculation source, Mania Tracker reference comparison, ladder semantics, and badge provenance are documented in [`docs/DAN_ESTIMATES.md`](docs/DAN_ESTIMATES.md).

To launch a debug build, run these commands from the repository root.

```powershell
dotnet restore .\ManiaMapAnalyzerOverlay.sln
dotnet build .\ManiaMapAnalyzerOverlay.sln --configuration Debug
dotnet run --project .\src\Avalonia\ManiaMapAnalyzerOverlay.Avalonia.csproj --configuration Debug
```

For a local Windows regression run, use `.\scripts\test-windows.ps1` in Windows-container mode or `.\scripts\test-windows.ps1 -Native` on the host. The suite writes test results and performance measurements to `artifacts/windows-regression/`. A separate replay comparison measures osu! frame times on the host GPU. [Windows test guide (Русский)](docs/WINDOWS_TESTS_RU.md)

Use PowerShell to build a Windows release package.

```powershell
.\scripts\build.ps1
$version = (Get-Content .\VERSION -Raw).Trim()
.\scripts\package-installer.ps1 -Version $version -RuntimeIdentifier win-x64
```

Use Bash to build a Linux package.

```bash
./scripts/build.sh --runtime linux-x64 --output artifacts/payload
version="$(tr -d '\r\n' < VERSION)"
./scripts/package.sh --version "$version" --runtime linux-x64
```

Build the macOS package **on a Mac**. Substitute `osx-x64` on Intel.

```bash
bash ./scripts/build.sh --runtime osx-arm64 --output artifacts/payload
bash ./scripts/package.sh --runtime osx-arm64
```

The result is `artifacts/Mania-Map-Analyzer-Overlay-<version>-osx-arm64.zip`, containing an ad-hoc signed `.app`. CI builds, tests, and verifies the packaged embedded runtime separately on native Apple Silicon and Intel runners. Developer ID signing/notarization is a separate maintainer release step.

The C# launcher handles runtime setup and updates. The scripts under `scripts/` build and package the app for developers and CI.

## Credits and licensing

This project integrates [ManiaMapAnalyser](https://github.com/LeoBlackMT/osumania_map_analyser), [Avalonia](https://avaloniaui.net/), and [Avalonia.Controls.WebView](https://github.com/AvaloniaUI/Avalonia.Controls.WebView). Their license texts are included in [`LICENSES/`](LICENSES/). The Companella layout is an original adaptation based on a visual reference supplied by the project owner; it does not include Companella source code.

The packaged DAN badge catalog was copied from the public [`aleju03/mania-hub`](https://github.com/aleju03/mania-hub) repository at the commit recorded in its [asset attribution](assets/overlay/runtime/dan-images/ATTRIBUTION.md). The source repository did not provide a root software or artwork license at copy time, so those images are **not** relicensed by this project's MIT license and carry an unresolved redistribution risk.

Launcher source, repository-authored scripts, and documentation are available under the [MIT License](LICENSE).

Windows and portable builds link [OsuMemoryDataProvider 0.12.3](https://github.com/Piotrekol/ProcessMemoryDataFinder/tree/37f67c010dc51ecab8e550ab6325d6899272bc2c) and [ProcessMemoryDataFinder 0.10.2](https://github.com/Piotrekol/ProcessMemoryDataFinder/tree/122dd102fe272de30471cf1f317805cb49ac23a4). The combined launcher is distributed under [GPL-3.0-or-later](LICENSES/OsuMemoryDataProvider-GPL-3.0.txt). The Windows build script packages the launcher and the map reader in one executable.

## AI disclosure

The launcher integration, UI iterations, localization, packaging, and documentation were developed with assistance from **OpenAI Codex**. Product decisions and acceptance testing were performed by the project owner.
