# Desktop UI review · 0.7b

**Can an operator still pick a band quickly?** In sample mode the leading band, mode counts and reach remain visible without opening anything. The dashboard adds one action, **Why this band?**. The weight sliders stay out of sight unless the operator chooses Custom.

## What changed during review

| Observation | Revision |
| --- | --- |
| The first explanation repeated the whole scoring formula and obscured alerts. | Lead with the main reason and freshness. Expand the score to see the components. |
| A blank graph appeared immediately after startup. | Show history after two sampled minutes. Leave gaps for missing samples. |
| At 730 × 510, the last slider and transmission switch required scrolling. | Place the switch beside the profile and tighten the slider rows. All six weights fit at the minimum size in the tested layout. |
| The reset notice still said Balanced after another edit. | Clear it on the next change. Keep reset separate from saving and allow Cancel. |

## How we checked

We adapted 100 simulated task profiles to the desktop and ran an automated Avalonia UI case for each. The original profiles include phone tasks, so the checks cover shared desktop controls and selected task-specific behaviour. These are **100 passing regression cases**, with no human votes or satisfaction scores.

| Original task focus | Cases | Desktop review focus |
| --- | ---: | --- |
| Filtering and radio operation | 25 | Switch ranking between Overall, modes and distance. Keep the explanation available. |
| Monitoring, privacy, sources and reliability | 24 | Check opt-in defaults, invalid UDP port handling and port reset. |
| Watchlists and notifications | 17 | Keep watchlist and alert controls available alongside scoring. |
| Setup and navigation | 16 | Check the default view, profile selection, reset, save and cancel. |
| Accessibility, compact layout and display | 18 | Check small windows, readable labels, reset focus and when sliders appear. |

The cases exercised widths of 830, 999, 1000, 1010 and 1200 logical pixels, including both sides of the pinned HF breakpoint. We inspected screenshots separately and launched the packaged Linux build on a virtual display. The scenario runner used sample data. It did not measure task completion time, screen-reader output or accuracy under real propagation conditions.

## Remaining questions for operators

- Can a new operator explain the difference between **Rank by** on the dashboard and **Scoring** in Options?
- Do users understand that excluding their transmissions still leaves **Heard me** visible?
- Can keyboard and screen-reader users follow a band as its position changes during a live opening?
- Do the percentages make sense when adjusting one slider changes the other shares?

## Forecast follow-up

All 100 desktop scenarios opened **What can I work?** with fixture data, checked the forecast panel dimensions, verified the off default, switched between local and server controls, rejected a blank server and reset the forecast settings. Review of the minimum-size settings screenshot revealed a stale error after switching away from the server. Changing the source now clears it.

A separate calculation in the headless Linux window used JO22 to PM95 on five HF bands. It took about 1.8 seconds in the background and about 5 ms to render the cached result in one run. This measures a desktop test build. Real-world propagation accuracy, phone performance and subjective usability still need field checks.

### Simulated reviewer feedback

Three reviews covered operator profiles 1–34, setup profiles 35–74 and accessibility profiles 75–100. Each group rechecked the changes it requested and found its issues addressed.

- Show the starting grid and destination together. Use **Other grid** for manual entry.
- Keep all three comparison columns. Restrict recommendations for now and later to the station’s selected modes.
- Add accessible names for the fields and ratings and announce the result summary. Keep the route and summary visible while longer tables scroll.

[Desktop forecast preview](forecast-preview.png) shows an actual local calculation for the sample station. The Linux worker averaged 48–51% of one CPU core and peaked at about 66–67 MiB of resident memory during three tests. It exited after each route. All 402 band, mode and hour results matched the earlier implementation. This checks implementation consistency. It does not validate the predictions against real contacts.

### Recommendation-first layout

The simulated reviews found that a wall of identical ratings hid the best time to try again. The revised desktop panel puts the suggestion above the table and collapses the comparison when all available ratings are difficult. The dashboard shortcut opens the forecast directly. All three groups approved the revised renders. The 100 scenarios also checked the shortcut, the result after closing the panel, and access to global conditions. A separate low-rating case exercised the collapsed table.

### Destination and scrolling checks

All 100 desktop scenarios scrolled the forecast rows and verified that the FT8 heading stayed in place. The tests checked the dashboard summary with Tokyo, San Francisco and a custom locator. Separate checks covered scrolling inside the expanded low-rating comparison and technical details. Opening technical details temporarily hides the comparison to keep the panel compact.
