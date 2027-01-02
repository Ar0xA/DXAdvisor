DX Advisor 0.7b combines customizable band scoring, clearer recommendations and optional reporting sources in one desktop beta. Existing stations start with **Balanced** scoring. The extra sources are off until you enable them.

## Download

Close the previous version before updating. All three packages include the .NET runtime.

| Platform | Package | Start |
| --- | --- | --- |
| Windows x64 | `DXAdvisor-win-x64.zip` | Extract and run `DXAdvisor.exe` |
| Linux x64 | `DXAdvisor-linux-x64.tar.gz` | Extract and run `./DXAdvisor` |
| macOS, Apple Silicon | `DXAdvisor-osx-arm64.zip` | Extract and move `DX Advisor.app` to Applications |

The Mac preview is ad-hoc signed without Apple notarization. macOS may block first launch. Alerts appear in the visible app window on Mac.

## Try it

- Enable **Options → Forecasts → Calculate locally**. Open **Forecast** next to **HF outlook**, choose a destination and select **Check**. A highlighted recommendation shows what to try now or when to try again. The dashboard identifies the destination by city or custom grid. Mode headings stay visible as you scroll. The background VOACAP calculation covers up to six UTC hours. An optional self-hosted OpenHamClock server is also supported. Both choices start off and leave live band scores unchanged.
- Close a DX Advisor pop-up with the **×**. The rest of the alert stays click-through. System notifications keep their usual controls.
- Choose **Why this band?** to see what drove the recommendation. Select any active band for its score breakdown and up to an hour of history. **Limited data** flags gaps in the evidence behind the overall recommendation.
- Open **Options → Scoring** to try DX hunter, Activity, My station or Regional. Choose Custom to adjust six weights. **Restore scoring defaults** returns to Balanced and includes personal transmissions again. Save to apply or cancel to undo.
- Choose **Exclude my transmissions** to remove reports of your signal from Band activity while keeping local decodes, alerts and Heard me.
- Under **Options → Sources**, optionally enable [HamQTH](https://www.hamqth.com/developers) DX Cluster and RBN samples or receive WSJT-X UDP decodes on this computer. The default UDP port is 2237. Use a free port if another logger is listening.

This build updates Tmds.DBus.Protocol to 0.21.3 for [GHSA-xrw6-gwf8-vvr9](https://github.com/advisories/GHSA-xrw6-gwf8-vvr9). Extended unattended monitoring, physical radio testing and high-DPI checks remain in the [field test plan](https://github.com/Ar0xA/DXAdvisor/blob/main/ROADMAP.md).
