# DX Advisor release plan

The goal for 1.0 is a full day of unattended monitoring. An operator should be able to tell what is being monitored, why a spot appeared and when a source stopped reporting. Keep the existing Windows and Linux x64 packages. Defer new data sources, scoring changes and additional alert categories until after 1.0 unless they resolve a demonstrated defect.

0.6.1b is the current beta. It adds an Apple Silicon preview. Include macOS in field testing for the release candidate. Unchecked items below remain open for field testing. The estimates below assume access to Windows and Linux testers, with unattended runs overlapping development. Allow roughly two to four weeks, extending the schedule if a test exposes a release blocker.

| Milestone | Main outcome | Estimated work |
| --- | --- | --- |
| 0.5b | Alerts and sources recover reliably | 4–6 working days |
| 0.6b | A first-time operator can configure and verify the station | 3–5 working days |
| 1.0-rc.1 | Frozen features, tested migrations and public field trial | 5–7 calendar days |
| 1.0 | Verified stable packages and recovery instructions | 1–2 working days |

## 0.5b · Reliability

### 1. Notification delivery

- [x] Start the repeat interval when the desktop accepts the request or DX Advisor displays its own pop-up. Dismissing an unfinished request must leave the call eligible. A desktop may still hide an accepted alert during Do Not Disturb.
- [x] Reconcile the queue while delivery is pending. Recheck age, withdrawal, quiet hours and settings before showing a delayed fallback. A late reply must never remove another call.
- [x] Replay mixed bursts of RARE, watchlist and ordinary DX reports, with repeated scans and changed receivers. Check each call, band and mode separately. Confirm new ordinary spots remain visible with RARE pinning both on and off.
- [ ] Run both styles on actual Windows and Linux desktops. Verify focus, placement, clipping, cancellation, unavailable services, Do Not Disturb and rapid changes of style. Check preview and live alerts separately.

### 2. Source recovery and load

- [ ] Simulate slow HTTP, DNS loss, rate limits and recovery using local fixtures. Verify healthy sources continue, backoff survives relevant restarts, old reports expire and recovery does not trigger a backlog of obsolete alerts.
- [ ] Disconnect and reconnect MQTT, suspend and resume the machine, and edit station settings during collection. Verify subscriptions match the current grid and targets, without duplicate streams or results from the previous station.
- [x] Exercise the 50,000-report live history limit with duplicated and out-of-order reports. Verify truncation is visible, quieter modes survive and expired data is reclaimed. Measure analysis time against the five-second refresh interval.
- [ ] Run 24 hours on each desktop, extending one run to 72 hours before RC. Record OS, scale, commit, enabled feeds, process memory, CPU, handle or file descriptor count, refresh latency and reconnect times at start, after warm-up and hourly. Compare similar traffic periods. Investigate sustained growth across three history windows, repeated missed refreshes or a UI stall.

**Exit criteria.** Both packaged self-tests pass. No known lost eligible alerts due to queue state, duplicate fallback after acceptance, stale results after reconfiguration, crash or unbounded growth. Record the test environment and remaining desktop-specific limitations in the release notes. Do not equate an offline replay with an unattended desktop run.

## 0.6b · Setup, usability and update policy

1. Walk through a clean profile and an upgrade from 0.4b and 0.5b. Make demo mode, the active locator, selected bands and monitoring status easy to identify. Keep real callsigns and grids untouched. Verify cancel and restart.
2. Ask a new operator to configure a silent watchlist, a rare-station pop-up and quiet hours without instructions. Record wrong turns. Keep one editor for both lists, explain independent alert destinations and identify sample entries. Verify settings persist.
3. Review the dashboard, station editor and Options at minimum supported size and 100%, 125%, 150%, 175% and 200% scaling. Check tab order, keyboard use, clipping, scrollbars, contrast and whether status is understandable without colour.
4. Verify the update channels against published releases. The 0.6.1b updater recognizes numeric RC tags, keeps stable installations on stable releases and lets preview users see candidates and finals. The workflow accepts 0.* and 1.* tags.
5. Refresh screenshots and the quick-start guide after controls settle. Explain source coverage, alert timing, settings backup and how to diagnose missing reports.

**Exit criteria.** A clean-profile tester can reach live monitoring, distinguish silence from a failed feed, test a pop-up and reopen saved settings. Automated update fixtures cover 0.4b → 0.5b → 0.6b → 1.0-rc.1 → 1.0 and exclude future betas for stable users.

## 1.0-rc.1 · Field trial

- Freeze features. Build both archives from one commit. Test clean extraction and upgrades with copies of existing profiles, including a corrupt primary file with a valid backup. Compare lists, labels, filters, window placement and notification choices before and after.
- Recruit operators using different bands, local logs, Windows and Linux. Include a multi-monitor setup and a high-DPI display. Run during both quiet periods and busy openings.
- Track defects with version, platform, source health, UTC time, expected alert reason, reproduction steps and redacted screenshots. Avoid sharing real settings or logs by default.
- Block release for lost settings, incorrect monitoring, crashes, repeated missing or duplicate alerts, or an inaccessible primary control. Fix blockers with a regression test and issue a numbered RC. Repeat affected tests and restart the trial for changes to collection or delivery.

**Exit criteria.** At least five days of field use on the final candidate, the 72-hour run completed, both platforms covered, all blockers closed and lesser issues documented with workarounds.

## 1.0 · Stable rollout

1. Review the RC feedback and publish a short list of fixes, supported platforms and known limitations. Keep portable packages. Consider an installer separately if setup feedback warrants one.
2. Set the stable version, rerun both platform builds and test the exact archives. Verify the app title, update comparison, included licence and guide. Confirm the final diff from the candidate contains only approved changes.
3. Publish a stable GitHub release. Download both assets again and compare SHA-256 checksums. Verify the update notice from the previous beta and RC and confirm 1.0 does not offer itself.
4. Monitor reports for the first 48 hours. Keep the previous archives and profile backups available. For a serious regression, document recovery, flag the affected release and ship a higher patch version with a regression test.

## Checklist for every release

- Use a unique version for each public build so the existing update checker can detect replacements. Keep the project version, displayed version, Git tag, README and release notes consistent.
- Run the full self-test suite and new regression cases. Test the actual packaged binaries, including launch, demo, save, reopen and exit. Record checks that require a real desktop separately.
- Back up the prior packages, record commit and checksums, and verify tag, release type, download links and archive contents. Keep beta and RC builds marked as pre-releases.
- Preserve a copy of the pre-upgrade profile before rollback testing. Restore that copy if a previous build cannot interpret newer settings. Never overwrite the operator's active profile during tests.
