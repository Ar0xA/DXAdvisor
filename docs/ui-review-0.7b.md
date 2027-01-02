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
