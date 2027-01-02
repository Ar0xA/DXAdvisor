# Path forecast assumptions

Local forecasts use the [WU6P/VOA port](https://github.com/WU6P/VOA/tree/65a3d0e7f77a2faa8b8b18348f9e292b85ac0460) under the [MIT licence](VOA-LICENSE.txt). Run `bash Propagation/bundle.sh` to rebuild the offline engine and coefficient resources with Node, esbuild and jq. The desktop app runs the bundled script through QuickJS in a low-priority worker with a 24 MiB JavaScript heap limit. The worker uses the pinned [Lite.QuickJs native bridge](https://github.com/danisss9/Lite/blob/567a2d825133f6db8b836a2c9c8a0699228bf73e/Lite.QuickJs/native/litequickjs.c) and exits after each calculation. The native library on Linux x64 requires glibc 2.38 or newer. Numerical results can differ from other builds.

Method 30 models the short path between four-character Maidenhead cell centres. It uses CCIR coefficients, a minimum elevation of 3°, a noise setting of −145 dBW and the same antenna type at both ends. The default is 100 W with dipoles. The example frequencies represent mode segments, with no SSB estimate on 30m. Always check local operating permissions.

The required signal-to-noise ratios in a 1 Hz bandwidth are 13 dB for FT8, 38 dB for CW and 48 dB for SSB, following the [port's example thresholds](https://github.com/WU6P/VOA/blob/65a3d0e7f77a2faa8b8b18348f9e292b85ac0460/web/decks.js). CW uses a conservative skimmer threshold. Skilled operators may copy weaker signals. VOACAP [reliability](https://www.voacap.com/2023/understanding/rel.html) describes how often a signal meets the threshold on typical days at that hour. The [MUF](https://www.voacap.com/2023/understanding/muf.html) is an estimate in MHz.

DX Advisor labels rounded ratings of 70 or more **Good**, 30–69 **Possible** and lower values **Difficult**. These are display choices. Server ratings use the provider's own model. Neither score gives the probability of completing a contact.

The bundled [NOAA solar-cycle prediction](https://services.swpc.noaa.gov/json/solar-cycle/predicted-solar-cycle.json) was retrieved on 2 January 2027. The app approximates the older sunspot scale with 0.6 times predicted SSN. This static series covers July 2026 through December 2030. Outside its range local forecasts are unavailable. To refresh the data for a future build, review the new month range and retain historical test months.

```sh
curl -fsSL https://services.swpc.noaa.gov/json/solar-cycle/predicted-solar-cycle.json |
  jq 'map({key:."time-tag",value:.predicted_ssn})|from_entries'
```
