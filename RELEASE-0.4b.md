DX Advisor 0.4b lets you choose which spots appear on the dashboard and which trigger desktop pop-ups. For example, you can follow your watchlist silently and get a pop-up when a rare station appears.

**Updated 0.4b build** — If you already have 0.4b, download the package again to get the new notification styles and sizing fix. The version number is unchanged, so the app won’t prompt you to update.

## What’s new

- **Independent alert controls.** Open **Options → Notifications** to set Spot alerts and Pop-ups separately for each category. Turning off desktop pop-ups preserves your choices.
- **Separate station lists.** Open **Watchlist** to switch between regular calls and **Rare stations**. Rare labels are optional. Spots appear newest first by default, with an option to keep RARE stations at the top.
- **Two notification styles.** Under **Options → Pop-ups**, choose **DX Advisor** (default) or **System notifications**. Use **Test pop-up** to preview either style. Windows or Linux controls the position and duration of system notifications. DX Advisor falls back to its own pop-up if the service is unavailable.
- **Customizable DX Advisor pop-ups.** Choose any corner or the center of the screen and a duration of 3–60 seconds. The default is 10 seconds at the bottom right.
- **Easier scanning.** Color-coded tags and relative timestamps make new activity easier to spot. Scroll through all matching alerts, including those beyond the previous 100-row limit.

## Fixes

- Older or hidden reports could displace a fresh spot for the same call, band and mode. The dashboard now shows the newest eligible report.
- Possible special events can still trigger alerts when the same callsign is on a muted watchlist.
- Changing the notification radius keeps band scoring on the same 180 km regional basis.
- Changing alert preferences keeps monitoring active and preserves the reports on screen.
- DX Advisor pop-ups size themselves to the final text layout to reduce excess space and clipping at different display scales. They calculate their position before appearing to reduce flicker.

## Updating from 0.3b

Close DX Advisor, extract the new package and launch it. Your saved station, watchlist, rare stations and pop-up preferences carry over. Receiver and continent filters are now under **Options → Filters**.

- **Windows x64** — Extract `DXAdvisor-win-x64.zip` and open `DXAdvisor.exe`.
- **Linux x64** — Extract `DXAdvisor-linux-x64.tar.gz` and run `./DXAdvisor`.

Both packages include .NET 8.
