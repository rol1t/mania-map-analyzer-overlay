# Mania Map Analyzer Overlay

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)
![Avalonia](https://img.shields.io/badge/UI-Avalonia-8b5cf6)
![Version](https://img.shields.io/github/v/release/rol1t/mania-map-analyzer-overlay?label=version&color=ff4f9b)
![License](https://img.shields.io/badge/license-MIT-4cbe89)

**Mania Map Analyzer Overlay** is a lightweight Avalonia desktop launcher for osu!mania. It starts and supervises [tosu](https://github.com/tosuapp/tosu), displays live beatmap analysis, and provides a customizable overlay without requiring the user to start a console script.

## Features

- Live beatmap analysis for osu!stable, osu!lazer, and Etterna through the ManiaMapAnalyser desktop bridge.
- Two widget skins, Default and Radar, with a live preview, MSD skillsets, dan estimates, and the difficulty timeline.
- Score-specific MinaCalc rating after a completed osu!mania play. The displayed value is an estimate based on the final game accuracy and the played rate.
- Transparent desktop widget with proportional resizing and automatic hiding during play.
- Automatic tosu and ManiaMapAnalyser setup, update checks, and English and Russian launcher UI.

## Installation and first launch

Download the application package for your platform from [GitHub Releases](https://github.com/rol1t/mania-map-analyzer-overlay/releases). Each archive contains one self-contained launcher executable; runtime libraries and shipped resources are embedded in it.

Windows:

1. Extract **`Mania Map Analyzer Overlay.exe`** anywhere convenient.
2. Run it directly; no adjacent DLL or resource folders are required.

Linux (experimental):

1. Extract the single **`Mania Map Analyzer Overlay`** binary from the `.tar.gz` package.
2. Mark it executable if necessary and run it.

The application is the only required entry point. On first launch, immutable UI/analyzer resources are deployed atomically to the per-user data directory. If a compatible tosu API with the ManiaMapAnalyser addon is already available at `127.0.0.1:24050`, the application attaches to it without modifying or taking ownership of that process. Otherwise, when the port is free, the GUI downloads the compatible tosu and ManiaMapAnalyser components, verifies their SHA-256 hashes, and starts its own instance automatically. A plain external tosu which occupies port 24050 but lacks the addon is reported as incompatible and is never terminated. Nothing is created beside the launcher executable. A network connection is required for initial managed-component preparation.

The launcher stops only a tosu process that it started itself. An instance which was already running remains alive when the application exits or reconnects. If preparation fails, use **Restart** to retry it from the GUI.

On later launches, the launcher checks for newer application and component releases and offers the update from the GUI.

## Errors and logs

Errors are shown in the launcher and written with their operation and full stack trace to `application.log` in the per-user data directory (`%LOCALAPPDATA%\ManiaMapAnalyzerOverlay` on Windows, `$XDG_DATA_HOME/ManiaMapAnalyzerOverlay` or `~/.local/share/ManiaMapAnalyzerOverlay` on Linux). The standalone updater uses the same log and shows a Windows error dialog when an update fails. The launcher also protects the native overlay window-procedure boundary so an interaction failure is logged instead of terminating the process.

## Overlay controls

Use **Overlay** to switch from the launcher preview to a floating widget for a windowed or borderless game.

| Action | Control |
|---|---|
| Toggle click-through/input | `Ctrl+Shift+F9` |
| Leave overlay mode | `Ctrl+Shift+F10` |
| Move the widget | Drag the center while osu! is inactive and input is enabled |
| Resize the widget | Drag an edge or corner while input is enabled, or use `Ctrl` + mouse wheel |

The widget scales as you drag and fits within the current monitor's work area. It applies the saved scale again when there is enough room on the monitor.

When osu! is inactive, the desktop overlay becomes an ordinary activatable edit window and appears in the taskbar/task switcher so WebView2 can receive drag and resize input reliably. When osu! is the active window, the overlay returns to a protected tool-window state and interaction is disabled so an accidental click cannot focus the widget or minimize the game. Disable the overlay when it is not needed to keep resource use low.

## Skins

Select **Default** for skill bars or **Radar** for the skill chart. Both use the same analysis data. Older Radar settings continue to select Radar. Removed built-in and custom presets open with Default. The app leaves previously saved custom preset and CSS files on disk.

Both skins display **Last play MSD** for the selected chart, with the saved play's accuracy and rate. The overlay remembers the most recent rated play for each chart across restarts, including plays at different rates. A play without a rating leaves the saved result in place. If there is no saved rating and the new play falls below the supported score goal, the results screen shows **Unavailable**. The chart's MSD is displayed separately in the difficulty summary.

Radar places the result beside the difficulty timeline. It also shows the estimated DAN for the play and a chart of cumulative in-game accuracy over map time when tosu recorded a trace. The graph and DAN are saved with the rated result. Results saved before these fields were added still display their original MSD, accuracy and rate. The compact Default result stays under the map title.

Each built-in skin reserves fixed space for its metrics, results and graphs, so switching maps keeps the window size at the selected scale. While analysis is pending, the metric and graph slots display loading placeholders. The launcher shows which active game client is supplying map data.

After a widget or analyzer error, the launcher queues recovery after one second. Click the error notification to copy its details. On Windows with WebView2, click **Copy PNG** in the launcher to copy the current widget card, including its charts and saved result. Press `Ctrl+V` in a chat or an image editor to paste it.

For osu!mania the overlay converts final judgements to a score goal using Mania Tracker's published calibration and rates the chart at that goal with local MinaCalc. On 6–8K the goal uses ScoreV2 accuracy while the local engine remains MinaCalc.

## Etterna

1. Install the ManiaMapAnalyser desktop shell and its Etterna Lua bridge by following the [upstream bridge setup](https://github.com/LeoBlackMT/osumania_map_analyser/blob/main/docs/shell-guide.md).
2. Start the desktop shell alongside this overlay. This overlay listens for Etterna chart selections on the local shell WebSocket on port 24061. Keep the overlay's tosu and ManiaMapAnalyser components running to host the analysis engine.
3. Select an Etterna chart. The bridge supplies the selected difficulty and rate. The overlay uses the upstream SM/SSC converter and switches back to tosu when the Etterna source disconnects or reports that Etterna has exited.

For Etterna's own score-specific rating, set `MMA_ETTERNA_ROOT` to the absolute path of your Etterna installation before launching the overlay. Copy [mania_overlay_result.lua](assets/etterna/mania_overlay_result.lua) into both the `ScreenGameplay decorations` and `ScreenEvaluation decorations` folders of your Etterna theme. In each folder's `default.lua`, add `t[#t + 1] = LoadActor("mania_overlay_result.lua")` before `return t`. This reads the game's Overall SSR and Wife accuracy from each newly completed play. The packaged copy is under `Assets/etterna` in the overlay's extracted runtime assets.

## Mania Tracker ratings

The widget runs MinaCalc and ManiaMapAnalyser locally by default. To display the same chart MSD and dan as Mania Tracker on supported osu! charts, create an API key on the [Mania Tracker developers page](https://mania-tracker.com/developers) and set `MANIA_TRACKER_KEY` in the environment that launches the overlay. The app sends the osu! beatmap ID and rate to Mania Tracker. When an exact-rate value is returned, the widget identifies its source as Mania Tracker. Local ratings cover Etterna, unavailable charts and rates, and mods the chart endpoint does not model. The separate post-play rating is a local estimate. See [DAN estimates](docs/DAN_ESTIMATES.md) for algorithm details.

## Platform notes

- Windows 10/11 is the primary supported platform. The transparent desktop overlay and global hotkeys are primarily supported on Windows. Windows may require the Microsoft Edge WebView2 Runtime.
- Linux packages are experimental. The Avalonia desktop shell and tosu lifecycle are available, but desktop environments, WebKit dependencies, fullscreen behavior, and overlay capabilities can vary.
- macOS is not currently shipped because tosu does not provide an official macOS binary for this project.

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

Runtime setup and updates are implemented in C#. The PowerShell and Bash files under `scripts/` are developer and CI packaging tools, not user launchers.

## Credits and licensing

This project integrates [tosu](https://github.com/tosuapp/tosu), [ManiaMapAnalyser](https://github.com/LeoBlackMT/osumania_map_analyser), [Avalonia](https://avaloniaui.net/), and [Avalonia.Controls.WebView](https://github.com/AvaloniaUI/Avalonia.Controls.WebView). Their license texts are included in [`LICENSES/`](LICENSES/). The Companella layout is an original adaptation based on a visual reference supplied by the project owner; it does not include Companella source code.

The packaged DAN badge catalog was copied from the public [`aleju03/mania-hub`](https://github.com/aleju03/mania-hub) repository at the commit recorded in its [asset attribution](assets/overlay/runtime/dan-images/ATTRIBUTION.md). The source repository did not provide a root software or artwork license at copy time, so those images are **not** relicensed by this project's MIT license and carry an unresolved redistribution risk.

Launcher source, repository-authored scripts, and documentation are available under the [MIT License](LICENSE).

## AI disclosure

The launcher integration, UI iterations, localization, packaging, and documentation were developed with assistance from **OpenAI Codex**. Product decisions and acceptance testing were performed by the project owner.
