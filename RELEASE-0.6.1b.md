DX Advisor 0.6.1b adds a day and night HF outlook, local diagnostic logging and the first Apple Silicon preview.

## Download

All three packages include .NET 8. Close the previous version before updating. Station settings, lists and filters carry over.

| Platform | Package | Start |
| --- | --- | --- |
| Windows x64 | `DXAdvisor-win-x64.zip` | Extract and run `DXAdvisor.exe` |
| Linux x64 | `DXAdvisor-linux-x64.tar.gz` | Extract and run `./DXAdvisor` |
| macOS, Apple Silicon (M series) | `DXAdvisor-osx-arm64.zip` | Extract and move `DX Advisor.app` to Applications |

The Mac preview is ad-hoc signed and has no Apple notarization. macOS may block it on first launch. Mac alerts appear inside the visible app window. System notifications and full-screen detection are unavailable on Mac.

## What’s new

- Open **HF outlook** under Kp for four groups of day and night ratings. Choose **Pin to dashboard** to keep them visible. Narrow windows automatically use the compact view. Ratings do not change band scores.
- [W5MMW](https://solar.w5mmw.net/) supplies the outlook. If its ratings are unavailable, incomplete or stale, DX Advisor checks [HamQSL by N0NBH](https://www.hamqsl.com/solar.html) at most once per hour. The footer shows the source and UTC time. Ratings expire after six hours.
- **Options → Logging** offers Normal, Debug and Trace. One rolling file keeps the last hour by default. Choose a different retention period or open the log folder there.
- The updater now recognizes numbered release candidates. If you're already running a local 0.6.1b preview, download this release manually.

## Reliability and testing

The outlook respects the current DNS preference and can display ratings when Kp is missing. Closing or hiding the outlook cancels pending requests. Invalid PSK Reporter timestamps and extreme cache expiry dates no longer interrupt scans.

This is a beta. Extended unattended monitoring, high-DPI checks and real desktop alert delivery remain part of the [field testing plan](https://github.com/Ar0xA/DXAdvisor/blob/0.6.1b/ROADMAP.md). Please include the platform, UTC time and source status when reporting problems. Remove personal details before sharing logs.
