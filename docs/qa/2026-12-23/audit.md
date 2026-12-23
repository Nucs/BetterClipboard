# BetterClipboard stability audit · 23 December 2026

> **Follow-up.** The release hold below applied to the original build. The [retest on `d232245`](retest.md) cleared the four blockers and checked the two other findings. Windows can still overwrite intermediate copies in a burst.

**Recommendation — hold 0.2.16 at `3f0c225`.** Four defects can record a copy the user excluded, make a different app report a failed copy, paste the wrong card, or put search text in the user's document. All four reproduced with synthetic data. The candidate survived the ordinary and stress exercises without an observed spontaneous process crash. The two watcher interventions were deliberate fault injections. This audit made no changes to the product code.

| Priority | Finding | Release decision |
|---|---|---|
| P0 | [Saved Pause is bypassed after a long settings lock](#1-saved-pause-is-bypassed) | Block on privacy |
| P1 | [Source apps can stall and fail to copy](#2-source-apps-can-stall-and-fail-to-copy) | Block on cross-app reliability |
| P1 | [Win+V type-ahead can paste the wrong item](#3-winv-can-paste-the-wrong-item) | Block on paste integrity |
| P1 | [Ctrl+F can write the query into the document](#4-ctrlf-can-type-into-the-document) | Block on input integrity |
| P2 | [Rapid copies can be overwritten before capture](#5-rapid-copies-can-be-overwritten) | Quantify and correct the guarantee |
| P3 | [Settings can open behind the panel](#6-settings-can-open-behind-the-panel) | Fix window ordering |
| Baseline | [Held SQLite file stops local main at startup](#7-startup-with-a-held-history-file) | Fixed in the candidate |

**Scope.** I built the x64 release ZIPs from the pending release branch and the local checkout in separate detached worktrees. The local `main` and the pending release have different histories. All code links below pin the tested release. The [guest version and SHA-256 record](evidence/environment.txt) ties the findings to the exact binaries.

| Build | Revision | What ran |
|---|---|---|
| 0.2.16 release candidate | `3f0c225bad11eb9317d49a31b15c5b3ed518ae2a` | Primary UI, capture, restart, freeze, installation scripts, integration fixtures, stress and test suite |
| 0.2.15 local main | `a36cf35ce8a4b49b0daa0e7214a1335eb936cc33` | Comparison of UI paste, type-ahead, source-app copy, rapid capture, focus and startup contention |

Two disposable Claude Fleet guests on worker2 ran Windows 11 Pro 25H2 (Tiny11, build 26200.7171), 1600 × 900. The main guest had 6 vCPUs and 8 GB, the second 4 vCPUs and 6 GB. I used Fleet's guest mouse, keyboard, window and screenshot APIs for manual QA. The local Sky interface could not target these guests. I used guest-side scripts for millisecond input, contention, counters and failure injection. I used isolated data directories, synthetic fixtures, updates and outbound error reports off, and an elevated test account. I enabled `bclip` in the VM for independent checks. These results describe these machines and timings. The guests had no user accounts linked.

## 1. Saved Pause is bypassed

**Reproduce.** Save Pause on, turn Windows history import off and exit. Open the profile's `settings.json` exclusively with file sharing disabled. Start the app in the background. Keep the file held past the logged 300-second fallback and make a unique copy. Release the file, wait for Pause to return, make a second unique copy and restart.

**Expected.** Neither marker should enter history. **Observed.** The first run kept two test markers from the fallback interval. Both were still searchable after a clean restart while the disk setting and UI reported Paused. The post-adoption control was absent. The writer reported a failure for one of those copies. A direct-write replay kept a marker copied at 304 seconds and excluded the subsequent control, including after restart. Two earlier test drivers polled the disabled CLI too early. [Cold restarts of those profiles](evidence/manual-restart.txt) separately confirmed that both contained the locked-period marker. The delivered script waits for settings adoption. [Timeline and queries](evidence/lock-verified.txt) · [Restart](evidence/lock-restart.txt) · [Paused panel](evidence/31-paused.png) · [Fresh-profile replay](evidence/checked.txt)

**Cause confirmed in code and logs.** [Startup](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/AppController.StartWait.cs#L108-L134) ends the wait at the configured timeout. [SettingsStore.Load](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.Core/Settings/SettingsStore.cs#L122-L137) substitutes defaults. [StartCore](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/AppController.cs#L511-L537) starts the live clipboard monitor while holding back other integrations. [RulesOf](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/AppController.StartWait.cs#L551-L556) suppresses retention limits, but [CaptureRules](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.Core/Services/CaptureRules.cs#L43-L58) still gets the default unpaused state and default ignore list. Adopting the file later affects future copies. A custom ignored-app list is exposed to the same risk by inspection.

**Fix and acceptance.** Keep the tray and Settings responsive while the file is held. Suppress content reads and storage until preferences are known, advance the sequence without backfilling skipped copies, and indicate that capture is waiting. Exercise both Pause and custom ignores with short and long locks. No excluded marker should appear in search, after release or after restart. Check that a subsequent permitted copy works.

## 2. Source apps can stall and fail to copy

**Reproduce.** In an STA WinForms producer, call `Clipboard.SetText` on fresh short strings 60 ms apart. Alternate the running candidate with the app fully stopped. For a deterministic test, call `Clipboard.SetDataObject(text, false)`, wait for the candidate's PID to hold the clipboard, then call `OleFlushClipboard` on the producer thread. Repeat after allowing the producer to process pending window messages.

| Experiment | Observed |
|---|---|
| Ordinary SetText, candidate on | 7/60 and 10/60 calls failed with `0x800401D0`. All 120 strings nevertheless reached history. |
| Same producer, app closed | 0/120 failures over three intervals |
| Local main | 15/60 failed |
| Separate sampled run | 33/80 failed while capturing, 1/80 paused, 0/80 with the app closed. The delays were about 1.1 s. |
| Forced flush ordering | 20/20 failed with capture on and 20/20 paused. Each retry succeeded after message processing. Processing messages before flushing gave 0/20 failures per mode. The no-app control also passed. |

[Alternating runs](evidence/ole.txt) · [Holder sampling](evidence/observe.txt) · [Controlled flush](evidence/flush.txt) · [Replay](evidence/verifyOle.txt). The sampler's `persistFalse` means Pause was false. The forced ordering exposes the mechanism. Its rate does not estimate how often ordinary desktop copies fail.

**Cause strongly supported.** [ClipboardMonitor](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.Windows/Clipboard/ClipboardMonitor.cs#L327-L340) opens immediately after notification. Inside the open interval, [ClipboardReader.TryCopy](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.Windows/Clipboard/ClipboardReader.cs#L184-L195) requests delayed data. The source thread needs to service the render request but is itself trying to open the clipboard to flush. The sampler identified BetterClipboard as opener and the producer's OLE window as owner. [Pause and ignored-source filtering](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.Core/Services/ClipHistoryService.cs#L817-L840) happen downstream of that read. A source app can observe a failed copy even though history saved the data.

**Fix and acceptance.** Skip reading paused or already identified ignored sources before requesting formats. For delayed OLE owners, investigate a bounded, sequence-aware handoff that lets the producer finish before asking for content. Keep immediate reads for already materialized data. Recheck normal SetText, delayed rendering, privacy markers, raw bursts and last-copy retention together. Require zero producer failures in repeated runs and no second-long stall. A nonzero result in the forced race warrants inspecting the reader lifetime.

## 3. Win+V can paste the wrong item

**Reproduce.** Focus the empty test editor. Copy `BC-TEST qpine intended`, then `BC-TEST pine decoy`. Press Win+V and immediately type `q`. Once the panel appears, type `pine` and press Enter. The full query matches only the older card. The faster timings represent macros and queued input. They are not estimates of normal human typing frequency.

**Expected.** Only the intended card goes into the editor. **Observed.** The target received the first letter, then the newer card. Both the initial 24-trial run and its independent replay failed all four zero-delay and all four 2 ms trials. All 16 trials per run at 5, 15, 50 and 100 ms succeeded. On local main, 8 of 20 failed at the same two shortest delays. An additional default-mode test with just one letter found 4 leaks in 40 trials. The nominal zero delay includes the time taken to send the hotkey.

| Intended | Actual |
|---|---|
| ![Intended marker in the editor](evidence/29-result.png) | ![A stray q and the wrong marker in the editor](evidence/30-wrong-paste.png) |

[Primary timing log](evidence/race.out.txt) · [Separate illustrated failure](evidence/badPaste.out.txt) · [Fresh replay](evidence/verifyPaste.txt) · [Local main](evidence/mainRace.out.txt) · [Single-key data](evidence/timing.out.txt)

**Likely cause.** The [hotkey callback](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.Windows/Input/HotkeyService.cs#L350-L396) posts work, [AppController](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/AppController.cs#L540-L546) queues a UI operation and [the panel installs its input hook asynchronously](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/Views/ClipboardFlyout.Focusless.cs#L158-L187). In between, the target still receives normal keyboard input. The search engine then correctly resolves the truncated query. The known early-key gap has a demonstrated wrong-paste consequence.

**Fix and acceptance.** Cover the interval from accepted shortcut through search readiness. Preserve key order, modifiers and key-up pairs. Cancel on focus change or startup failure. Avoid pasting when part of the query may have been misdirected. Replay with two similar cards on cold and warm launches in both focus modes. Compare the receiving editor's entire value against the expected string.

## 4. Ctrl+F can type into the document

**Reproduce.** Keep the default “Leave the keyboard with your app” on. Open Win+V over an empty editor. Wait until the panel is visible, then a further 180 ms. Press Ctrl+F and immediately type `bur`. Repeat while varying the delay *after Ctrl+F*. This isolates a second input transition after the one in finding 3.

**Observed.** The full query appeared in the target in 16/35 trials and 15/35 on a fresh profile. Across those runs, this happened in 20/20 trials at 0 ms, 10/10 at 5 ms, 1/10 at 15 ms and 0/30 at 30, 60 or 150 ms. The target had lost foreground focus by the time the delayed measurement ran. [Original](evidence/control.out.txt) · [Replay](evidence/verifyCtrlF.txt)

**Likely cause.** [Ctrl+F](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/Views/ClipboardFlyout.Focusless.cs#L557-L562) calls `TakeKeyboard`. [The handoff](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/Views/ClipboardFlyout.Focusless.cs#L250-L265) [stops interception](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/Views/ClipboardFlyout.Focusless.cs#L315-L326) and logs success before activation is confirmed. The incoming text can arrive while the target still owns the physical keyboard.

**Fix and acceptance.** Retain ownership of subsequent input until the search box has focus. If activation fails, re-engage the existing hook or dismiss safely. Test that every letter is in search, the target is unchanged and Esc dismisses reliably. Include injected copies during the transition.

**Related observation with lower confidence.** In a separate local-main stress run the panel stayed visible after repeated Escape at cycle 15. Another letter reached the editor, and Win+V dismissed the panel. The process was responsive. This particular stuck state did not occur during the 150-cycle candidate run. I could not establish the precise cause. [Main stress](evidence/mainStress.out.txt) · [Timeout](evidence/mainStress.err.txt) · [Panel](evidence/63-main-escape.png) · [Target after dismissal](evidence/65-main-recover.png)

## 5. Rapid copies can be overwritten

**Reproduce.** Write distinct, short Unicode strings directly to the Windows clipboard, keeping a minimum interval after each successful write. Wait for the last marker, then count the batch by its unique prefix with `bclip search -n 1000 --json`. A later recount of the first set gave the same numbers. The five candidate batches per interval combine [the first stress test](evidence/stress.out.txt), [two repeats](evidence/repeat.out.txt) and [two fresh-profile repeats](evidence/verifyBurst.txt). [Delayed recount](evidence/privacy-controls.txt)

| Minimum gap | Stored / sent | Missing | Last marker |
|---|---:|---:|---:|
| 12 ms | 679 / 680 | 1 | 5/5 |
| 5 ms | 1,235 / 1,250 | 15 | 5/5 |
| 2 ms | 1,210 / 1,250 | 40 | 5/5 |
| No deliberate gap | 231 / 1,600 | 1,369 | 5/5 |

**Interpretation.** This contradicts the unconditional “all kept” statement for copies at least 2 ms apart in the project notes. It did not lose a final marker. [The monitor](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.Windows/Clipboard/ClipboardMonitor.cs#L361-L440) can only read the current clipboard state when scheduled. Pending notifications can describe states already replaced. A notification count is distinct from a unique-copy count. The [isolated rate test](evidence/hooks-final.txt) had different throughput and checks accounting and final-copy retention. Its pass does not imply perfect live capture.

**Action.** Document intermediate retention as best effort, preserve the final-copy invariant and measure time to the first read under load. Review process lookup and scheduling costs before opening the clipboard. Retest with the OLE fix, setting separate targets for writer latency and retention.

## 6. Settings can open behind the panel

**Reproduce.** Leave an unpinned panel open over another app. Launch the same executable again without arguments and with the same data directory. [One primary process remained](evidence/second.txt). Settings received foreground focus but the panel obscured its controls and remained there until I clicked away. [On launch](evidence/48-second.png) · [Later](evidence/49-persist.png)

**Probable cause and fix.** The [secondary launch](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/App.xaml.cs#L138-L157) reaches [ShowSettings](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/AppController.cs#L903-L945) without first dismissing the unpinned topmost panel. Reuse the panel's normal dismissal path. Verify the gear, tray, and secondary launch paths separately, with pinned and unpinned behavior specified.

## 7. Startup with a held history file

**Baseline failure, candidate recovered.** After clean exit, open the disposable store's `history.db-shm` with `FileShare.None`, start in the background, hold for six seconds, then release it. On local main SQLite error 14 reached `App.OnLaunched` and the process exited. Releasing the lock left zero primary processes. On the candidate, [OpenHistoryThenStart](https://github.com/Nucs/BetterClipboard/blob/3f0c225bad11eb9317d49a31b15c5b3ed518ae2a/src/BetterClipboard.App/AppController.StartWait.cs#L141-L164) routed this condition into a wait. The same test with the shared-memory file and a separate exclusive lock on `history.key` both recovered after 6.4 s with all 285 entries and no store set aside. An exit request while waiting for settings was acknowledged in 178 ms. Keep the candidate's retry behavior. [Side-by-side cases](evidence/held.txt) · [Local stack](evidence/baseline-log.txt)

## What passed and what it establishes

| Exercise | Observation and evidence |
|---|---|
| First run and normal capture | [Language picker](evidence/01-first.png), [Settings](evidence/03-home.png), Win+V takeover and [CLI activation](evidence/05-cli.png) worked. Six writes including a duplicate and whitespace yielded [four unique cards](evidence/06-panel.png) with Unicode and link display. [CLI counters](evidence/initial.txt) |
| Search and navigation | [Immediate Enter](evidence/07-fast-paste.png) on a complete query selected the right entry. [Invalid regex](evidence/08-regex.png) recovered on clearing. [Title priority](evidence/12-title-search.png) and [accent-insensitive FUZZ](evidence/24-fuzz.png) returned the intended card. |
| Organizing and editing | Ctrl+P, Ctrl+T, Ctrl+G, icon search, [drag to group](evidence/17-grouped.png), F2, Escape and a clean exit worked. [An unsaved draft](evidence/19-draft.png) [returned](evidence/22-restored.png) and [saved in the group](evidence/23-saved.png). |
| Privacy with readable preferences | All three producer privacy markers yielded zero matches while a control was present. [Forget forever](evidence/34-forget.png) suppressed an outer-whitespace and newline variant. [Manual pause](evidence/35-paused-panel.png) excluded a new marker. [Results](evidence/privacy-controls.txt) · [Private-copy log](evidence/integrations.txt) |
| Format fidelity | [Normal paste](evidence/rich-paste.txt) kept RTF, [plain paste](evidence/plain-paste.txt) dropped it and the target text matched in both. [File-list and path cards](evidence/44-path.png) were distinct. Shift+Enter pasted [both file paths](evidence/45-files-paste.png). |
| Images and large items | Duplicate bitmaps merged. A distinct watched screenshot appeared. [Image viewer](evidence/27-image.png), [wheel zoom](evidence/28-zoom.png) and drag remained responsive. A 35-million-character UTF-16 copy exceeded the default 64 MiB budget and was absent. [Next control and 185,019-character text](evidence/wide.out.txt) were present. F3 opened [page one](evidence/42-viewer.png) and reached [page three](evidence/43-lastpage.png) with zoom and line-number changes. |
| Other sources | Synthetic folders produced [ShareX](evidence/46-integrations.png), [Snipping Tool](evidence/tab5.png), [PowerShell](evidence/tab4.png), [Claude](evidence/tab2.png) and [Codex](evidence/tab1.png) cards. [Notepad++](evidence/57-npptab.png) appeared after its one-minute quiet period. These were file-format and watcher checks. No real accounts or histories were imported. |
| Clear and restart | The [confirmation](evidence/52-clear-action.png) correctly described ordinary Clear. Of 2,188 entries, [exactly the pin and grouped card remained](evidence/kept.txt). The forgotten count remained one. The separate prompt archive stayed at two. Cleared screenshots stayed out after a [silent restart](evidence/vm1-health.txt) and the [later check](evidence/integrations-late.txt). |
| Panel stress | 150 summons with tab changes, Ctrl+F, Escape and concurrent copies left the same process alive. 150/150 churn markers were stored. Handles returned from 1,128 to 1,128. Private memory returned from 79.8 to 79.4 MiB after idle. [Measurements](evidence/stress.out.txt) |
| Startup contention | Two sets of eight cold rounds each started seven processes requesting the panel, then sent 20 Win+V presses per round. One primary and one watcher survived each startup. All rounds exited cleanly. The two same-titled windows were [Settings and one panel](evidence/59-two.png). The primary cold launch opens Settings and later requests summon the panel. [Round logs](evidence/storm.txt) · [Visible-window check](evidence/detail.txt) |
| Forced exit | With the panel open, I ended only the guest primary using a simulated `0xC0000005` exit status. The watcher started a new PID after 2,159 ms and restored the panel. [Before](evidence/37-before.png) · [After](evidence/38-restart.png) · [Log](evidence/forced-exit.txt) |
| Freeze | I suspended only the guest primary, leaving its watcher alive. It detected 60 s without a heartbeat, ended the frozen process and restored the app at 60,406 ms from suspension. The second recovery within ten minutes kept the panel closed as designed. Both injections preserved counts of 845 items, two protected and one forgotten. [Freeze log](evidence/freeze.txt) |
| Focus-taking mode | With “Leave the keyboard with your app” off, the repo's [paste and summon probes](evidence/focused.txt) measured 10/10 completed pastes with median Enter-to-text of 48.1 ms, maximum 78.7 ms. Type-ahead reached the target in 3/3 trials at each of 0 and 10 ms, and in none at 30, 50, 100 or 200 ms. This mode has its own timing window. |
| Installer | Windows PowerShell 5.1 ran [22 update checks](evidence/update.txt), [80 folder-safety checks](evidence/folder.txt) and [18 rollback checks](evidence/rollback.txt). The update contract used the actual ZIP. The rollback script uses a stand-in process. They cover bad checksums, file ownership, rollback and restart behavior. |
| Test suites | [Release solution](evidence/tests.txt) passed 4,968 of 4,980, with zero failures and 12 skips. [Guest retest](evidence/hooks-final.txt) passed all 98 tests in the two real-hook classes and the explicit capture-rate measurement. These overlap with the solution run. Remaining gaps are the real Everything binary, pre-26100 Windows and packaged-process cases. |
| Diagnostics | The main guest's [application event scan](evidence/vm1-health.txt) found zero matching fault, hang, .NET or Windows Error Reporting events. [Log marker check](evidence/log-audit.txt) matched the scratch registry path and found none of the selected synthetic payloads. The check covered only the selected markers. |

## Repeat on a new build

Use [replay.ps1](replay.ps1) **inside a disposable Windows Claude Fleet guest only**. It changes the guest clipboard and uses real hotkeys. Run one case at a time with no BetterClipboard running. Each case creates a fresh isolated test profile. Keep the desktop idle and in English with a US keyboard layout. Discard the VM when done.

1. From the desired checkout, build the unpackaged x64 ZIP with `pwsh tools/release/package.ps1 -Version 0.2.16 -Architectures x64 -SkipArchives`, substituting the intended version. Extract it into `C:\QA\rc` on the guest.
2. For Paste and CtrlF, publish the repo's `tools/e2e/PasteTarget.cs` with `dotnet publish tools/e2e/PasteTarget.cs -r win-x64 --self-contained -o artifacts/paste-target`. Copy that output to `C:\QA\probes`. This test editor mirrors its contents to a scratch file so the check can compare what arrived.
3. Copy the script into the guest. Run these in separate Windows PowerShell 5.1 processes from its directory.

```powershell
powershell.exe -NoProfile -STA -File .\replay.ps1 -Case Pause
powershell.exe -NoProfile -STA -File .\replay.ps1 -Case Ole
powershell.exe -NoProfile -STA -File .\replay.ps1 -Case Paste
powershell.exe -NoProfile -STA -File .\replay.ps1 -Case CtrlF
powershell.exe -NoProfile -STA -File .\replay.ps1 -Case Burst
```

The script reports observations. A clean script exit means the measurements completed. **For sign-off**, require zero held and control hits in Pause before and after restart, zero failed flushes in Ole, every Paste result correct without extra characters, zero target characters or stuck panels in CtrlF, and every last marker present in Burst. Allow over five minutes for Pause. `-AppDir` and `-PasteTarget` override the guest defaults.

## Limits and original release plan

I would fix findings 1–4 before shipping. Start with a shared capture gate for unknown, paused and ignored sources. Then verify OLE handoff under contention, fix both keyboard transitions and repeat all five probes. Keep the existing held-store recovery and crash watcher behavior covered. Track the burst-rate limits and panel ordering separately.

This is a bounded audit of unpackaged x64 on one Windows build. Before broad distribution, test signed Store installation, update during Modern Standby, a standard user pasting into elevated apps, UIAccess, Windows 10, ARM64, multiple monitors and DPI changes, IME composition, real third-party app sessions, full-disk recovery, power loss, and a multi-day soak. The observed counts and latency samples cannot guarantee crash-free operation.

Evidence is limited to synthetic guest data and selected test output. Text excerpts omit unrelated lines, normalize line breaks and redact guest store identifiers. No product binaries, live profiles, credentials or crash dumps are needed to read this report.
