DX Advisor 0.5b reduces background work, improves alert delivery and shows which sources are still loading.

## What’s new

- **Full-screen pause.** Enable **Options → Pop-ups → Pause pop-ups during full-screen apps** for games or presentations. It applies to both notification styles and is off by default. Spot alerts remain available, and DX Advisor skips the queued backlog when you return.
- **Lighter background monitoring.** Minimize DX Advisor to pause dashboard updates and band scoring while monitoring continues. The app reuses its pop-up window, keeps unchanged rows in place and updates large batches of spots together.
- **Clearer source status.** Open **Sources & scoring** to see pending checks. Fast responses can appear while other services are still loading. DX Advisor schedules the next collection using the earliest feed deadline.

## Fixes

- The repeat timer starts when DX Advisor displays a pop-up or the desktop accepts it. Cancelling an unfinished request leaves the call eligible. A delayed fallback skips withdrawn, changed or expired reports.
- WSPR and RBN retain valid reports when individual records are malformed. Source status reports how many records were skipped.
- DXpedition and POTA options respond immediately when you change the corresponding source switches.

## How to update

Close DX Advisor and extract the package for your platform. Both downloads include .NET 8. Your station settings, lists and filters carry over.

- **Windows x64** — Extract `DXAdvisor-win-x64.zip` and open `DXAdvisor.exe`.
- **Linux x64** — Extract `DXAdvisor-linux-x64.tar.gz` and run `./DXAdvisor`.

If you already run a local 0.5b preview, download this release manually. The update checker only offers newer version numbers.

## Beta testing notes

Linux full-screen detection depends on the active window information provided by X11. Native Wayland apps may go undetected. A large burst of new spots can still cause a brief hitch. Extended monitoring and real Windows desktop notification tests remain open in the [release plan](https://github.com/Ar0xA/DXAdvisor/blob/0.5b/ROADMAP.md).
