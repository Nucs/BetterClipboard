---
after: command-line-for-scripts-and-ai-agents
---
# How it works

- **The panel.** It is built once and never hidden between uses: Windows keeps it off the screen (cloaked) while it
  stays drawn, and after every copy its list is updated in the background. Win+V moves the finished panel to your cursor
  and puts it on screen in one step, with no fade or slide. On a test machine without a graphics card, the panel was
  complete about 0.1 s after the key, against 0.6 s before this change.
- **Start-up.** BetterClipboard ships precompiled (ReadyToRun), so none of its code is compiled while you wait. On a
  test machine without a graphics card, Settings opened in 0.6 s instead of 1.2 s, and the first Win+V after a start
  took 0.09 s instead of 0.21 s.
- **Memory.** A little while after you put the panel away or close Settings (never while either shows),
  BetterClipboard frees the memory it no longer uses. It keeps the pages the panel needs: handing them back to
  Windows made a Win+V after a pause wait for them, up to half a second on a PC short of memory. Pictures are decoded
  at the size they are drawn, and a decoded full-size picture is let go when the panel closes. Settings leaves caches
  behind that only a new process gives back, so a few seconds after it closes, BetterClipboard starts a fresh copy of
  itself: the new copy holds the shortcuts and takes over the tray icon before the old one exits, and reads any copy
  made in between. On a test machine without a graphics card, it needed about 53 MB of private memory at rest after a
  start (87 MB in 0.2.10), and Task Manager's *Memory* column showed 32 to 52 MB.
- **Capture.** Windows sends a change notification through `AddClipboardFormatListener`. The listener reads
  the current clipboard on a high-priority thread. It skips paused and ignored sources before requesting
  content. An app using OLE may still be writing the copy, so BetterClipboard gives it time to finish.
  - During a rapid burst, a later copy can replace an earlier one before the listener runs. There is no
    fixed interval that guarantees every intermediate copy on every machine.
  - The listener retries the latest eligible copy if the clipboard is busy. *Settings › Capture reliability*
    counts superseded notifications. One copy published in several stages can generate several notifications.
  - A watchdog re-arms the listener if Windows stops delivering notifications.
- **Privacy markers.** Copies flagged by apps as private (`ExcludeClipboardContentFromMonitorProcessing`,
  `CanIncludeInClipboardHistory = 0`, `Clipboard Viewer Ignore` — used by password managers) are never
  recorded. Many managers, Electron-based ones especially, don't set these flags. The ignored-apps list
  catches those by the name of the process that made the copy.
- **Other sources.** Each tab for another app watches its source in the cheapest way that still sees every
  change:
  - screenshot folders: a folder watcher;
  - the Win+R list: a registry change notification;
  - the agents' history files: a reader that keeps a checkpoint per file and reads only the bytes added since. A
    folder watcher alone is not enough: Windows reports no writes to a file that another app keeps open, so a
    short check every 5 seconds backs it up;
  - Notepad++'s unsaved tabs: a folder watcher on its backup folder; a tab is read only once it rests for a minute;
  - files opened in Notepad++: a notification when its window title changes, and every 5 seconds one question for how
    many documents it has open; BetterClipboard asks which ones only when the title or the count changed;
  - PowerShell's history file and Everything's list of opened files: read only when you open their tab;
  - Command Prompt windows: read by a short-lived helper process, so that a window that closes during the read
    can never take BetterClipboard down with it.
- **Forget forever.** Everything that would be stored — live copies, screenshots, Win+R commands, kept commands
  and prompts, `bclip put`, the Windows import — is checked against the forget list before anything is written.
  Text is fingerprinted after unifying line endings and trimming surrounding whitespace, pictures by their
  decoded pixels, file lists by their paths. While the list is empty, nothing is even hashed. The list lives in the encrypted database, not in `settings.json`: a bare
  hash of a short password could be guessed offline.
