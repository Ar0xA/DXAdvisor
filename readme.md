# DX Advisor 0.2b

DX Advisor is a small C# and Avalonia desktop app for amateur radio operators. Enter your Maidenhead locator and it ranks your chosen bands by recent activity around you. You can compare bands while your radio listens on just one.

## Get started

Download the [Windows or Linux x64 build](https://github.com/Ar0xA/DXAdvisor/releases/tag/0.2b). Both packages include .NET 8.

- **Windows** — Extract the ZIP and open `DXAdvisor.exe`.
- **Linux** — Extract the tarball and run `./DXAdvisor` from the extracted directory. The desktop needs X11 or XWayland and the usual font and X11 libraries.

Choose **Try sample** for a simulated dashboard. For live monitoring, enter a four- or six-character grid, select your bands and modes, and choose **Start monitoring**. Add your callsign to see who reports your signal. Select the WSJT-X `ALL.TXT` log to include your local decodes. A blank path enables automatic detection.

## Reading the dashboard

The highest-ranked band appears at the top with its busiest reported mode. Area activity contributes up to 72 points, WSPR paths up to 20, and personal reports up to 8. Each remote call counts once per group and band. Newer observations carry more weight. A score measures relative evidence for propagation, not a probability of completing a contact.

**Spot alerts** shows the reporting receiver and grid when available. Distance alerts compare the reported path with your band limit. A distant 2m or 70cm spot describes a recent path. One report cannot predict the next opening.

Drag a dotted handle to swap cards. Drag a divider to resize. Use **Options → Cards → Reset all cards** to restore the initial layout.

## Watch a station

Open **Watchlist** on the dashboard and enter calls or prefixes. For example, each of these lines is a separate entry.

```text
K1ABC
3Y0*
4U1UN | United Nations HQ
DP0GVN | Antarctica
```

A label after `|` marks a Rare station. Exact calls get live worldwide monitoring through PSK Reporter. Prefixes match reports received by the app. **DXpedition alerts** watches calls from the current calendar and requires a recent matching report.

Under **Options → Pop-ups**, choose which spots qualify, set quiet hours, and control repeat intervals and keyboard focus. **My own grid** uses the receiver’s four-character square. **Nearby** uses a radius around your locator. Both accept your own decodes. **Options → Distances** sets thresholds per band in kilometres. Use `0` to disable a band’s distance trigger.

## Sources and privacy

Open **Sources & scoring** or **Check sources** to see last checks, successful responses, observation times, and retry times in UTC. Reports expire after 30 minutes. DX Advisor excludes Kp measurements older than six hours and calendar downloads older than 36 hours. You can switch each source on or off in **Options → Sources**.

- [PSK Reporter](https://pskreporter.info/) by Philip Gladstone supplies recent decodes. Tom Fanning M0LTE provides the [live stream](https://mqtt.pskreporter.info/). The app uses your grid and selected calls for queries and subscriptions.
- [WSPR.live](https://wspr.live/) provides beacon paths for your grid. PSK Reporter can also supply WSPR reports.
- The [Reverse Beacon Network](https://www.reversebeacon.net/) via [Carrier Wave](https://carrierwave.app/) supplies a recent sample and reports for your callsign.
- [NOAA SWPC](https://www.swpc.noaa.gov/products/planetary-k-index) supplies the planetary Kp index. [HamDXMap](https://hamdxmap.com/en/expeditions/calendar) supplies the DXpedition calendar.
- WSJT-X decodes are read locally. Your preferences, watchlist, and card layout are stored in `DXAdvisor/station.json` under your local application data directory.

## Polling and rate limits

PSK Reporter history uses **one request across the entire app every five minutes**. The first lookup checks your grid. Your station and up to three exact watchlist or Rare calls then take turns with the grid. With all five lookups active, each gets a turn about every 25 minutes. The shared timer survives restarts. The live MQTT connection continues independently.

| Service | Normal interval | Why |
| --- | --- | --- |
| [PSK Reporter history](https://pskreporter.info/pskdev) | 5 minutes between requests | Shared across all history lookups per the developer guidance |
| [PSK Reporter live](https://mqtt.pskreporter.info/) | Continuous | One filtered stream, 60-second keepalive, reconnect delays of 5 to 120 seconds |
| [WSPR.live](https://wspr.live/) | 5 minutes | One time- and band-limited query for the grid |
| [RBN via Carrier Wave](https://carrierwave.app/manual/developers/api/) | 1 minute for a sample, 3 minutes for your call | Service-wide pause on throttling |
| [NOAA Kp](https://www.swpc.noaa.gov/products/planetary-k-index) | 10 minutes | A conservative interval for geomagnetic conditions |
| [DXpeditions](https://hamdxmap.com/en/expeditions/calendar) | Daily | Matches the calendar’s suggested sync period |
| Local WSJT-X log | 1 minute | Reads the end of the file locally |

The app checks due work roughly once a minute. A server may extend the wait using its cache policy or retry headers. **Check sources** shows the next planned check in UTC. During an outage, reports keep their original timestamps. Band scores and alerts exclude spots older than 30 minutes. Kp expires after 6 hours and calendar matching pauses after 36 hours without a successful refresh.

##images
<img width="1148" height="834" alt="image" src="https://github.com/user-attachments/assets/a957999c-ce3c-4668-b458-b521c5979b1e" />
<img width="1220" height="892" alt="image" src="https://github.com/user-attachments/assets/a29bb691-1d1c-4055-8acf-6e1eb67d7828" />
<img width="1211" height="886" alt="image" src="https://github.com/user-attachments/assets/dffb6d83-cd6e-448d-8ff8-0d372575a146" />
<img width="538" height="258" alt="image" src="https://github.com/user-attachments/assets/4ad88395-a393-4e73-95a2-e6cc2f2642e5" />




## Build from source

Install the .NET 8 SDK. From the project directory, run the offline checks and launch the app.

```sh
dotnet run -c Release -- --self-test
dotnet run -c Release
```

[GitHub Actions](https://github.com/Ar0xA/DXAdvisor/actions/workflows/build.yml) publishes and runs the checks on Windows x64 and Linux x64. Each successful job uploads its package as a workflow artifact.

## License

DX Advisor is released under the [MIT License](LICENSE).
