# BetterClipboard 0.2.16 stability retest

The four blockers in the [original audit](audit.md) passed their regression checks on Windows 11 x64 at [`d232245`](https://github.com/Nucs/BetterClipboard/commit/d2322455c30962e3afa20f38897c9d8c9a338ed3). The application changes end at `8f58c76`. The last commit fixes the QA editor's handling of a locked output file.

| Original finding | Retest |
|---|---|
| Pause lost during startup | Separate 304-second settings locks preserved Pause and the ignored-app rule. Excluded copies stayed absent across restart. |
| Source application failed to copy | No failed OLE flushes in 100 trials, including 20 controls without BetterClipboard. The mixed run kept 2,730 of 2,730 OLE writes. |
| Wrong paste after Win+V | All 48 mixed-delay trials pasted the intended item. Two guests each passed 96 focus-taking trials with the first letter sent at 5 ms. Alt+Tab still dismissed the panel. |
| Ctrl+F leaked into the editor | All 35 targeted searches pasted the right item without typing into the editor. The mixed run also passed 258 focus transfers. |
| Rapid clipboard changes | All 178 mixed batches kept their last item. In the separate short test, 485 of 500 copies at 2 ms and 220 of 500 with no intentional gap were stored. |
| Settings opened behind the panel | Secondary launch dismissed the panel and put Settings in front. |

The [911-second run](evidence/retest-metrics.json) completed 902 panel cycles and 451 status and search pairs with no unexpected restart, hang or leaked query. All 126 private values stayed excluded. A [separate forced-stop test](evidence/retest-recovery.txt) restored the panel in 3.13 seconds with all 12,539 records. Another clean restart retained the next copy exactly once.

The disposable Claude Fleet guests used synthetic data. The integration checks included actual Notepad++, Everything, ShareX and Snipping Tool workflows, isolated shell histories, and synthetic Claude Code and Codex histories. Windows 10 and native ARM64 still need manual coverage.

Use the current [regression script](../../../tools/e2e/test-stability.ps1) and [paste target](../../../tools/e2e/PasteTarget.cs) in a disposable Windows guest. The adjacent `replay.ps1` preserves the original measurements. [CI](https://github.com/Nucs/BetterClipboard/actions/runs/51397286072) passed 5,061 tests with six skips. [Docs](https://github.com/Nucs/BetterClipboard/actions/runs/51397286282) also passed.
