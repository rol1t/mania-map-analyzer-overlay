# User design brief

{{designBrief}}

## Task

Produce one import-ready CSS file for Mania Map Analyzer Overlay. Let the user's brief determine the layout, which data appear, the visual hierarchy, and the look. If the brief is empty, use the request in the message that accompanies this reference. Make any design decisions the user leaves open.

For a redesign, decide what the widget needs to show and where it belongs, then develop a visual style that fits the brief. The Default card provides the data hooks. Keep its layout where the user asks to preserve it. For a targeted revision, follow the requested scope. Check that the CSS implements each explicit request through the actual selectors. Return the complete stylesheet ready to import.

## Technical reference

- The skin is a UTF-8 `.css` file appended after the Default stylesheet. The app supplies and updates the rendered values.
- `html.overlay-layout-custom` is the skin scope. `[data-overlay-host-root]` is the card. `.launcher-transparent-overlay` identifies the floating widget.
- `--overlay-host-width` is the floating card's unscaled width. `--overlay-preview-width` is the fitted width of the launcher preview. The host handles resize and applies the floating card's scale.
- `.overlay-map-loading` and `aria-busy="true"` indicate pending analysis. `[hidden]`, `—`, or empty text indicate unavailable values. The last rated play has its own rate independent of the current chart selection. Preserve these states, the host scale, and the resize handles.
- Default sets the grid, individual `grid-row` placements, and the card's `height`, `min-height`, and `max-height` with `!important`. Override the relevant declarations with sufficient specificity inside the skin scope for a different layout. The interaction stylesheet loads after the skin, so account for its order and selector specificity when overriding it. When hiding a group, adjust its track and gaps. Check readability in a narrow preview and stable geometry as maps load.

| Node | Contents |
| --- | --- |
| `.main-card[data-overlay-host-root]` | The root card. Its child groups can appear in a different order. |
| `.status-row` | The chart heading `#status`. |
| `#overlay-comp-meta` | `.overlay-comp-map` with mapper, difficulty and rate, plus `#overlay-play-result` with the last play. |
| `#overlay-comp-summary` | The rating group `.overlay-comp-summary-rating`, BPM, and the `#overlay-summary-rc-dan-card` and `#overlay-summary-ln-dan-card` cards. |
| `#overlay-comp-chart` | The skill rows. The number is nested inside `.overlay-comp-bar`. |
| `#overlay-difficulty-timeline` | The chart difficulty graph. |

When repositioning nested groups, `display: contents` can promote children into the new grid where needed. For example, the last-play panel sits inside `#overlay-comp-meta`, which affects its placement in the card grid.

## Data by source

| Value and CSS hooks | osu!stable / osu!lazer / Etterna |
| --- | --- |
| Chart title, mapper, difficulty, rate · `#status`, `#overlay-comp-mapper`, `#overlay-comp-version`, `#overlay-comp-rate` | Selected chart metadata and rate |
| Stars and method · `#overlay-summary-star`, `#overlay-summary-star-method` | When available for the chart |
| BPM · `#overlay-summary-bpm` | When tempo is available |
| Overall MSD, provider and skill bars · `#overlay-summary-msd`, `#overlay-summary-overall`, `#overlay-summary-overall-method`, `#overlay-comp-chart` | Local calculation at the selected rate |
| Keys, LN share, RC/LN DAN · `#overlay-summary-star-meta`, `#overlay-summary-rc-dan`, `#overlay-summary-ln-dan` | Local chart analysis |
| Rice/LN difficulty over time · `#overlay-difficulty-timeline` | When the calculator provides a timeline |
| Playhead on the difficulty graph · `#overlay-difficulty-timeline-cursor` | The playhead can be unavailable |
| Most recent rated play, accuracy, rate, estimated DAN · `#overlay-play-result`, `#overlay-play-result-value`, `#overlay-play-result-details`, `#overlay-play-dan` | Latest matching locally saved play |
| Accuracy over time · `#overlay-play-accuracy` | When replay timings or saved samples are available |

- `--overlay-comp-cover` holds the chart background when available.
- `#overlay-summary-msd` contains a formatted MSD and provider. `#overlay-summary-overall` and `#overlay-summary-overall-method` contain the same values separately within `.overlay-comp-overall`, which is hidden by the Default CSS.
- Skill rows are `.overlay-comp-column`. Each has a label `.overlay-comp-label` and a rail `.overlay-comp-barbox` containing `.overlay-comp-bar` with its value `.overlay-comp-number`. `--overlay-value` and `--overlay-color` are supplied by the renderer on the bar. `--overlay-comp-count` is the number of rendered skills.
- The Default CSS hides `#overlay-play-dan` and `#overlay-play-accuracy`. Their `[hidden]` state reflects the availability of the underlying data.

## Element IDs in this build

{{elementIds}}
