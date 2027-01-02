# DX Advisor 0.7b

See the [release plan](https://github.com/Ar0xA/DXAdvisor/blob/main/ROADMAP.md) for milestones and verification criteria.

DX Advisor is a small C# and Avalonia desktop app for amateur radio operators. Enter your Maidenhead locator and it ranks your chosen bands by recent activity around you. You can compare bands while your radio listens on just one.

## Get started

Download the [desktop build for your platform](https://github.com/Ar0xA/DXAdvisor/releases). All packages include .NET 8.

- **Windows** — Extract the ZIP and open `DXAdvisor.exe`.
- **Linux** — Extract the tarball and run `./DXAdvisor` from the extracted directory. The desktop needs X11 or XWayland and the usual font and X11 libraries.
- **macOS on Apple Silicon (M series)** — Extract `DXAdvisor-osx-arm64.zip`, move `DX Advisor.app` to Applications and open it. This preview is ad-hoc signed and has no Apple notarization. macOS may block it on first launch. Alerts appear inside the visible app window. System notifications and full-screen detection are unavailable on Mac.

**Station & Bands** opens in a separate dialog on first launch. Reopen it from the dashboard to change settings. In **Station & Bands**, **Options** and **Watchlist**, closing the dialog with **X** or **Alt+F4** works like Save. Use **Cancel** or **Esc** to discard changes. Choose **Try sample** for a simulated dashboard. For live monitoring, enter a four- or six-character grid, select your bands and modes, and choose **Start monitoring**. Add your callsign to see who reports your signal. Select the WSJT-X `ALL.TXT` log to include your local decodes. A blank path enables automatic detection.

DX Advisor checks GitHub for newer releases (including betas and release candidates for preview users) at startup and once a day while open. **Update now** opens the release page in your browser so you can download the new build. **Skip this version** hides the notice for that release only.

## Reading the dashboard

Select **HF outlook** under Kp for global day and night estimates from [W5MMW](https://solar.w5mmw.net/). Ratings load on demand when **Planetary Kp** is enabled. If W5MMW is unavailable, incomplete or stale, DX Advisor checks [HamQSL by N0NBH](https://www.hamqsl.com/solar.html) at most once per hour. The footer identifies the provider and UTC observation time. Ratings expire after six hours. The app returns to W5MMW when its full table is available again. They do not affect band scores. Sample mode uses simulated ratings. Choose **Pin to dashboard** in the outlook to keep the table in the banner and refresh it automatically. The pin is remembered. Below 1000 logical pixels wide, the outlook returns to a flyout until the window widens again.

**What can I work?** compares FT8, CW and SSB for a destination. Forecasts are off by default. Choose local calculation during station setup or open **Options → Forecasts** later. On the dashboard, select **Forecast**, pick a city or enter a four-character locator under **Other grid**, then select **Check**.

The first line suggests a band and mode to try now. If your modes look difficult and a better hour is available, it suggests when to try instead. Times are UTC. The dashboard summary shows the city for a preset destination or the locator for a custom grid. The FT8, CW and SSB headings stay visible while you scroll the bands. Close **Technical details** to return to the comparison. The comparison covers your selected HF bands from 80m through 10m. If all estimates are difficult, open **Compare bands now** to see the table. A dash means no estimate. Forecasts leave live rankings and alerts unchanged.

- **Calculate locally** runs [WU6P’s VOACAP port](https://github.com/WU6P/VOA/tree/65a3d0e7f77a2faa8b8b18348f9e292b85ac0460) in the background on request. The app keeps up to six hourly results per route in memory, ending at the UTC month boundary. It never schedules a new calculation. The local Linux engine needs glibc 2.38 or newer. The results describe typical days this month. A real contact also depends on local noise, the other station and current conditions.
- **Use my OpenHamClock server** requires [your own instance](https://github.com/accius/openhamclock/blob/main/docs/API.md#rate-limits--courtesy). Enter its HTTPS origin or an HTTP loopback address such as `http://localhost:3000`. Checking a path sends both four-character grid centres, power, mode and an isotropic antenna setting to the server. It sends no callsign. Results are reused for the current UTC hour. The server may use its own estimate or ITU-R P.533. A failed request never switches providers.
- **Restore forecast defaults** turns forecasts off, clears the server address and restores 100 W and dipole antennas. [Model assumptions and source data](Propagation/README.md) explain the ratings.

**Band activity** shows one row per selected band. The heading shows the notification receiver scope `[Own]`, `[Nearby]` or `[Any]`. Hover over it for the grid or radius. This reflects **Options → Filters → Who heard the station?**; even with **Any**, scores use regional and personal activity, not worldwide totals. **Rank by** changes the order and the banner immediately: choose **Overall** (default), a mode for its unique call count, **WSPR** (when selected) for beacon activity or **DX distance** for the farthest known path. Sorting does not change monitoring or alerts. The overall score is not a probability of making a contact.

Each mode column counts distinct calls from regional and personal reports. Hover over a cell for sources, frequency and the latest station pair. Colours compare only within that mode: green requires at least five calls and 70% of the busiest band’s count, yellow requires two and 35%, orange means limited activity, and a dash means no evidence. Turning off WSPR in **Station & Bands** hides it from the mode columns, banner and **Rank by** menu. Beacon data still contributes to the overall score and its tooltip.

Choose **Why this band?** for the main reason, receiver count and latest report time. Select a band with reports to inspect it directly. Expand **Overall score** for the full breakdown. After two minutes with samples, the graph shows up to one hour of overall scores in memory. Gaps include time spent minimized. Changing station or scoring settings starts a new history.

**Limited data** on an overall recommendation means reports are ageing, live history is incomplete, a relevant feed has failed, fewer than two receivers reported the band, or the reach estimate uses fewer than five located calls. Open the explanation for the reason. The warning does not change the score.

### Choose a scoring profile

In **Options → Scoring**, **Balanced** keeps the original weights. **DX hunter** favours reach and geographic spread. **Activity** favours busy and rising bands. **My station** emphasizes personal reports. **Regional** uses regional activity and trend only. **Custom** lets you adjust the six weights. DX Advisor converts them to shares of 100%. At least one weight must be positive.

**Exclude my transmissions** ignores reports of your station transmitting when computing Band activity, including mode counts and distances. Your own received decodes, **Heard me** list and alerts stay available. Set your callsign in **Station & Bands** for this filter to work.

**Restore scoring defaults** selects Balanced, restores all six custom weights and turns off the exclusion. Choose **Save options** to apply or **Cancel** to discard. Your station, watchlist, distance thresholds and notification rules stay unchanged.

### Balanced score

Hover over a score or the banner for the six components. One call can appear in several mode cells, but it contributes only once per scoring group on a band. The newest report per call gets a weight that halves every 12 minutes. Global-only reports and modes inferred from a POTA frequency are excluded. These are relative indicators, not predictions.

| Component | Points | Evidence |
| --- | ---: | --- |
| Regional activity | 35 | Square root of the ratio of weighted non-beacon calls to the busiest selected band, with a minimum denominator of 20 weighted calls. |
| DX reach | 25 | Number and share of distant calls, plus the 90th percentile of known station distances. DX starts at 1,500 km on HF and 300 km at 50 MHz and above, independent of alert limits. |
| Geographic spread | 15 | Continents, two-letter Maidenhead fields and eight compass sectors. Unknown locations are excluded. |
| Personal | 10 | Non-beacon stations you heard or that heard you. |
| WSPR | 5 | Unique beacon calls, including personal paths, with diminishing returns as more beacons report. WSPR does not contribute to the five other components. |
| Trend | 10 | Distinct regional non-beacon calls in the last 15 minutes versus the preceding 15. Rising ↑, stable → or falling ↓ uses a 20% change relative to the larger count. A rise from zero requires a full 30 minutes of continuous live coverage. Incomplete live history or fewer than five calls in both intervals produces a dash and no trend points. |

Reach and spread are discounted for older observations and samples below five located calls. The banner’s reach is the 90th percentile, not the single farthest report. **DX distance** still sorts by the farthest known path. Kp of 5 or more reduces the final HF score by 10%.

**Spot alerts** shows the latest eligible report per call, band and mode, with its age, UTC time, receiver and grid when available. Scroll through the full list to see older reports. Distance alerts compare the reported path with your band limit. A distant 2m or 70cm spot describes a recent path. One report cannot predict the next opening.

The main window remembers its size, position and maximized state between sessions. If the previous monitor is disconnected, the window moves onto an available display.

Drag a dotted handle to swap cards. Drag a divider to resize. Use **Options → Appearance → Reset all cards** to restore the initial layout.

## Diagnostic logging

**Options → Logging** opens the log settings and provides an **Open log folder** button. Normal records app starts, clean exits, connection problems and failures. Debug adds source timings and counts. Trace adds requests and scan activity. Logs omit request URLs, raw reports and exception messages.

The desktop app keeps one rolling file, `DXAdvisor.log`, in the profile’s `logs` directory. The default window is 60 minutes. Choose 1–10,080 minutes. Expired entries are removed each minute while running and on startup. Shortening retention takes effect when you save. A sudden process termination may leave no final entry.

## Watch a station

Open **Watchlist** on the dashboard or **Options → Notifications → Edit watchlist and rare stations**. Choose **Save both lists** when you finish. If you opened the editor from Options, save Options too.

- **Watchlist** accepts up to 30 calls or prefixes such as `K1ABC` and `JA1*`, separated by commas or new lines.
- **Rare stations** accepts up to 100 entries, one per line. Both `HV0A` and `4U1UN | United Nations HQ` count as rare. The label is optional. Enable **Keep RARE stations at the top** here to pin rare spots.

Under **Options → Notifications**, set **Spot alerts** and **Pop-ups** separately for each list. A station can still trigger another enabled rule, such as DX distance.

Exact calls get live worldwide monitoring through PSK Reporter. Prefixes match reports received by the app. Use **Options → Notifications → Notify me about → DXpeditions** to choose spot alerts and pop-ups for recent reports matching the current calendar. By default, DXpedition spots in **Spot alerts** follow **Options → Filters → Who heard the station?** Enable **Options → DXpeditions → Include worldwide DXpedition spots** to show reports from all receivers without changing pop-up notifications.

Enable **Options → Notifications → Possible special events** to spot anniversary-style calls such as `PA100RADIO`, `DL75DARC` and `GB80VE` in incoming reports. These are marked **EVENT?**, not confirmed events. The heuristic is off by default, respects receiver and continent filters and does not add PSK requests. US 1×1 detection remains separate.

**Parks on the Air (POTA)** spots show the park reference and follow **Options → Filters → Who heard the station?** The park grid is not the receiver grid. For **My own grid** or **Nearby**, DX Advisor needs a matching reception report (activator, band and mode) or your own decode. Use **Options → Filters → Include worldwide POTA spots** to include worldwide listings on the dashboard. The **POTA** row under **Notifications** controls each channel separately.

Local WSJT-X `CQ POTA` messages appear even when the park is unknown. A current schedule can identify the park for a matching report, marked **scheduled**; the schedule alone never triggers an alert. Park listings expire at the earlier of the POTA expiration and the normal 30-minute limit. Self-reported QRT listings are ignored.

**DX Cluster** reads G7VRD spots, including CW and SSB and park references in comments. If no mode is given, DX Advisor checks the comment and then the same activator’s POTA frequency (within 1 kHz). Unresolved modes are excluded. For missing receiver grids, only a single unambiguous grid from recent PSK Reporter observations of the same receiver is used. Unknown receivers do not qualify for local alerts. Both sources can be disabled under **Options → Sources**.

Under **Options → Filters → Hide stations from**, select continents to hide them from both Spot alerts and desktop notifications. **Show all** clears these filters. They take precedence over worldwide POTA and DXpedition display and leave band scores and personal reception lists unchanged. The app estimates the station’s continent offline from its reported grid using a one-degree land mask derived from [Natural Earth](https://www.naturalearthdata.com/) (public domain), falling back to amateur radio callsign prefixes. Estimates can be imperfect near borders and for portable or unusual callsigns. Unidentified stations remain visible.

Under **Options → Notifications**, choose which matches appear in Spot alerts and which trigger pop-ups. Turning off **Desktop pop-ups** preserves your choices. **Include WSPR reports** allows WSPR reports that match an enabled rule when WSPR is selected in **Station & Bands**.

Choose a notification style under **Options → Pop-ups**. **Test pop-up** previews your choice before saving. Maximum spot age, repeat interval and quiet hours apply to both styles.

- **DX Advisor** (default) lets you choose position and duration (3–60 seconds). The default is 10 seconds at the bottom right. Use the **×** in the top-right corner to dismiss an alert early. Other clicks pass through to your active window. Dismissing an alert keeps its repeat interval and allows the next queued alert to appear. If passive desktop windows are unavailable, alerts appear inside DX Advisor.
- **System notifications** uses the Windows notification area or the Linux desktop notification service. Your system controls placement, duration and Do Not Disturb. If delivery fails, DX Advisor uses its own pop-up with your saved position and duration.

Under **Options → Filters**, **My own grid** uses the receiver’s four-character square. **Nearby** uses a radius around your locator. Both accept your own decodes. **Options → Distances** sets thresholds per band in kilometres or miles. Use `0` to disable a band’s distance trigger.

For games or presentations, enable **Options → Pop-ups → Pause pop-ups during full-screen apps**. It is off by default. It pauses both styles while a foreground app is detected in full screen. Spot alerts remain available. DX Advisor drops the queued pop-ups and resumes with new reports. On Linux this relies on the X11 window manager reporting the active window and its full-screen state. Native Wayland apps may be undetectable.

When minimized, DX Advisor keeps collecting reports and checking enabled pop-ups. It skips band scoring and dashboard updates until you restore the window.

## Reliability and recovery

Only one desktop instance can write to the same profile. Settings are saved atomically; the previous readable version is kept as a backup. After a failed settings load, check your station and source selections before monitoring.

Simultaneous notifications are queued, one per call, band and mode. The repeat interval starts when DX Advisor shows a pop-up or the desktop accepts a notification. Do Not Disturb can hide accepted notifications. Expired or withdrawn spots leave the queue. Notification candidates are selected independently of the representative dashboard report. A POTA or DXpedition tag does not hide an independently qualifying watched or rare station.

Live history merges matching reports before scoring. A 50,000-report budget evicts from the busiest mode first. **Check sources** reports incomplete live coverage when the budget is exceeded. PSK target snapshots remain eligible until expiry when live reception resumes. The dashboard continues processing live data while HTTP feeds are pending. Changing station settings cancels outstanding collection work.

## Sources and privacy

**Options → Sources → Network → Use public DNS if the system lookup fails** is off by default. When enabled, failed system lookups for known feed, PSK live and update hosts can use DNS over HTTPS via Cloudflare (1.1.1.1), then Google (8.8.8.8). The resolver receives the hostname, not your callsign, grid or feed query. This may bypass local DNS filtering. It does not change system settings or disable certificate checks. Fallback uses IPv4 and caches answers for up to five minutes. It does not retry HTTP errors, rate limits or TLS failures. Existing feed cooldowns still apply.

Open **Sources & scoring** or **Check sources** to see last checks, successful responses, observation times, and retry times in UTC. Reports expire after 30 minutes. DX Advisor excludes Kp measurements older than six hours and calendar downloads older than 36 hours. You can switch each source on or off in **Options → Sources**.

- [PSK Reporter](https://pskreporter.info/) by Philip Gladstone supplies recent decodes. Tom Fanning M0LTE provides the [live stream](https://mqtt.pskreporter.info/). The app uses your grid and selected calls for queries and subscriptions.
- [WSPR.live](https://wspr.live/) provides beacon paths for your grid. PSK Reporter can also supply WSPR reports.
- The [Reverse Beacon Network](https://www.reversebeacon.net/) via [Carrier Wave](https://carrierwave.app/) supplies a recent sample and reports for your callsign.
- [NOAA SWPC](https://www.swpc.noaa.gov/products/planetary-k-index) supplies the three-hour planetary Kp index. If that feed is stale or invalid, DX Advisor tries [NOAA’s one-minute estimate](https://services.swpc.noaa.gov/json/planetary_k_index_1m.json). If NOAA is unreachable, [W5MMW](https://solar.w5mmw.net/) provides a separate copy of NOAA data. W5MMW reports the overall snapshot time, not the exact Kp interval. Hover over Kp to see the source and timestamp. The **Planetary Kp** switch controls all three feeds. [HamDXMap](https://hamdxmap.com/en/expeditions/calendar) supplies the DXpedition calendar.
- WSJT-X decodes are read locally. Your preferences, watchlist, and card layout are stored in `DXAdvisor/station.json` under your local application data directory.

## Polling and rate limits

PSK Reporter history uses **at most one request every five minutes**. With healthy live reception, history alternates between the grid and your station (about ten minutes per lookup, or five for the grid alone). If live monitoring is disabled, disconnected or quiet for three minutes, a third turn rotates through eligible exact targets, one per turn. With both grid and station enabled, four targets therefore take about an hour to cycle through. This is limited fallback coverage, not a complete replay. Service throttling can extend these intervals. The shared timer survives restarts.

Live monitoring uses a single MQTT connection. Changes to the watchlist, receiver scope or active DXpeditions update the topic filters without clearing live reports. Active DXpeditions get worldwide subscriptions only for **Anywhere** or **Include worldwide DXpedition spots**, unless separately watched. Prefixes and POTA matching use incoming reports rather than additional callsign subscriptions.

| Service | Normal interval | Why |
| --- | --- | --- |
| [PSK Reporter history](https://pskreporter.info/pskdev) | 5 minutes between requests | Shared across all history lookups per the developer guidance |
| [PSK Reporter live](https://mqtt.pskreporter.info/) | Continuous | One filtered stream, 60-second keepalive, reconnect delays of 5 to 120 seconds |
| [WSPR.live](https://wspr.live/) | 5 minutes | One time- and band-limited query for the grid |
| [RBN via Carrier Wave](https://carrierwave.app/manual/developers/api/) | 1 minute for a sample, 3 minutes for your call | Service-wide pause on throttling |
| Path forecasts | Local VOACAP or your OpenHamClock instance | Off by default. Only on request. |
| HF outlook | W5MMW every 10 minutes, HamQSL at most hourly | Only when requested or pinned. HamQSL is a fallback. |
| Planetary Kp | 10 minutes per endpoint | NOAA first; backups only when needed |
| [Parks on the Air](https://pota.app/) | 1 minute for spots, 15 minutes for schedules | No station details sent |
| [G7VRD DX Cluster](https://api.g7vrd.co.uk/spots/recent) | 2 minutes | Last 30 minutes of cluster reports; no station details sent |
| [DXpeditions](https://hamdxmap.com/en/expeditions/calendar) | Daily | Matches the calendar’s suggested sync period |
| [HamQTH](https://www.hamqth.com/developers) DX Cluster and RBN | 2 minutes each when enabled | Global samples without sending a callsign or locator |
| WSJT-X UDP | Incoming messages when enabled | Localhost only, evaluated on the next dashboard refresh |
| Local WSJT-X log | 1 minute | Reads the end of the file locally |

**Optional sources** are off by default. HamQTH supplies additional cluster and RBN reports. The same transmission may be seen by several services. Scores count distinct calls within each group. RBN groups use the newest signal time. Skimmer and callbook locations can be approximate. Country-only estimates are ignored.

To receive [WSJT-X UDP](https://github.com/saitohirga/WSJT-X/blob/master/Network/NetworkMessage.hpp), enable **Options → Sources → WSJT-X · receive local UDP decodes**. In WSJT-X set the UDP server to `127.0.0.1` and the same port (default `2237`). Choose a free port if another application uses it. DX Advisor listens for Status and fresh Decode messages, ignores replayed, low-confidence and off-air decodes, and sends no commands. You can keep the file reader enabled. Identical reports merge.

The app checks for due work at least once a minute during normal monitoring, waking earlier for shorter feed deadlines. Source status shows **Checking** while waiting for the first response. WSPR and RBN skip malformed records in otherwise usable responses. For HTTP feeds, failed DNS lookups schedule DNS-only checks after 30 seconds, 1 minute, 2 minutes and then every 5 minutes. Connection failures use the same backoff, except that PSK history and WSPR keep a five-minute minimum after an ambiguous send. After DNS recovers, the next eligible request resumes normal polling. Timeouts retain the existing retry interval. Repeated HTTP 5xx errors double the retry interval up to an hour. HTTP 429 and longer server retry deadlines take precedence. **Check sources** displays retry countdowns during monitoring. A server may extend the wait using its cache policy or retry headers. **Check sources** shows the next planned check in UTC. During an outage, reports keep their original timestamps. Band scores and alerts exclude spots older than 30 minutes. Kp expires after 6 hours and calendar matching pauses after 36 hours without a successful refresh.

## Screenshots

DX Advisor 0.7b in sample mode with the HF outlook pinned beside Kp.

![Dashboard showing day and night HF ratings, band activity led by 20m, and recent spot alerts](https://raw.githubusercontent.com/Ar0xA/DXAdvisor/main/docs/screenshots/0.7b/dashboard.png)

<details>
<summary>Station &amp; Bands, scoring, notifications and logging</summary>

### Station & Bands

![Grid square, callsign, band and mode selection, and the optional WSJT-X log path](https://raw.githubusercontent.com/Ar0xA/DXAdvisor/main/docs/screenshots/0.7b/station.png)

### Scoring

![Balanced profile, transmission filter and Restore scoring defaults](https://raw.githubusercontent.com/Ar0xA/DXAdvisor/main/docs/screenshots/0.7b/scoring.png)

### Notifications

![Separate controls for spot alerts and desktop pop-ups by alert type](https://raw.githubusercontent.com/Ar0xA/DXAdvisor/main/docs/screenshots/0.7b/options.png)

### Logging

![Diagnostic logging set to Normal with the default 60-minute retention](https://raw.githubusercontent.com/Ar0xA/DXAdvisor/main/docs/screenshots/0.7b/logging.png)

</details>

## Build from source

Install the .NET 8 SDK. From the project directory, run the offline checks and launch the app.

```sh
dotnet run -c Release -- --self-test
dotnet run -c Release
```

[GitHub Actions](https://github.com/Ar0xA/DXAdvisor/actions/workflows/build.yml) publishes and runs the checks on Windows x64, Linux x64 and macOS Apple Silicon. Each successful job uploads its package as a workflow artifact.

## License

DX Advisor is released under the [MIT License](LICENSE).
