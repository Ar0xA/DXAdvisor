# DX Advisor desktop release plan

**Desktop beta** · [0.7b](https://github.com/Ar0xA/DXAdvisor/releases/tag/0.7b) · 2 January 2027

**Next milestone** · 1.0.0-rc1, after the field checks below

The goal for 1.0.0 is a full day of unattended monitoring. An operator should be able to tell what is being monitored, why a spot appeared and when a source stopped reporting.

| Milestone | Status | Outcome |
| --- | --- | --- |
| 0.5b | Released | Lighter background monitoring, improved alerts and clearer source status |
| 0.6.1b | Released | HF outlook, rolling logs, Apple Silicon preview and an updater that recognizes release candidates |
| 0.7b | Combined beta | Scoring profiles, recommendation details, local decodes and additional spot sources |
| 1.0.0-rc1 | Field checks pending | Freeze features and start a public trial on Windows x64, Linux x64 and macOS arm64 |
| 1.0.0 | Planned | Publish after at least five days of field use on the final candidate and resolution of all blockers |

## 0.7b · Scoring and reporting sources

This beta combines the proposed 0.7b and 0.8b milestones. The next planned build is 1.0.0-rc1 once field checks pass.

- [x] Keep Balanced as the upgrade default. Add four alternative profiles, six custom weights, a transmission filter and a scoring reset that leaves other settings alone.
- [x] Show the reason behind a recommendation, limited coverage, latest evidence and one hour of sampled scores on demand.
- [x] Offer opt-in HamQTH cluster and RBN feeds and local WSJT-X UDP reception. Check both live HTTP responses and synthetic UDP messages.
- [x] Add opt-in background VOACAP and self-hosted OpenHamClock forecasts for FT8, CW and SSB. Keep live scores independent.
- [ ] Compare estimates with actual contacts on several routes and test a self-hosted OpenHamClock deployment.
- [x] Port the forecasts to the separate Android 0.1.5 preview. Local calculations are opt-in, run on request in the foreground and reuse hourly results.
- [ ] Measure cold-start latency, CPU, peak memory and battery use on an ARM64 phone. Check cancellation, TalkBack, large text and 16 KB page compatibility before wider Android testing.
- [x] Exercise the revised UI in 100 simulated desktop scenarios. See the [review findings](docs/ui-review-0.7b.md) for limitations.
- [ ] Compare the default and custom scores on a physical station. Verify reset, cancel, restart and an upgrade from 0.6.1b. Confirm that excluding transmissions keeps local reception and alerts intact.
- [ ] Test WSJT-X with a real radio, a busy port and simultaneous file logging. Compare the extra feeds with the primary sources during an outage.

## Verified in 0.6.1b

- [x] [Release CI](https://github.com/Ar0xA/DXAdvisor/actions/runs/53287588090) passed on all three platforms. The packaged Linux app passed 219 self-tests. All three GitHub asset checksums matched the tested archives.
- [x] Verified the extracted Mac app’s arm64 architecture, ad-hoc signature and startup on an Apple Silicon runner. The preview lacks Apple notarization and supports in-app alerts only.
- [x] Loaded and saved synthetic 0.4b and 0.5b profiles without losing existing fields. Opened and closed the packaged Linux app with an isolated 0.5b profile.
- [x] Tested HF fallback, expiry and recovery with simulated responses. Checked pinning, narrow-window collapse and restoration, and logging settings in a headless UI test.
- [x] Tested numeric RC ordering, skipped versions and stable-channel filtering with release fixtures.
- [x] Updated the [quick start](readme.md#get-started). Captured new [desktop screenshots](readme.md#screenshots) from the released Linux app in sample mode.

## Before 1.0.0-rc1

### 1. Notification delivery

- [x] Start the repeat interval when the desktop accepts the request or DX Advisor displays its own pop-up. Dismissing an unfinished request must leave the call eligible. A desktop may still hide an accepted alert during Do Not Disturb.
- [x] Reconcile the queue while delivery is pending. Recheck age, withdrawal, quiet hours and settings before showing a delayed fallback. A late reply must never remove another call.
- [x] Replay mixed bursts of RARE, watchlist and ordinary DX reports, with repeated scans and changed receivers. Check each call, band and mode separately. Confirm new ordinary spots remain visible with RARE pinning both on and off.
- [ ] Run both styles on actual Windows and Linux desktops. Verify focus, placement, clipping, cancellation, unavailable services, Do Not Disturb and rapid changes of style. Check preview and live alerts separately.
- [ ] On Apple Silicon, check first launch after downloading the ZIP, document any macOS warnings and verify inline alerts while visible. Minimize and restore the app and confirm hidden alerts do not consume their repeat interval.

### 2. Source recovery and load

- [ ] Combine slow HTTP, DNS loss, rate limits and recovery in a single end-to-end test. Verify healthy sources continue, backoff survives relevant restarts, old reports expire and recovery does not trigger a backlog of obsolete alerts.
- [ ] Disconnect and reconnect MQTT, suspend and resume the machine, and edit station settings during collection. Verify subscriptions match the current grid and targets, without duplicate streams or results from the previous station.
- [x] Exercise the 50,000-report live history limit with duplicated and out-of-order reports. Verify truncation is visible, quieter modes survive and expired data is reclaimed. Measure analysis time against the five-second refresh interval.
- [ ] Run for 24 hours on each of the three platforms. Extend one run to 72 continuous hours before RC1. Record OS, scale, commit, enabled feeds, process memory, CPU, handle or file descriptor count, refresh latency and reconnect times at start, after warm-up and hourly. Compare similar traffic periods. Investigate sustained growth across three history windows, repeated missed refreshes or a UI stall.

### 3. Setup, HF outlook and logging

- [ ] Walk through clean setup and upgrades from 0.4b and 0.5b with copies of existing profiles. Check sample mode, active locator, selected bands, monitoring status, Cancel and restart. Confirm recovery from a corrupt primary file with a valid backup.
- [ ] Ask a new operator to configure a silent watchlist, a rare-station pop-up and quiet hours without instructions. Verify that they can distinguish a quiet band from a failed feed, test a pop-up and reopen saved settings.
- [ ] Review the dashboard, station editor and Options at minimum size and 100%, 125%, 150%, 175% and 200% scaling. Check tab order, keyboard use, clipping, scrollbars, contrast and whether status is understandable without colour.
- [ ] Pin the HF outlook, resize across 1000 logical pixels and restart. Check source and UTC time, six-hour expiry and recovery after network loss. Confirm ratings never change band scores.
- [ ] Verify Normal logging keeps one rolling hour by default during an unattended run. Change the retention period and level, reopen the app and check that older entries expire.
- [ ] Check the published 0.5b → 0.6.1b update notice. Test 0.6.1b → 0.7b → 1.0.0-rc1 → 1.0.0 with fixtures before publication and verify each live notice when its release becomes available. Older beta users should install 0.7b to receive RC notices.

**Ready for RC1** when the checks above pass, each platform’s results are recorded and no known blocker remains. Blockers include lost settings, incorrect monitoring, crashes, unbounded resource growth, stale station results, repeated missing or duplicate alerts and inaccessible primary controls.

## 1.0.0-rc1 · Public field trial

- Freeze features. Build all three archives from one commit. Test clean extraction and upgrades. Compare lists, labels, filters, window placement and notification choices before and after.
- Recruit operators using different bands, local logs, Windows, Linux and Apple Silicon Macs. Include a multi-monitor setup and a high-DPI display. Run during both quiet periods and busy openings.
- Track defects with version, platform, source health, UTC time, expected alert reason, reproduction steps and redacted screenshots. Avoid sharing real settings or logs by default.
- Fix blockers with a regression test and publish the next numbered candidate, starting with 1.0.0-rc2. Repeat affected tests and restart the trial for changes to collection or delivery.

**Exit criteria.** At least five days of field use on the final candidate, the 72-hour run completed, all three platforms covered, all blockers closed and lesser issues documented with workarounds.

## 1.0.0 · Stable rollout

1. Review the RC feedback and publish a short list of fixes, supported platforms and known limitations. Keep portable packages. Consider an installer separately if setup feedback warrants one.
2. Set the stable version, rerun all three platform builds and test the exact archives. Verify the app title, update comparison, included licence and guide. Confirm the final diff from the candidate contains only approved changes.
3. Publish a stable GitHub release. Download all three assets again and compare SHA-256 checksums. Verify the update notice from the previous beta and RC and confirm 1.0.0 does not offer itself.
4. Monitor reports for the first 48 hours. Keep the previous archives and profile backups available. For a serious regression, document recovery, flag the affected release and ship a higher patch version with a regression test.

## After 1.0.0 · Ideas for evaluation

Evaluate JTDX compatibility using real logs and UDP samples. Explore optional logbook history (ADIF, N1MM+ or Log4OM) separately from recent propagation evidence. Consider ionosonde measurements only if they improve a band choice without crowding the dashboard. Review additional RBN access with the provider before adding any direct connection.

## Checklist for every release

- Use a unique version for each public build so the existing update checker can detect replacements. Keep the project version, displayed version, Git tag, README and release notes consistent.
- Run the full self-test suite and new regression cases. Test the actual packaged binaries, including launch, demo, save, reopen and exit. Record checks that require a real desktop separately.
- Back up the prior packages, record commit and checksums, and verify tag, release type, download links and archive contents. Keep beta and RC builds marked as pre-releases.
- Preserve a copy of the pre-upgrade profile before rollback testing. Restore that copy if a previous build cannot interpret newer settings. Never overwrite the operator's active profile during tests.