- **Storage.** One SQLite database, fully encrypted with [SQLite3 Multiple Ciphers](https://github.com/utelle/SQLite3MultipleCiphers)
  (ChaCha20-Poly1305: every page, the write-ahead log, the full-text index, thumbnails and the prompt archive).
  Search uses an FTS5 trigram index on the decrypted pages in memory.
- **The key.** A random 256-bit key, stored only sealed with Windows DPAPI for your account, with extra
  entropy derived (HKDF-SHA256) from this PC's `MachineGuid` and your account's SID. The history folder
  name is a UUIDv5 computed from the same binding. Result: the history opens only for BetterClipboard, on
  this Windows installation, signed in as you. It protects the data at rest — stolen disks, backups,
  other accounts — but, like every DPAPI-based app, not against malware already running as you.
  A history that can no longer be decrypted (e.g. after reinstalling Windows) is set aside, never deleted. The key file is
  kept twice, both sealed alike, so a damaged one does not take the history with it.
- **A damaged history.** Every page of the database carries a checksum, so a page that a power cut or a failing drive
  ruined is noticed. BetterClipboard then copies everything that can still be read into a new database, checks it, and puts
  it in the damaged one's place in one step, at the start or while it runs; copies made meanwhile wait and are stored
  after it. One bad page usually costs nothing, because texts and file lists are stored twice in the file. A notification
  says what was saved, and the damaged file stays beside the new one (`history.db.damaged-<time>`). The database's first
  page, without which nothing else can be decrypted, is kept a second time in `history.db.first-page`.
- **Files another program holds.** A backup or a virus scanner can keep `settings.json` or the history from being opened for
  a moment. A start waits for them, and says so on its tray icon: as long as it takes for the history, up to 5 minutes for
  the settings. After that it runs on the default settings with capturing paused: it deletes and imports nothing, reads
  no other app and leaves your file untouched. It speaks your language all the while, from a copy in
  `interface-language.txt`. Your settings apply as soon as the file can be read, with whatever you changed meanwhile.
- **Updates.** The check reads GitHub's release list and keeps a copy with its entity tag, so an unchanged list
  costs one "not modified" answer a day. A failed check is tried again after 1, 2, 4 … hours, and never before a
  rate limit ends. An approved update is downloaded only from this repository's release downloads, and its
  SHA-256 must equal both the release's `SHA256SUMS.txt` and the digest GitHub computed at upload. A running
  program cannot replace its own folder, so the app takes `install.ps1` out of the verified package and runs it
  with Windows PowerShell, without a window: it checks the package once more, asks BetterClipboard to close
  (queued copies are saved first), swaps the folder by renames — a failed swap puts the old folder back — and starts
  the app again. It writes its outcome to a file, which the app reads at its next start to tell you how it went.
  Only the install folder is touched. A copy extracted from the zip is updated by the new version's own program
  instead, started from the unpacked package: it asks BetterClipboard to close, renames each of the release's files
  aside and copies the new one in its place (a file that cannot be replaced puts every file back), writes the same
  outcome file and starts the app again from the same folder.
- **Languages.** Each interface language is one catalog embedded in the program, with its flag, so one build holds
  every language and no copy can miss a language file. Strings are found by their English text, counts take the form
  each language needs (CLDR's plural rules), and a string a translation lacks shows in English; a language is offered
  once nearly all of it is translated. Every English string carries a description for translators. A right-to-left
  language keeps the left-to-right layout, and its text is embedded right to left so each sentence reads in its own
  order. Logs and `bclip`'s output stay English. See [docs/localization.md](https://github.com/Nucs/BetterClipboard/blob/main/docs/localization.md).

Limits you change in *Settings › History* apply when you close Settings; until then a line under the box says how many
items the new number deletes.

*Settings › App › Reset all settings* first shows every setting it would change, with its old and its new value, and
archives your settings as `settings-before-reset-<time>.json` in the data folder. It takes nothing you copied: a setting
whose default could delete something, a size budget for example, keeps its value unless you tick *Delete data too*. To go
back, exit BetterClipboard and copy the archived file over `settings.json`.

Data lives in `%LOCALAPPDATA%\BetterClipboard` (`stores\<id>\history.db` + `history.key`, `settings.json`,
`interface-language.txt`, `logs\`, `updates\`), for every kind of install, the Microsoft Store edition included (where
Windows does not let it write that folder for real, it uses
`%LOCALAPPDATA%\Packages\<its package>\LocalState\BetterClipboard`). Logs never contain clipboard content.

The research behind all this — how Win+V is built (service `cbdhsvc`, the `TextInputHost` panel,
Explorer's hotkey), why it forgets, its on-disk format for pins, and the measurements quoted above — is
in [CLAUDE.md](https://github.com/Nucs/BetterClipboard/blob/main/CLAUDE.md).
