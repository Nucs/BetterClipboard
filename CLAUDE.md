# BetterClipboard — CLAUDE.md

BetterClipboard replaces Windows' Win+V clipboard history (25 items, wiped at every restart, 4 MB per item, no search) with a
persistent, searchable, encrypted clipboard manager for Windows 11 and Windows 10 2004+: .NET 10 + WinUI 3. It takes Win+V over,
imports what Windows still remembers, and gives other apps' histories tabs of their own (ShareX, Snipping Tool, Notepad++,
Win+R, PowerShell, Command Prompt, Claude Code, Codex, Everything). Editions: the PowerShell installer (per user, for every
user, or with UI access), the portable zip, a Chocolatey package (built, not published) and the Microsoft Store edition (the
same code as an MSIX package).

## This file
- Current state only: what exists and what is decided, as dash lines of one to three lines, in the present tense. No dates,
  versions, measurements, QA records or history: those belong in commit messages (extensive, per the global rules).
- A feature line ends with its tag (§N.N); code comments cite it as `CLAUDE.md §N.N`. A new feature takes the next free number
  (§2.98 on). A changed feature edits its line; a removed one deletes it.
- The design notes, verified facts and history behind every tag, up to this rewrite: `git show a8393fb:CLAUDE.md`.
- Longer write-ups live in `docs/`: `ditto.md`, `rich-previews.md`, `app-formats.md`, `microsoft-store.md`, `store-listing.md`
  (the Store listing kit), `chocolatey.md`, `code-signing.md`, `localization.md`, `release-notes-languages.md`,
  `password-managers.md`, `whats-new.md` (what a release adds to the What's new window), and the docs site's guides in
  `docs/website-src/guides/`.

## Project
### Layout
- `src/BetterClipboard.Core` (net10.0): everything OS-agnostic, pure and unit-tested: models, codecs, the encrypted store
  (`Storage/`), keys (`Security/`), capture (`Services/`), FUZZ (`Search/`), the bclip protocol (`Cli/`), integration logic,
  settings, diagnostics, presentation rules, updates, localization catalogs, editions, text view, editing, titles, the What's
  new window's rules, scenes and content (`WhatsNew/`).
- `src/BetterClipboard.Windows` (net10.0-windows10.0.26100.0): every Windows call: `Interop/` (LibraryImport), the clipboard,
  hotkeys and hooks, paste injection, placement, shell surfaces, UI access, WIC imaging, Windows' history import, tray, fonts,
  the bclip pipe server, integration watchers and IPC clients, update installers, Store packaging, the crash watcher.
- `src/BetterClipboard.App` (WinUI 3, unpackaged, self-contained; no AI/ML/Search/Widgets packages): `Program.Main` (single
  instance, command-line modes), `AppController` (composition root, one partial per feature), `Views/ClipboardFlyout*` (the
  panel), `SettingsWindow`, `LanguageWindow`, `StoreSetupWindow`, `UpdateView`/`UpdateDialog`, `WhatsNewWindow` (its pictures in
  `Assets/WhatsNew/<version>/`), `UiCallbacks.cs`.
- `src/BetterClipboard.Cli`: `bclip.exe`, published self-contained next to `BetterClipboard.exe`; the Store package's console alias.
- `tests/BetterClipboard.Core.Tests` and `tests/BetterClipboard.Windows.Tests`: xunit.v3 on Microsoft.Testing.Platform. Core runs
  one class at a time; Windows tests drive the real clipboard only inside a private window station, and every test reads English.
- `tools/`: `probes/` (research probes and WinUI labs, metadata only), `release/` (packaging, dev installs, Store, Chocolatey,
  release notes), `localization/catalog.py`, `readme/` (photos, hero GIF, gallery, Store frames, demo data, translation check),
  `whats-new/` (the photos and pictures of the What's new window), `e2e/`, `launch_dev.py`, `make_icon.py`, `make_flags.py`,
  `make_store_assets.py`.
- `packaging/chocolatey` (package template), `packaging/msix` (manifest template, `identity.json`, logos, listing assets).
- `install.ps1` (the installer, Windows PowerShell 5.1 and 7), `.github/workflows/` (`ci.yml`, `release.yml`, `chocolatey.yml`,
  `store.yml`, `docs.yml`), `docs/website-src` (the docfx site), `docs/translations/` (README in four more languages),
  `docs/release-notes/<version>/` (release-note translations).
- Shared build config: `Directory.Build.props` (docs on, nullable, version, Product/Company for every project, the Store build's
  own obj/bin under `artifacts/store-build`), `Directory.Packages.props` (central versions), `global.json` (SDK 10.0.1xx and the
  Microsoft.Testing.Platform runner, which xunit.v3 needs on .NET 10).

### Threads
- UI thread (WinUI dispatcher): controller, panel, Settings, view models. Every other thread posts through
  `TryEnqueueGuarded`.
- Clipboard STA message window (Highest): format listener, immediate read, 2-s watchdog. Input message window: RegisterHotKey
  and the takeover hook. Tray: a hidden top-level window. Commands thread: named events of second launches.
- History worker: one consumer channel; every store write goes through it (classify, analyze pictures, upsert, prune, events).
  Reads hit SQLite (WAL) from the thread pool.
- One watcher or thread per integration, only while its switch is on; the update timer on the pool; the bclip pipe only while
  Command line is on; the crash watcher is a process of its own.
- Nothing heavy on a hook thread (Windows silently drops slow low-level hooks); the clipboard thread copies bytes and closes.
- What a drag of cards holds is asked for on COM's threads and read on the pool, never on the UI thread (§2.94). A thread of its own
  follows the mouse until the button comes up, and the fields of windows XAML draws are asked for on the pool (§2.95).

### Data and overrides
- `%LOCALAPPDATA%\BetterClipboard\`: `stores\{id}\history.db` + `history.key`, `settings.json`, `interface-language.txt` (the
  language once more, §2.88), `logs\betterclipboard-*.log` (14 days), `installer.json`, `updates\`, `dev-builds\`,
  `error-reports\` (20 at most, 30 days), `settings-before-reset-<time>.json` (one per reset, kept for good, §2.97). Every edition
  uses this folder; it stays after an uninstall.
- The Store edition's update switch leaves `logs\betterclipboard-store-update.log` (its helper's, logged again and deleted by
  the next start) and, when File Explorer started the new version, `store-update.start` (its arguments, taken once within
  2 minutes) (§2.47).
- `BETTERCLIPBOARD_DATA_DIR` moves the data and scopes the instance (own lock, events, pipe, no takeover hook next to the real app):
  use it for every experiment.
- Overrides honored by every instance: `BETTERCLIPBOARD_SHAREX_DIR`, `_SCREENSHOTS_DIR`, `_RUNMRU_KEY`, `_PSREADLINE_DIR`,
  `_CLAUDE_DIR`, `_CODEX_DIR`, `_NOTEPADPP_DIR`, `_EVERYTHING_INSTANCE`; by isolated instances only: `_UPDATE_FEED`,
  `_ERROR_REPORTS_URL` (a stand-in Worker; without it an isolated instance keeps, asks and sends no error report).
- Test switches: `BETTERCLIPBOARD_CLIPBOARD_TESTS=1` (real clipboard), `BETTERCLIPBOARD_HOOK_TESTS=1` (real hooks),
  `BETTERCLIPBOARD_EVERYTHING_EXE` (a real portable Everything).

### Build, test, run
- `dotnet build BetterClipboard.sln`; `dotnet test --solution BetterClipboard.sln` (never `-v q`: it reports zero tests). Test
  executables also run directly: `<Tests>.exe -class <FQN> -showliveoutput`.
- The solution build puts the app in `src/BetterClipboard.App/bin/x64/Debug/net10.0-windows10.0.26100.0/win-x64/`; a
  project-level build writes elsewhere, so end-to-end scripts would run a stale exe. The running exe is locked: `--exit` first.
- App switches: plain start (opens Settings, or activates the running copy), `--background` (tray only), `--show-flyout`,
  `--exit` (drains queued captures).
- Internal modes, recognized first in `Program.Main`: `--set-hotkeys [--validate]`, `--set-update-check on|off`,
  `--set-error-reports off|ask|automatic`, `--read-console-history <pid>`, `--apply-portable-update …`, `--restart-after
  pid:ticks`, `--all-users-startup`, `--clipboard-sequence`, `--store-update-from NAME --store-update-attempt N` (the Store
  edition's start into a deferred update: a contract with every released Store version), `--watch-crashes …` (the crash
  watcher, with `--reports DIR
  --edition E` while reports are kept), which restarts the app with `--crash-watch` [`--restore-panel`], and its helper
  `--read-frozen-stack pid:ticks FILE`.
- `python tools/launch_dev.py` runs a copy of the build next to the installed app (own data folder, Alt+Win+V, the user's
  environment); `--exit`, `--exit --clean`.
- Release checks: `release_notes.py check`, `test-release-notes.py`, `test-update.ps1`, `test-install-folder.ps1` (both
  PowerShells), `test-failed-update.ps1`, `test-iex.ps1`, `test-all-users.ps1` (CI or a disposable VM only), `test-submit-store.ps1`,
  `test-store-listing.py`, `docs/website-src/build.ps1 -Strict`.
- Dev builds for this PC: `tools/release/publish-dev.ps1` (skill `local-dev`); the installed app's update button offers them.

## Features

### Capture
- The listener reads ordinary copies immediately. A pending OLE producer gets time to flush. The first update or a retry
  can see the sequence halfway through the flush. Only real notifications form the pair that allows an early read.
  Intermediate copies overwritten before the reader runs are counted. The last eligible copy is retried (§2.3).
- The source app is the clipboard owner's window, else the window in front, never BetterClipboard's own ("Unknown app") (§2.3).
- Own writes are skipped by sequence number, and so is a change that leaves BetterClipboard's window the owner (Explorer's rename
  box rewrites the clipboard at every paste) (§2.3, §2.59).
- A brief clipboard collision gets a bounded retry that yields to the holder before the timer takes over. The listener
  retries for up to 10 s, a newer change winning. A late read logs the holder without content (§2.3).
- Privacy markers are honored before any content is read: `ExcludeClipboardContentFromMonitorProcessing`, `Clipboard Viewer
  Ignore`, `CanIncludeInClipboardHistory = 0` (an unreadable value excludes) (§2.3).
- Kept formats: text, file lists with their drop effect, HTML, RTF, URL, PNG and the original DIB; app-private formats only with
  *Preserve app-specific formats*; a byte budget is checked before copying; GDI handles and synthesized twins are never kept (§2.3).
- A picture too large with its uncompressed bitmap is kept as its PNG alone (a screenshot of two 4K screens), and gets the bitmap
  back on its way to the clipboard (§2.6, §2.53).
- The same content is one entry: a re-copy moves it to the top with the newest formats; pictures dedupe by decoded pixels, so
  a DIB and a PNG of one picture merge (§2.3, §2.6).
- Whitespace-only text without a picture is never recorded, from any channel; it stays on the clipboard (§2.3).
- Pause capturing, ignored apps (seeded with ~65 password-manager and authenticator process names, new names arriving once,
  deleted ones staying deleted), *Record images*, *Record copied files* and the size limit apply to every live channel (§2.8).
- Capture reliability counters in Settings; a 2-s watchdog catches a missed change and re-registers the listener (§2.3).
- Paths copied as text (every line a path) are listed in the Files tab too, by a precision-first detector; the kind stays text
  (§2.13).

### Storage, encryption, privacy
- SQLite3 Multiple Ciphers (ChaCha20-Poly1305) under Microsoft.Data.Sqlite; FTS5 trigram index for substring search in every
  script; WAL, flushed at every commit; schema changes are additive so older builds still open the file; a newer schema is
  refused (§2.6).
- The key: a random 32-byte DEK sealed with DPAPI (CurrentUser) and an HKDF binding of MachineGuid + the user's SID, which also
  names the store folder; its file is kept twice (`history.key.copy`), and a missing or damaged one comes back from the copy. A
  store that cannot be opened is renamed `*.unreadable-<time>` and a new one starts: never deleted (§2.6.1).
- Settings › Privacy › Encrypted history names a store or a damaged file that lies aside, for as long as it is there (§2.6.1,
  §2.89).
- A damaged database (SQLite's errors 11 and 26, or a drive that keeps failing) is repaired, at the start or on the history's
  worker: every readable entry goes into a new, checked database that takes its place in one step, a lost row or payload is made
  again from its twin when the content hash proves it, the damaged file stays as `history.db.damaged-<time>`, and a notification
  says what was saved; nothing altered or deleted ever comes back (§2.89).
- `history.db.first-page` is a second copy of the page nothing decrypts without, renewed at the start, half-hourly and at the end
  (§2.89).
- A copy that meets a held file is tried again for ~5 s; one that cannot be kept is told, once per half hour (§2.89).
- Retention: no item limit and a 16 GB size budget by default, items up to 64 MB, age limit off; pinned and grouped items are
  never pruned; unpinning or leaving the last group restarts an item's retention clock without moving it (§2.60, §2.11).
- A limit changed in Settings that deletes (items, days, budget, kept and hidden lists) applies once Settings closes, all in one
  change; a line under its box says how much it will delete, and the wheel over it scrolls the page (§2.60, §2.62).
- Budget warnings: a tray notification at 90, 92, 94, 96, 98 % and full, each once (click → Settings at the budget); Settings ›
  History shows a "Now:" line under every limit and a bar (§2.60).
- Tombstones keep deleted content out of imports and catch-ups for 30 days; a new live copy lifts them (§2.6).
- *Forget forever…*: deletes the entry and its look-alikes (line endings, outer whitespace) and keeps every future copy out on
  every channel; the frozen SHA-256 fingerprint lives only in the encrypted store; Settings › Privacy lists them with *Allow
  again* (§2.12).
- Logs never hold clipboard content, keys or identifiers; logs and `bclip` stay English (§2.8, §2.37).
- The requests the app makes by itself: the daily update check of GitHub's public release list (never in the Store edition),
  and the error reports the user allows (§2.8, §2.86).
- Error reports, opt in, every edition: asked once in a window of its own that shows the report as it would be sent; then sent
  automatically, after asking each time, or never (Settings › Privacy, `install.ps1 -NoErrorReports`); a crash or a freeze, with
  its stack, goes as JSON to `https://reports.nucs.dev`, a Cloudflare Worker (§2.86).
- The answer in force decides at every single report: a new *Don't send* stops a round that waits or sends, deletes what is kept
  and closes an open report window. Only the Worker's own (JSON) answer deletes a report; a sign-in page's or a proxy's keeps it
  (§2.86).
- Every report window's first step has an optional "What were you doing?" box, sent as the report's `note` and shown in its
  preview; one written over the question's example waits for the next report. A launch by hand opens reports that wait for an
  answer instead of Settings: the Store edition's notification click is such a launch (§2.86).
- Asked once: *Not now* on the question asks from the next failure on, *Don't ask again* (there and after every failure) is
  Settings' *Don't send*; "automatically, or ask each time?" comes once; a report sent or turned down is never offered again;
  the history keeps a copy of the answer for a stay on a version that drops it from the settings (§2.86).
- A report window's steps start with the keyboard on the question, never on an answer: it comes in front by itself, and a space
  of a sentence typed into another program must not agree to anything (§2.86).

### Win+V and shortcuts
- Win+V uses `RegisterHotKey` when free, else a low-level hook that takes the chord and taps an unassigned key so Start stays
  closed. Repeats and the key-up stay with the hook that took the press even if a modifier is released before V. Quitting
  gives Win+V back at once (§2.4, §2.59).
- The panel reads the modifier keys at its first hook event so a release still traveling through an older hook cannot
  leave Win held in the panel after the user lets go (§2.59).
- *Release from Explorer* (the installer's default) writes Win+letter keys to `DisabledHotkeys` and restarts Explorer once:
  plain `RegisterHotKey`, also over elevated windows (§2.4, §2.25).
- Up to 8 shortcuts; the shortcut box records any combination pressed (also ones other programs own), names every key, refuses
  unsafe ones with a reason, and keeps a "Used before" list (§2.25, §2.26).
- Over Start or Search the panel opens beside it (Start stays open, pastes go into its search box); over Quick settings, the
  notification center or Task View, or without room, the surface closes first like Esc (§2.61).
- A copy installed with `-UIAccess` opens the panel above Start and Search (§2.63).

### The panel
- Always ready: the window is cloaked, never hidden, kept drawn and current, so a summon only moves and uncloaks it; a warm-up
  builds it after start, and a Win+V meanwhile opens that one panel once it is built and drawn; lists are patched in place, never
  cleared, and play no animations (§2.27).
- It leaves the keyboard with the app by default (*Leave the keyboard with your app*): the app keeps its focus and its open
  rename; a hook gives the panel its keys, typing searches, the caret is drawn, Ctrl+A selects the search (§2.59, §2.74).
- *Panel position*: next to the text cursor (Win32 caret, or the accessibility caret of Chromium, Firefox and consoles), next to
  the mouse, centered on the main screen, or centered on the screen under the mouse (§2.38, §2.64).
- Resizable, the size remembered per DIPs; the minimum follows the header buttons shown; a background drag moves it (§2.23, §2.5).
- Leaving it closes it (also while a viewer, peek or menu shows); a peek never opens over a resting mouse (§2.56).
- The pin keeps the panel open after pasting, always on top: item after item goes into the app last used (§2.55).
- *Buttons in the panel*: show, hide and order the pin, Updates, Pause, Groups and Clear (Clear hidden by default); the search's
  glass stays first and the gear last (§2.55, §2.58).
- *Search box*: behind a magnifying glass by default, opening in the header or under it, or always shown. The glass, Ctrl+F, the
  first letter and the search's toggles open it; Esc and × end the search and close it in one press, and the next Esc closes the
  panel; every summon starts with it closed (§2.92).
- *Bottom bar*: off, the cards take its room; a message (a command not run, a file that is gone) brings it up while it lasts (§2.92).
- *Background transparency*: 0–100, 50 being Windows' own acrylic; the glass stays glass while another app has the keyboard
  (§2.58).
- *Lines per card* 1–40 (default 4); previews hold up to 16,000 characters and 40 file names (§2.57).
- *Always open in All* (off): every close returns the panel to All; otherwise it opens in the tab last chosen (§2.70, §2.28).
- Theme: Windows', light or dark; *Text font* for copied text, one for all or one per place (§2.79).
- Tooltips, the rating banner and every popup keep the search box's keyboard; only popups may take it (§2.66).

- The shortcut holds early panel input until the hook or focused search can take it. Ctrl+F keeps taking search keys through
  activation. A deactivation during a summon is checked after the foreground switch. Opening Settings from any entry
  point puts the panel away and keeps its pin for next time (§2.27, §2.59).

### Getting around
- Tabs: All, Pinned, Text, Images, Links, Files, then each integration's tab while it is on and has something; Left/Right go round
  the shown tabs; a right-click moves, hides (or hides with its rows) and shows tabs again (§2.28, §2.40, §2.42).
- The tab strip scrolls sideways (arrows, wheel, drag) and keeps the shown tab in view (§2.23).
- Every load selects the newest copy; in the plain history the pins sit just above it, out of view, reached by Up or scrolling
  (§2.28).
- The mouse selects the row under it only after a real move; hovering never scrolls (§2.28).
- Up from the top row walks into the groups column: one group or none shown, each step shows what it lands on; several merged,
  Space/Enter add or remove groups (§2.28, §2.31).
- A tab change nobody asked for (WinUI selecting by itself) is undone and logged (§2.72).
- Keys: Enter paste, Shift+Enter paste as plain text, Ctrl+1…9 paste the nth row, Ctrl+P pin, Del delete, F2 edit, Ctrl+T title,
  F3 view, Ctrl+G groups column, Ctrl+F search box, Ctrl+Enter / Ctrl+Shift+Enter run a Win+R command, Alt+C/W/E/F search
  toggles, Esc (closes a popup, then ends the selection, then the search, then closes), Menu / Shift+F10 the card menu (§2.28,
  §2.11, §2.94).

### Several cards at once
- Ctrl+click selects a card or takes it out, Shift+click the run from the last one, Ctrl+Shift+click adds a run; Ctrl+Space and
  Shift (with Ctrl: adding) with the arrow and page keys do the same, *Select* in a card's menu does it by touch (§2.94).
- While cards are selected a plain click selects too and never pastes. With nothing selected Shift+click selects a picture and
  pastes any other card as plain text (§2.94).
- The first selected card makes all cards step 20 DIPs aside for a box at their left, and the last one let go brings them back, the
  list in its place both times. The box of a selected card holds its place in the paste, and the card has a soft tint (§2.94).
- The strip left of a card is its box: a click there selects and never pastes. The boxes stay under a mouse that has clicked one until
  it leaves them, Esc or × ends the selection or the panel goes; in a pinned panel also until the paste is over (§2.94).
- The selection outlives tabs, searches, groups and new copies; it ends with its use, Esc, × and every summon (§2.94).
- Enter, Shift+Enter (as text), Ctrl+C, Del (asks, unless it is one card in view, and says how many are pinned or not shown), Ctrl+P,
  the menu of a selected card, a group and a drag take all of them; F2, F3, Ctrl+T and Ctrl+1…9 stay with one card (§2.94).
- The bottom row counts the selected cards and those the list does not show, with Paste, Copy and ×, also with *Bottom bar* off
  (§2.94).
- A pinned panel that has left its keys to the app takes them again for cards selected with a click, and for the search box opened
  with one; the click that ends it gives them back (§2.94, §2.59).
- No hover peek opens while cards are selected or a button is down. A click made as one opens, and one with Ctrl or Shift on an open
  one, is the card's (§2.94, §2.24).
- Cards are dragged out of the panel with the mouse, a selected one with all of them, Ctrl at the press selecting it first. Programs
  get files for pictures and files, text for texts, both for a mixed choice, and every format of a single text card (§2.94).
- The dragged card hangs below the pointer: the line of text at its tip, and the program's caret in it, stay in sight (§2.94, §2.95).
- The panel stays while the button is down. A drop into a program ends like a paste, one on a group's icon adds the cards; Esc, or a
  place that takes nothing, changes nothing (§2.94).
- Once the cards have left the panel for good it gets out of their way: it turns see-through, which ends the way back to a group, and
  then goes, and the mouse goes through it. It comes back when the drag is given up, and a pinned one as soon as the cards are
  dropped; what is typed after letting go is the program's (§2.95).
- A quick press that comes up on its own card is a click, however far the hand slipped; a slow one that went far is a drag given up
  (§2.94).

### Search
- The list follows the search 0.4 s after the last key; Enter cuts the wait short and pastes the best match; arrow keys pressed
  meanwhile are replayed on the results; Esc and × clear at once (§2.76).
- Classic search: words ANDed over the indexed text (32 K characters), whatever their case in every script; toggles inside the box:
  Aa (match case), W (VS Code's whole-word rule), .* (.NET regex, non-backtracking first, 250 ms limit, the error outlined red)
  (§2.6.2).
- FUZZ (Alt+F, a three-state toggle): accents, look-alike punctuation, typos, separators, camel humps, letters in order, English
  sounds-alike and the wrong keyboard layout; best matches first, or FUZZ ↑ weighing match and recency as one score (§2.78).
- Titles first: when the search matches some card's title, only titled matches show until no title matches (§2.73).
- Toggles are remembered; the text is cleared at every summon; empty states name the toggles in effect (§2.6.2).
- Not covered by the toggles: `bclip search` and the Everything tab's picks (Everything searches those) (§2.6.2, §2.78).

### Cards
- A card shows its kind's glyph, a caption (app · time · details), its text in the code font (every text card is monospace),
  picture thumbnails and color swatches; cut-off cards show a "⋯" line and the eye (§2.50, §2.57).
- *What cards show* (Settings › Panel): each of a card's 17 parts stands above the content, below it, shows on hover or never (the
  content's own: visible or not), in three tables of circles whose bold row moves its whole group; the words' order, and each
  line's side (left, right, or split with the time at the right edge) (§2.87).
- On hover is inside the card under the mouse, or the one the arrow keys reached, never a tooltip: it joins the line below the
  content, else the one above, else makes one below, and nothing that shows at rest moves (§2.87).
- An icon whose line has no words stands beside the content; a card with nothing else left shows its content; the text viewer's
  header stays whole (§2.87).
- Every area of the looks has examples beside its choices, the last one with the mouse on it, and Reset, Undo and, for the cards,
  Shuffle under them; a click there never moves the control it was made with from under the mouse (§2.87).
- Card menu: Paste, Paste as plain text (file lists: Paste paths as text), Copy only, Pin/Unpin, Groups, View, Edit, Title…,
  Delete, Forget forever…, plus kind actions (Open link; Run / Run as administrator; a picture's file actions) (§2.11, §2.49).
- Titles: a title of the user's own at the start or the end of a line or on one of its own, above the content or below it,
  optionally instead of the app's name, bold by default; searchable; follows copies and edits like pins and groups (§2.73).
- Settings › Panel › Card titles moves every title at once but those the title dialog gave a place of their own (*As in Settings*
  unticked) (§2.73).
- Edit (F2): the text viewer turned editor; cards only the clipboard gave change in place, cards another app keeps (Notepad++
  tabs, Win+R runs, every integration) save as a new card of origin Edited; unsaved drafts are kept in the store, also through
  an exit; outside changes ask before reloading (§2.71).
- Delete keeps a tombstone; Clear history (Settings, or the hidden-by-default trash) keeps pinned and grouped items unless
  "everything" is chosen (§2.6, §2.11).

### Pasting
- Enter writes the clipboard off the UI thread, re-activates the target while BetterClipboard still owns the foreground, and
  injects Ctrl+V once the window's input thread answers: nothing runs between the Enter and the Ctrl+V; the rest of putting
  the panel away follows (§2.5, §2.52).
- A paste never types "v": Ctrl stays down until the window took the V, and keys typed meanwhile are held back and replayed
  after the paste, with the modifiers that were down before it (§2.54).
- Formats are read ahead while a card is selected; plain text strips formats; a stored "cut" becomes "copy" (§2.5, §2.52).
- Into a window running as administrator a non-elevated copy injects nothing: the item stays on the clipboard with one
  notification per window (§2.5).
- *Paste after choosing an item* (on) and *Move pasted items to the top* (on); a choice that pastes nothing logs why (§2.52).
- An edit box, plain or rich (Notepad), that was turned away because another program had the clipboard open gets the Ctrl+V again
  (§2.54).
- Cards let go over a field whose program takes no drop are pasted there: a file being renamed, the Run box, the fields of dialogs and
  of Windows Forms, File Explorer's address and search boxes, Settings, the classic console, Remote Desktop. "Paste here" stands
  beside the pointer instead of the card; BetterClipboard clicks at that very pixel (never in a console, never on a button) and
  pastes, also with *Paste after choosing an item* off. A program that takes drops goes on taking them (§2.95).
- The classic console gets every choice as a paste, pictures and files as their paths on one line: of several dropped files it would
  itself take only the first (§2.95).
- A field nobody can see from outside is told by Windows' text pointer, once no program took the cards (§2.95).
- After its click such a paste waits until the field has the keyboard, and a field of File Explorer or Settings that turned the paste
  away, because a folder window had the clipboard open, gets the Ctrl+V again (§2.95, §2.54).
- Several cards go in as few Ctrl+V as keep their order: neighboring pictures and files as one list of files, neighboring texts as
  one text. The next follows once the target has read the last, and goes only to the window that took the first (§2.94).
- In a paste of several a picture is its own file while that still holds it, else a PNG in the temporary pictures folder under a name
  of its own; alone in its Ctrl+V a card keeps every format. Without a Ctrl+V (Copy only, no target, one as administrator) files and
  text go together (§2.94).
- Into a terminal (known by its window class) the pictures and files of several cards go as their paths, each in quotes, on one line,
  texts between them where they were chosen: as many Ctrl+V as anywhere, so an AI agent there knows the pictures (§2.94).
- Cards with nothing left are left out, what no longer gets to its window waits on the clipboard, and the user is told. What stays on
  the clipboard of several cards is marked, so that no clipboard history records it as a copy (§2.94).
- A terminal that does not come for its text (it asks about several lines or more than 5 KB, shows its settings, met another program
  at the clipboard) ends the paste: that text and all behind it wait on the clipboard as one line, and the user is told (§2.94).

### Groups
- The groups column (the ribbon button or Ctrl+G) grows the panel to the left; "+" makes a group with a name and one of 192
  icons in eight sections, searchable by name and search words in every language (§2.11, §2.81).
- Drag cards onto an icon to add them; a card shows its groups' glyphs; Ctrl/Shift+click show several groups merged as one list
  in the usual order; grouped items are never pruned (§2.11).
- Group icon menu: Add to view / Remove from view, Rename…, Change icon…, Delete group (its items stay) (§2.11).

### Pictures
- Hover peek over the drawn picture (Settings › Panel › Peek on hover: switch, delay, Shift) and the eye's viewer: full size,
  wheel zoom toward the cursor, drag to pan, Esc / click outside / X to close (§2.24, §2.77).
- Pictures shown from their stored PNG, or their bitmap with a BMP header (§2.53).
- A screenshot read from a file keeps its path, size, dates and format; its menu offers Copy path, Copy image as a file, Open
  file, Open folder while the file exists; every picture offers *Save to temp and ›* the same four (`%TEMP%\BetterClipboard`,
  cleaned after 30 days by default); the viewer shows the file on a band above the picture (§2.49).

### Long texts
- The text peek (off by default, 2-s delay when on) and the text viewer (the eye, F3, View): Formatted / As copied views,
  Markdown drawn in the code font with tables fitted to the width, 22 languages recognized and colored, XML and JSON re-indented,
  Wrap, line numbers, language picker, text size 50–300 %, pages of 64,000 characters for huge code (§2.50).

### Tabs for other apps
- ShareX: every screenshot ShareX saves enters the history at once (its folders and name patterns reproduced, its own clipboard
  copy merged by pixels); a catch-up at start; the ShareX tab while ShareX is there, noticed as soon as its folder appears; upload
  credentials never read (§2.10).
- Snipping: every picture Windows saves into the Screenshots folder (Snipping Tool's auto-save, Win+PrtScn) once its file is
  complete; the tab shows once it has a picture (§2.22, §2.36).
- No screenshot is left behind or comes twice (`ScreenshotIntake`, both flows): one that is held, still being written or that the
  history cannot store is tried again, across restarts, and holds up no other; reading never keeps its writer out (§2.10, §2.22).
- Prompts and Notepad++ tabs that the history cannot store (a full drive, a held file) are read again after a rest that grows from
  0.1 s to 5 min; a first import is over only once all of it is stored, so the pause never throws any of it away (§2.21, §2.41).
- Notepad++: its unsaved "new" tabs as cards updated in place while the tab alone holds the card (a new copy once a fifth of the
  text is lost, or once a copy, an import, an edit or another tab holds the card too), renamed with the tab; the files it opens
  as path cards; asked through plugin messages after an Authenticode owner check; nothing written to it (§2.41).
- Run: every Win+R command kept beyond Windows' 26; Ctrl+Enter runs it again, Ctrl+Shift+Enter as administrator where Windows
  can elevate it (grayed otherwise); Windows' list is never written (§2.17).
- Pwsh: PowerShell's own history files (every host), read live when the tab opens with every sharing mode; Cmd: open Command
  Prompt windows' history read by a helper process and kept; both live views, a command stored only when used (§2.19).
- Claude and Codex: every prompt the user sends to Claude Code or Codex, read from the agents' files as they write (watchers,
  a hot poll, a reconcile), kept in an encrypted archive that is not history; a line that cannot be read is left out, never the
  ones after it (§2.21).
- Everything: files and folders opened from Everything's results, live over its IPC after an Authenticode owner check, its saved
  run history while it is not running; Show in Everything on file cards (§2.14).
- The merged tabs order every row by its newest activity, one row per content; a kept item shows at the newer of its two times
  (§2.44).
- Delete in a live tab hides the item until it comes again; every list of the user's own choices is unlimited unless a limit is
  set in its card (0 = unlimited) (§2.62).
- The folders of all of them are watched by path (`FolderWatch`): one that is deleted, renamed away, replaced or missing at first,
  also together with the folders above it, is followed as soon as the path has a folder again, and what was saved meanwhile is
  fetched (§2.10, §2.22, §2.41, §2.21).
- Every integration has a Settings card with a status line and *Delete stored…* (parts, counts, examples; source apps' files
  never touched) (§2.43).

### Windows' own history
- Import at start (on) and on request: WinRT history plus the decrypted on-disk pins; each Windows pin comes over once, so a
  local unpin or delete stands (§2.7).
- Settings › Windows clipboard: a switch for Windows' own history (the Store edition opens Windows' page instead) and *Import from
  Windows* (§2.7, §2.47).

### Settings
- Sections: Shortcut, Panel, Pasting, Capture, History, Privacy, Windows clipboard, Integrations, App, Updates, Third party (Works
  with, Built with: every shipped component and integrated app with its official link) (§2.65, §2.20).
- A side menu lists the sections with their icons, and under the one in view its settings. A click glides the page there (a ring
  points the card out); the digits 1–9 and 0 go to the first ten sections unless a text box, a list or a dialog wants them. The
  menu follows the page as it scrolls; a section's arrow lists or folds its settings without moving the page (§2.93).
- The menu marks what a card warns of (a shortcut that does not work, a limit that will delete, the size budget from 90 %, an
  update that waits), and says at its foot whether copies are recorded, with a button that pauses it (§2.93).
- Settings opens 280 DIPs wider for the menu. Below 1040 the menu is a strip of icons, below 640 a button beside the search box
  opens it over the page; at another width the page keeps the place it shows (§2.93).
- A search box over the page filters it and the side menu (fuzzy fallback, translator keywords, the English of every text), Ctrl+F,
  0.4-s wait. The words found are marked in every text shown; a card found by a text it does not show names it ("Also found
  as: …") (§2.43, §2.76, §2.93).
- Windows' own title bar; Settings is never kept in memory after it closes, and the app restarts itself silently a few seconds
  later to give back what Settings loaded (§2.45, §2.46).
- App section: Language, Start with Windows, Restart after a crash, Keep the panel in memory (never keep … for 1 s–7 days …
  never release, the default), Data folder, Reset all settings, About (§2.37, §2.34, §2.85, §2.69, §2.97).
- *Reset all settings* puts every setting back to its default and takes no copy, pin, group or title. Its dialog lists each setting
  that changes with its old and its new value. Pause capturing, Error reports, Ignored apps, Language and Start with Windows stay,
  and so does whatever the user was asked or told once (§2.97).
- A setting whose default can delete something (a limit that keeps less; a switch or a largest item that records fewer formats,
  which the copies already kept then lose one by one) stays too, unless the user ticks *Delete data too*. It is never ticked by
  itself; the dialog then says how much goes, its button turns red, and a limit still waits until Settings closes (§2.97).
- Every reset first archives the settings in the data folder, and without the archive nothing is reset. Going back is putting that
  file in the place of `settings.json` while BetterClipboard is closed. A limit typed before the reset is dropped (§2.97).

### Languages
- English, Simplified Chinese, Russian, Spanish and Hebrew; one embedded catalog per language keyed by the English text, with
  CLDR plurals, a description per row and a flag; a new language is a new catalog file (§2.37).
- A picker with flags asks at every start until a language is chosen; Settings switches it with *Restart now* (§2.37).
- Hebrew reads right to left inside left-to-right windows, in a mirrored box where Windows draws it (a failed start's); WinUI's
  own text, dates, the font of Chinese characters and a screen reader's voice follow the chosen language (§2.37).

### Command line (`bclip`)
- Off by default (Settings › Privacy › Command line): while on, any program of the user can read the history. It talks to the
  running app over a per-user pipe that denies the network; the app stays the only key holder (§2.9).
- Commands: list, search, grep, get, copy, put, pin, unpin, delete (many ids), forget, wait, status (with the size budget),
  prompts, prompt, file, help, version; `--json` everywhere; exit codes 0/1/2/3/4/130 (§2.9).
- *Add bclip to PATH* (Settings) or `install.ps1 -AddToPath`; the uninstall removes it (§2.9).

### Updates
- The update button in the header (accent while an update waits) and its dialog: notes below the buttons, Update and restart,
  Later, Skip this version; nothing installs without approval (§2.29).
- Checked once a day from GitHub's public release list (cached with an ETag, retried with backoff); *Check for updates
  automatically* and `-NoUpdateCheck` switch it off (§2.29).
- A verified download (GitHub's asset digest + `SHA256SUMS.txt`) and the new release's own `install.ps1 -Update`, which swaps the
  folder and restarts the app; a copy in Program Files asks for administrator rights once (§2.29, §2.63).
- Portable copies update themselves in their own folder, file by file, all or nothing; an old file that cannot go back stays in
  `betterclipboard-previous-files-…` until an update succeeds, never in `.betterclipboard-update-backup…`, which every version
  empties at its start; the helper holds its staging folder open and asks a copy started meanwhile to exit (§2.48).
- A newer copy started by hand takes over from an older one; Start with Windows follows the copy that runs (§2.48).
- Chocolatey and all-users copies never check by themselves and copy their command instead; the Store edition updates through
  the Store (§2.29, §2.34, §2.47).
- Dev builds: a copy the installer installed also offers newer builds of `%LOCALAPPDATA%\BetterClipboard\dev-builds` (it opens the
  64 newest by the version in their names, so kept old builds hide nothing); a dev build is always offered GitHub's latest
  release as the way back (§2.39).
- The update tip at the button on day 1, 3, 7 and every 7th day while an update waits (never when checks are off) (§2.30).
- Release notes in the reader's language where translated (ENG / 简体中文 line, translations hidden in the body) (§2.67).
- After every update, a silent one too, a window shows once what the version brought: tiles, the large one playing, a winking
  *More details*, a story per feature with moving pictures (‹ ›, bars, pause), and the fixes. The versions stand in a list at its
  left, and scrolling on at the end of one leads to the version before (§2.96).
- It comes up beside the user's work and leaves them the keyboard: at a pause of 1.5 s of somebody who is there, never over a
  full-screen app, an open panel or another window of BetterClipboard, and never after a first install (§2.96).
- The tray menu and Settings › Updates › *What's new* open it at any time. The switch there, *Show after updates* in the window
  itself, turns the opening off; an update the user asked for then ends with a notification whose click opens it (§2.96).
- Its words are in all five languages, its pictures in the interface's language where the version has them and in English else; both
  come with the program, it loads nothing. Buttons and links in it open the panel and Settings' cards; while Windows' animations
  are off, nothing in it moves (§2.96).
- In every interface language but English a button at its lower left (the flag and "ENG") turns all of it into English and becomes the
  interface's own flag and name, which turn it back. The version, the place on its page and the pictures' moment stay; every opening
  begins in the interface's language (§2.96).

### Install and editions
- `install.ps1` (the README's `irm | iex` or a script block): verified download for the OS architecture, a folder swap, Start
  menu shortcut, Run entry, Installed-apps entry, Win+V taken over; a re-run keeps what Settings changed (§3.1, §2.25).
- The installer deletes only BetterClipboard's own files, by the list it leaves in the folder (`BetterClipboard.files.txt`) or, for
  copies up to 0.2.15, by the package, the copy's `*.deps.json` and known names; other files go along through updates and stay at
  an uninstall. A folder that holds other files, or a whole drive, is refused before the download (§3.1).
- Installer options: `-Version`, `-Hotkey`, `-NoTakeOverWinV`, `-NoStartup`, `-NoShortcut`, `-NoLaunch`, `-AddToPath`,
  `-NoUpdateCheck`, `-NoErrorReports`, `-Package`, `-InstallDir`, `-AllUsers`, `-UIAccess`/`-NoUIAccess`, `-Uninstall
  [-RemoveData]`, `-KeepWinVReleased`.
- For every user (`-AllUsers`): Program Files with protected rights, the machine Run entry each user can decline, self-elevating
  uninstall (§2.34).
- With UI access (`-UIAccess`): a certificate made for this PC alone signs the program; the process lowers itself to Medium at
  start (§2.63).
- Microsoft Store edition: the same app as MSIX (package version (X+1).Y.Z.0); a welcome with consent before anything is recorded;
  moves another copy's history over and uninstalls it, checked first, all or nothing; shares the data folder; no network but the
  error reports the user allows; a startup task; bclip as its console alias; asks once for a rating after 100 pastes and 14
  days (§2.47, §2.75, §2.86).
- Store updates on Windows 11 24H2 and later: the manifest's `uap17:UpdateWhileInUse` "defer" keeps Windows from closing a
  running copy; the app asks Windows every 10 minutes whether an update waits and restarts into it through a helper outside
  the package once nothing of it shows and keyboard and mouse rested a minute, backing off when a switch does not take (§2.47).
- Chocolatey package `betterclipboard`: embeds the release's .7z per architecture, built and tested in CI, not yet published
  (§3.2).
- Whatever closes BetterClipboard for an install or an update starts it again for every user it ran for, in their session, also
  when the install or update then fails: the new version once it is in place, else the copy that ran (§2.83).
- Scripts BetterClipboard runs itself (an update, the Store edition's uninstall of another copy) run in Windows PowerShell 5.1, or
  in PowerShell 7 (`pwsh`) where that one is missing or does not start; never to get around a policy against scripts (§2.91).

### Reliability
- Windows' request to close (package update or removal, Restart Manager) is answered; every exit ends itself after 15 s; every
  close from Windows or another program ends the app, only the user's close may be refused (§2.82).
- Every UI callback WinUI does not route to its unhandled-exception event runs through a guard that logs and goes on (§2.84).
- Crash recovery: a watcher process restarts the app after a crash or a one-minute freeze (with the panel if it was on screen,
  once per ten minutes), giving up at the fifth within ten minutes with an icon that starts it (§2.85); while error reports are
  kept it reads a frozen UI thread's stack first (a helper through the runtime's own DAC) and keeps a report of each (§2.86).
- A start waits for files another program holds: `settings.json` for 300 s, then it runs on the defaults, never writes over the
  unread file and takes the user's settings over once it can read them; the history for as long as it takes. After 3 s the tray
  icon says what it waits for; a start by hand that fails for good says why in a message box (§2.88).
- While the settings are unread, capture stays paused, no limit deletes, nothing is imported and GitHub is not asked. The user's
  settings take over when readable. Other changes made meanwhile follow them, and language changes restart quietly (§2.88).
- The wait and the defaults after it speak the chosen language, from its copy (`InterfaceLanguageCopy`, kept at every start and
  change); only without a copy do they speak Windows' (§2.88, §2.37).
- A changed setting applies at once, saved or not: one that cannot be written is tried again every 5 s for 5 minutes, then a
  notification says so (at most half-hourly); the next change and the exit try again (§2.90).
- What follows a changed setting runs in steps of their own (`CreateSettingsFollowers`), each on the settings as they are when
  it begins: a slow or failing one neither holds up nor undoes another (§2.90).
- The silent restart after Settings, and after the What's new window, keeps the shortcuts, the tray icon and every copy through the
  switch, and waits until the history has worked off what Settings changed and every change is saved (§2.46, §2.90, §2.96).
- Memory is given back after each use (compacting collections; working-set trim per *Keep the panel in memory*) (§2.45, §2.69).
- Speed: ReadyToRun releases, tab lookups after the summon, slow summons and pastes log their stages (§2.53, §2.52).
- The tray icon re-adds itself after Explorer restarts or adds it late; tray menu: Open clipboard, Settings…, What's new,
  Update to…, Pause capturing, Exit (§2.48, §2.96).
- A notification is taken down before its tray icon goes (an exit, a hand-over, a crash's leftover): Windows 11 keeps a deleted
  icon's notification on screen, orphaned, with newer ones behind it. Each one's showing, click and timeout is logged (§2.48).

### Documentation, README, releases, Store listing
- The docs site (docfx on GitHub Pages): README.md cut into pages plus hand-written guides, llms.txt; English only; built and
  checked by `docs.yml`, which alone passes `-AnalyticsTag`: Google Analytics counts the published site, no local build (§2.51).
- README.md and four translations (Chinese, Russian, Spanish, Hebrew) with the hero GIF, a gallery, the Store badge and a Privacy
  section that lists every source and network use (§3.4, §4).
- Releases: an annotated tag's message is the notes; `release.yml` composes the body, tests, packages zips/.7z/SHA256SUMS,
  publishes, attaches the Chocolatey package and submits the Store packages with their symbols (§3.1, §3.5).
- The Store listing kit (`docs/store-listing.md`) is the source of every listing text and its headline-frame screenshots (§3.5).

## Decided, not built
- Import from Ditto, read-only, in Settings › Integrations (pins, groups, `ClipOrigin.Ditto` with the Windows import's rules)
  (§2.32, `docs/ditto.md`).
- Rich previews for Word, Teams, LibreOffice and web copies in three steps; the owner picks (§2.33, `docs/rich-previews.md`).
- Preserve app-specific formats done right: small semantic formats in both modes and editor markers first, then reading less
  (confirm with the owner first; the picture rule and the switch's future are theirs) (§2.80, `docs/app-formats.md`).
- A PATH folder holding only a `bclip` launcher, so other programs stop loading the app's DLLs from the PATH (§2.9).
- One log written safely by two processes (port BetterTaskManager's `AppendOnlyFile` into `AppLog`) (§2.47, §2.85).
- The Store pipeline signing in through GitHub's OIDC instead of the client secret (§3.5).
- The stashed in-memory AI conversation (`git stash` "AI conversation (CLAUDE.md 2.35)…"): its strings need catalog entries when
  restored.
- README lines for every feature built since the README was last synced: only on the owner's word (§4).

## Known gaps
- On Windows older than 11 24H2 (which ignores the defer), a Store update reaching a copy that Modern Standby keeps suspended
  still ends it as hung ~30 s later, one hang in the Store's report, before the new version starts (§2.82).
- Error reports under *Ask each time*: the notification is the tray balloon (Windows' 5 s, not in the notification center), and a
  report over an hour old at a start gets none; a launch by hand opens waiting reports, which go at 30 days (§2.86).
- A copy that crashes while a notification shows leaves it orphaned (Windows 11 has already dropped the icon): its click only
  takes it away, newer ones wait behind it. The crash watcher's restart waits 10 s before notifying, so a crash loop leaves
  none; a later crash still can (§2.48, §2.86).
- A native crash's report has no stack (its exit code only); a frozen copy with UI access or started elevated cannot be read
  (§2.86).
- A failed update's reason shows only in a notification and the log; the dialog then shows the plain offer again (§2.29).
- A history whose first page's copy is older than its last growth loses the entries on the pages added since when that page is
  damaged; a page that lists the tables, damaged, takes the whole history with it (set aside, §2.89).
- A hand-made Ctrl+V into Explorer's rename box records the copy again (§2.59).
- Windows Terminal, Explorer's address bar and the Settings app keep their caret from MSAA: the panel opens at the mouse (§2.64).
- Paint, Notepad and rich edit boxes take no list of files, so nothing of pictures selected side by side; one picture between texts
  arrives. Several uncompressed 4K pictures without files take seconds each (§2.94).
- A terminal gets paths only of several cards: of one card with several files it takes the first; pasted as text it gets every path. One
  inside an editor (VS Code) is not known as one, nor are mintty, Alacritty and PuTTY (§2.94).
- Claude Code reads large pictures for seconds: a text pasted right behind two of 4K stands before the marks of both (§2.94).
- Texts, pictures and files dropped together on Windows Terminal arrive as the texts alone: it takes that drop itself. Enter brings
  the paths too (§2.94, §2.95).
- Explorer reads every copy, once per open folder and up to a quarter of a second later, and a program that asks for the clipboard
  just then may paste nothing: WPF loses a text beside another card, and Windows Terminal up to 1.18 ends the paste there, often on
  an overloaded PC (§2.54, §2.94).
- Fingers and pens drag cards only onto groups, with the column open; such a drop ends a rename in the app, and the card can keep a
  selection bar until a restart (§2.94, §2.11).
- A card thrown out of the panel within some 70 ms is not taken along, nor the first one after a start within some 150 ms (§2.94).
- Over Start, Search and fields that draw themselves, Windows' "no" shows until the cards are let go; then they are pasted. A card
  thrown into the Run box before "Paste here" stands goes to its end: the box takes that drop itself. Programs that run as
  administrator get neither a drop nor a paste (§2.95).
- On an overloaded PC with many folder windows a card can get lost in a field only the pointer's shape tells of (Notepad's own search
  box): nobody can ask it whether the paste arrived. Such a field also misses a card thrown at it, let go while the mouse goes on:
  the shape has changed by then (§2.95, §2.54).
- A copy of BetterClipboard that runs as administrator starts no drag: WinUI refuses it with 0x80004005 (§2.94).
- "n not shown" also counts the rows a long list has not loaded yet (§2.94).
- With *Leave the keyboard with your app* off an Enter within some 20 ms of a click comes before it, and pastes without that card
  (§2.94).
- DirectWrite breaks a line before the "+" of a shortcut name outside the Delete stored dialog and the What's new window's news
  (§2.43, §2.96).
- Failures of Settings' Allow again, Clear… and Delete everything… show only in the log (§2.12).
- Right after Settings opens, Page Down, End and the arrow keys do not move its page: they do once a control on it has the keyboard,
  the digits always (§2.93).
- Flaky tests: `QuickSuccessiveCopies_AreAllCaptured` (load), a real-DPAPI store test meeting another class's pool clearing,
  `RescanRacingTheWatch_RecordsOnce` (fixed wait); on CI `gh run rerun <id> --failed`, then make the test wait on a condition.
- The README still states some old facts (item limit, "searches instantly", "up to the 100 newest", the current screen as the
  typing one, Settings' old sections): changed only on the owner's word (§4).

## Conventions (must follow)

### The owner's PC and data
- Never disturb the installed app: experiments run with their own `BETTERCLIPBOARD_DATA_DIR`, `--exit` only with that variable
  set, and scripts compare the `BetterClipboard.exe` process ids before and after.
- Never test an update, register a package, run the Store edition's setup or an uninstall flow, add a certificate to the trusted
  roots or install with `-UIAccess` on the owner's PC, unless they ask for exactly that: use a claude-desktops Windows desktop.
- Never print clipboard content, prompts, commands or paths in probes, logs or test output; test data is prefixed `BC-TEST`.
- Clipboard tests use the private window station (`IsolatedClipboardCollection`): the real clipboard pushes items out of the
  user's RAM-only Win+V history for good. Win+R tests use a scratch key (`BETTERCLIPBOARD_RUNMRU_KEY`).
- UI tests: only in a quiet moment (the terminal in front twice, no input for ≥ 3 s), keys only while the test window is in front,
  `SelectionItemPattern` on cards (never Invoke: it pastes), `PasteOnSelect` off, screenshots with `PrintWindow` only.
- Photos for the README and the Store come from claude-desktops desktops with demo data, never the owner's screen.
- Nothing automatic may undo a choice the user made (imports, catch-ups, installer re-runs, seeding, normalization); never cap
  a list of the user's choices silently: unlimited unless they set a limit.
- Push, tag, release, merge and Store submission only on the owner's explicit word, each one; ticking an agreement or pressing
  Submit in Partner Center only when they delegate that action.

### Code
- Documentation is mandatory: XML docs on every member (consequence, not paraphrase), every param/return/exception, why-comments
  on non-obvious bodies; CS1591 is an error. Count doc warnings on a `--no-incremental` build.
- Inside `BetterClipboard.*`, `Windows.X` means `BetterClipboard.Windows.X`: write `using Windows.X;` or `global::Windows.X`.
- P/Invoke: `LibraryImport`, blittable signatures, `GetLastPInvokeError` first; no exception leaves a WndProc or hook callback.
- Glyphs as `\uE8xx` in C# and `&#xE8xx;` in XAML, checked by rendering; sweep new C# files for raw private-use characters (the
  Edit and Write tools can produce them).
- Every queued UI callback uses `TryEnqueueGuarded`; timer ticks and `AppWindow` handlers are `=> UiCallbacks.Run(…)`; backdrop
  overrides catch and report (`CallbackGuardTests` enforce it).
- No shell start (`Process.Start` with UseShellExecute) on the UI thread: run it on the pool; UI-access copies start themselves
  through `QuietProcess.StartThroughShell[Async]`; background starts use `QuietProcess` (no busy pointer, no inherited handles).
- Every exit goes through `ExitAsync` (it stops the crash watcher first); the app's own exit codes stay below 0x80000000; nothing
  may hold the UI thread for a minute; work that would begin during an exit checks `ClosingDown`. What may wait for a drive or a
  file ends within `ExitPatience`, all of it at once: the history stores its last copies at the end of the same 15 s (§2.82).
- A window never refuses a close from Windows or another program (`WindowCloseWatch`, `EndSessionWatch`; the panel's rule is
  `WindowCloseWatch.LetsGo`); test a new window with Task Manager's *End task*: both processes end, no Application Hang event.
- A background start (`--background`, the silent restart) never shows anything; a question goes into `SilentRestartRules`. The one
  exception is the What's new window, once after an update: it asks nothing and takes no keyboard (`WhatsNewRules`).
- `Packaging/StoreUpdateHelper.cs` is never compiled into the app: embedded C# 5 for Windows PowerShell 5.1's `Add-Type`
  (mscorlib and System.dll only, comments on lines of their own, no multi-line string); `StoreUpdateSwitchTests` check both sides.
- A hook's owner stays reachable while its hook is installed (its thread's `MessageHandler`, a static, or a `GCHandle` while
  hooked); what starts a `MessageWindowThread` from the UI thread is made through `CreateOnce` (its wait lets a summon re-enter),
  never with `??=` (`HookOwnerSourceTests`): the panel's input through `FocuslessPanelInput.Shared`, the paste guard through
  `PasteKeyGuard.TryGetShared`.
- `SettingsStore.Update` never throws for the file: a process that ends right after it (the installer's commands) looks at
  `SaveFailure`. A new follower of a setting joins `CreateSettingsFollowers` and uses the settings it is handed, never a copy
  from before an await.
- Never add a member to an enum `settings.json` stores by name: an older version would set the whole file aside; add a refining
  member or a leniently read name. Settings members are additive; an older version drops unknown ones when it saves.
- A new settings member joins a row of `SettingsReset`, or its `Kept` with the reason (`SettingsResetTests` fail until it does).
  Its `Deletes` says when the default can take something from the user, also slowly: the latest copy replaces the formats of the
  one kept. A value the Settings page saves later is a field called `pending…`, and `ForgetWhatWaits` lets go of it (§2.97).
- SQLite's own checks (`quick_check`, `integrity_check`) run on a connection of their own (`Open(pooled: false)`): on one that
  searched before another connection wrote, FTS5 reports damage that is not there.
- What runs after a copy or at every start costs the same however large the history is (`CopyCostTests` count the pages SQLite
  reads; only the footer's hidden rows cost what there is of them). A new step joins that test, a new tab for an app joins
  `ClipStore.AppTabs`; an index of `CountIndexes` is made anew when its definition changes, and no query names one (§2.60).
- A list kept in the store's state changes in one step (`ClipHistoryService.UpdateStateValueAsync`), never read, changed and
  written back later: quick Deletes overlap, and the last one would undo the others (§2.62).
- Store schema changes stay additive (`CREATE … IF NOT EXISTS`, columns after a check); the forget fingerprint, the prompt keys
  and the key derivation are frozen; bump `PathDetector.RulesVersion` with any rule change that turns a verdict. What a start
  only adds or corrects beyond the tables runs through `WhenThereIsRoom`: a full drive must not hold a start up (§2.88).
- A title's place is empty in the store while it follows Settings; places an older version wrote are told apart once, at a start
  that knows the user's settings (`ClipStore.SortTitlePlaces`) (§2.73).
- A new table or column of the store joins the repair (`ClipStore.Salvage`: `Run`'s list, the columns come by themselves); never
  open the database outside `ClipStore.Open`, which waits while a repaired file takes its place and never creates the file
  (`InitializeSchema` does); never repair inside an exception filter (the failed statement's connection is still open).
- Whoever acts because "nothing was chosen yet", or on a setting in a way nobody can take back (deletes, imports, asks the
  network), asks `SettingsStore.HasUnreadFile` first; a new integration starts in `AppController.StartIntegrations`; small files
  that must survive go through `AtomicFile`; a limit that deletes joins `PendingLimits` (`Tighter` and `KeepOutOf` included).
- Folders are watched with `FolderWatch`, never a bare `FileSystemWatcher`: Windows ends a watch without a word when its folder
  goes. It looks after itself. An exception that leaves a watch's or timer's callback ends the process.
- A file that is not dealt with yet holds back the mark up to which everything is known (`FileLedger`): place the hold before
  anything else knows of the file, release it only once the file is stored or left out on purpose (§2.10, §2.22).
- A mark that says "read this again" is taken away before the reading, never after it, and comes back when the history refuses
  (`HistoryRest`); no failure to store may end a watch, a reader or a timer (§2.41, §2.21).
- The folder watches, their files' turns and the ledger use no lock, and must not get one: one immutable state replaced by
  compare-and-swap, or one run at a time (`CoalescedWork`). Never wait for a drive under a lock, on the UI thread or in an exit.
- One place alone tells the history of a followed document, in the order in which things happened (the tab watcher's looks): a
  rename beside a text on its way leaves two cards. Whoever switches such a watch off waits for the look in hand (`StopAsync`).
- Another program's file is opened with every sharing mode, read and closed before anything else happens (storing it can take
  long): Windows refuses to rename a file over one that anybody has open, whatever the reader shares (§2.21, §2.10).
- Clipboard writes go through `ClipboardMonitor.WriteAsync`; nothing goes between a paste's Enter and its Ctrl+V, or between the
  shortcut and the panel (later work queues after them).
- What only passes through the clipboard within one paste is promised (`OfferAsync`), which shows when the target has read it (in a
  terminal the last payload too, before it is written to stay); how long to wait is `PasteTakeRule`'s and `TargetHabits`' alone. Such a
  paste holds the turn (`TakePasteTurnAsync`), its later Ctrl+V go through `PasteSeries`, and bitmaps become files only through
  `PictureGate`.
- A live check of pastes runs with folders open in Explorer, which opens the clipboard after every change of it. That a Ctrl+V pasted
  nothing is `EditBox`'s to say, and of plain edit boxes only: others paste later or ask again, and would get the text twice.
- `ChosenCard.IsFile` says whether a card goes as a file, for the paste and the drag alike. Cards that are stored or used one after
  the other go in the order of `CardOrder.OldestFirst`.
- A modifier BetterClipboard injects stays down until the window took the key, with the user's keys held back meanwhile; never
  judge another thread's key state (ping its window with `WM_NULL`); decide UIPI before injecting. A modifier is let go of by its side
  (`KeyboardInput.Modifiers`): a key-up of plain Shift, Ctrl or Alt leaves the right key down.
- A new network request needs the owner's word, a Settings switch, an installer option and the README's Privacy paragraph first;
  everyday network failures log at Info.
- Every third party is credited in `ThirdPartyCatalog` and `THIRD-PARTY-NOTICES.md`; a new integration's entry is added by hand.
- Shipped assemblies keep one Product/Version from `Directory.Build.props`; a new one joins `$ownFiles` and the symbol lists in
  both packaging scripts; PDBs are portable with `/_/` paths and checked by `symbols.ps1`.
- The Store edition never writes Windows settings through the registry (a private hive): it uses the startup task or opens
  Windows' Settings page; it records nothing before the welcome's Start; edition-only cards are removed, not collapsed.

### WinUI and the panel
- The panel is concealed, never hidden: every way out is `PutAway` then `FinishPuttingAway`; "is it up" is `IsOpen`; never
  `Items.Clear()` (patch with `ApplyEntries`/`ReplaceItems`); lists get an empty `TransitionCollection`.
- A WinUI window's constructor runs what is queued at high priority (the shortcut, a close request, the panel's keys): the panel
  comes only from `TryGetPanel`, which keeps a request made meanwhile and never builds a second one (`WindowBuild`,
  `WindowBuildSourceTests`); any other window such work could ask for goes through a `WindowBuild` too.
- A popup of the panel counts in `openPopups` from its opening to its close and must be closable by `ConcealIfUserLeft`; keys
  typed into popups pass `Root_PreviewKeyDown` and must be skipped there.
- The panel may run without the keyboard: a new key goes into `HandleKeyWithoutFocus` and `Root_PreviewKeyDown` (and
  `FocuslessKeyRules`); a control the user types into lives in a popup or calls `TakeKeyboard(reason)`; "in front" is
  `IsInFront`; a key that starts a program awaits `TakeKeyboardBeforeLaunchAsync`.
- A pinned panel stays open: uses end with `Dismiss`/`PutAwayForPaste`, only the user's close calls `CloseByUser`, the paste target
  is `PasteTargetWindow`; a new hideable header button joins `PanelButton` and the Settings card.
- A pointer event is not proof the mouse moved: compare `ScreenPointer.Cursor()` with a recorded spot; hovering never scrolls.
- Nothing goes over Start or the shell's surfaces: stand beside them or close them like Esc; check `IsTopmost` after asking for it.
- Every element of the card template binds its visibility to the card's `Look` (`CardLayout`'s rules, `CardLook`'s XAML values) and
  has a `CardPanel.Role`, by which `CardPanel` places it (`CardGeometry`'s arithmetic). A new one needs a `CardPart` with a group,
  a label (`CardPartLabels`), an example that shows it (`CardSamples`) and its twin in `SampleCard.xaml`; `CardLayoutTests` and
  `CardPartsTests` fail until all are there. Names of parts, places and sides are stored: never rename.
- `SetCardSelection` alone changes the selected cards; `ItemsList.SelectedItem` is the current card. What acts on cards takes them
  from `CardsFor(item)` or `SelectedCards` and ends with `ClearCardSelection` when they were used; a key of the selection goes into
  `CardSelectionKeys`, which both key handlers ask. Its mark is `CardPanel`'s own, outside its size (`CardSelectionSourceTests`).
- A click asks `KeysOfClick()`, never `IsKeyDown`: a busy panel handles it after the key was let go, and the Ctrl of a paste is not
  the user's (`KeysAt` asks the paste's guard first).
- A key the hook took waits for the clicks made before it (`KeyAfterClick`): whatever deals with the end of a press sets
  `clickDoneAt`. WinUI makes no click when the list changes under a press; `FinishLostClick` does.
- What a click begins and keys go on with calls `TakeKeysAgain`, the click that ends it `LeaveKeysAgain`: a pinned panel has left its
  keys to the app. A thread that was joined to another's input calls `KeyboardInput.ForgetMissedReleases` afterwards.
- Cards are dragged by the panel's own drag (`ClipboardFlyout.DragOut.cs`): the list's is for fingers and pens, `DoDragDrop` never
  ends in a WinUI process. `DragStarting` is answered without a deferral, for a drag that hangs stops every program's drags. What
  would take the panel away or act on a key asks `IsCarryingCards` first (`CardDragSourceTests`).
- A drag hears of the mouse through the window its press was made on, and the window of a closed popup goes with the garbage
  collector: a press through a peek holds the popup to the end of the drag (`CardPress.Through`).
- Nothing of the panel takes a drop from the mouse: Windows would put the panel in front and end the app's rename. A place says what
  a drop would do and notices the release (`LeaveGroupIconAsync`).
- Only `StandAside` makes the panel see-through, and every way it is put away, summoned, brought forward or done with a drag calls
  `ComeBack` (`DropPasteSourceTests`): a panel left invisible looks like an app that no longer opens.
- The "Paste here" window (`DropSign`) catches the mouse: it is hidden before anybody asks what is under the pointer, and before a
  click. It takes no drop, or Windows would put it in front and end a rename; and it speaks through `CoreDragDropManager`, for beside
  an `IDropTarget` a WinRT drag says only "Copy".
- What takes a paste but no drop is a rule of `DropPlaces`, read from real windows with `tools/probes/drop_paste_lab`; one too few is
  Windows' "no", one too many stands between the user and a program that knows better.
- A click BetterClipboard makes goes through `PointerClick.At`: it asks `IsAt`, goes where `Aim` says, and carries its place in the
  press itself. A move sent before the press, even in the same `SendInput`, is lost to the next move of the user's hand.
- Where cards were let go tells `MouseTrail`, not the panel's looks: its thread is busy right after a drag has begun. The pointer's
  shape proves nothing before the mouse has really moved: move it first, then look, whatever it shows (`Nudge`).
- Between that click and the Ctrl+V stands `FieldKeyboard`: a program that draws its fields hears of a click later than of a key.
- Windows that XAML draws are asked for their fields through UI Automation, on the pool and never waited for by the panel's thread. A
  browser or a terminal is never asked, not even once: it turns on accessibility for all its text, and the window thread of a Windows
  Terminal then does several times the work until its tab is closed (`DrawnFields`, `DropPlaces.DrawsItsFields`).
- A card is held (`HoldCard`) only where the user came to it, with the mouse or the arrow keys, never by a load or a summon, and one
  at a time; what comes with it may move nothing that shows at rest.
- The panel's search box is never collapsed, it holds WinUI's focus: closed it is invisible and lets clicks through
  (`LayOutSearchBox`). What must be seen in it calls `OpenSearchBox`; what nothing but the bar says goes through `ShowInBar`.
- A new look setting joins an area of `PanelAreas` (Take, Same) and changes through `SettingsViewModel.ChangeLook`: that gives it
  Reset, Undo and a control that stays in place (`SettingsWindow.KeepInPlace`: to the side menu its scroll is the user's, and the
  menu gets the card's new height, by which another width of the window finds the place again).
- Settings' search and side menu read the page itself (`SettingsPage`'s children): a new section title needs its icon
  (`SettingsSection.Glyph`), a card that warns of something binds `Mark` and `MarkText` (`SettingsPageSourceTests`).
- Whatever stands in `SettingsCard`'s template is made some fifty times at every opening of Settings: what few cards need is deferred
  (`x:DeferLoadStrategy="Lazy"`) and made by the first `GetTemplateChild` that asks for it.
- What costs much and stands far down the Settings page is a `LateContent`: its template is made after the window's first frames, in
  the order of `SettingsWindow.LateLooks.cs`' list. Whoever needs a place or a text of the page calls `MakeAllLooks` first
  (`LateLooksSourceTests`). `x:Load` is no way to do it in a `Window`: `FindName` never makes the part there.
- What takes the Settings page to a place goes through `GoTo`, and a new width of the page starts with `BeginNewWidth`: the scroller
  reports every move without its cause, and only the user's and the search's may move the menu's mark (`SettingsPageMoves`).
- x:Bind on a `Window` starts at its first activation (call `Bindings?.Initialize()` for a window shown without one); no x:Bind on
  a `Run` in a `DataTemplate`; no function as the argument of another in x:Bind (WMC9999: the real error is in the App project's
  `obj/…/output.json`); popup colors come from App.xaml styles, never `Application.Current.Resources` in code.
- A list row cuts off what it draws outside its round corners, and its template holds nothing but its presenter. What stands beside
  the cards is a layer in the list's header (`CardBoxes`), which scrolls with them: placed by transforms in `LayoutUpdated`, where
  asking for a layout each time ends in a layout cycle. Only `ApplyBoxRoom` changes the list's left padding (§2.94).
- Where a row stands is `CardBoxes.PlaceInList`, added up from the layout. `TransformToVisual` goes by way of the scroller, which
  Windows moves on a thread of its own: between two rows of one list it mixes two moments while the wheel turns (§2.94).
- WinUI rounds each length to whole pixels by itself, margins included. What has to end where a card does is read off the border WinUI
  fills the row with (`CardBoxes.FillOf`, `CardTintReach`), not worked out from DIPs (§2.94).
- A window's theme and language are set on its outermost element: Mica takes its theme from that one alone, and words in the other
  theme cannot be read on it (`TitleBarThemeSourceTests`).
- A window that comes up by itself is drawn cloaked and revealed whole (`WhatsNewWindow.DrawUnseenAsync`), and is never kept that way:
  Windows gives a cloaked window a button on the taskbar (§2.96).
- Sizes that follow a window's width are set in `MeasureOverride`, before anything is measured with it (`WhatsNewView.ApplyWidth`): in
  `SizeChanged` WinUI has laid the page out with the old ones, squeezed to ten times its length, and `UpdateLayout` does nothing there.
- A `ScrollViewer` that glides (an animated `ChangeView`) is given a new goal, never put elsewhere at once: WinUI adds what is left of
  the glide to the new place, and the page ends at its bottom (`SettingsPageMoves.IsGliding`).
- A contrast theme draws whatever is half transparent as opaque, and a box behind every text and glyph: what a picture is made of
  opts out (`SceneStage.AsDrawn`).
- How much a scene of the What's new window shows depends on the window's width: its camera goes by itself where the pointer clicks
  or drags something (`SceneMotion.Look`), so keyframes are written for what the scene is about. A scene's `still` is a moment at rest
  in every size (§2.96).
- WinUI brings pictures onto the screen some frames after they enter the window, decoded ones too. What takes another one's place in
  the What's new window (a picture, a version, a language) first waits in it as good as invisible until it is drawn (`UnseenDrawing`);
  what is moved from there within one turn of the dispatcher stays drawn (§2.96).
- What stands still there is drawn pixel for pixel, decoded to the size it is drawn in and begun on a whole pixel (`DrawnSize`,
  `SceneStage.Settled`): a second scaling by a hundredth softens every letter. A clip's layers are made for one grid
  (`WhatsNewPicture.PlaceOn`, `PictureSampler`), never scaled or moved each by itself (§2.96).
- The rows of Settings' menu and of the What's new list are App.xaml's `MenuRowStyle` and `MenuSubRowStyle`: a change shows in both.
- A `TextHighlighter` needs its `Foreground` too: the dark theme's own is black. In high contrast the accent brush is the window's
  color, and so is a subtle ground: what points at something takes `PlaceMarkBrush`, and a ground under the mouse the edge of
  `MenuRowHoverEdgeBrush` (`ExamplesInHighContrastTests`). `TabFocusNavigation="Once"` stands on every list down to the rows.
- A `BitmapImage` keeps the file it was given for as long as it lives: never give it an unpacked one. A `SoftwareBitmapSource`
  keeps the bitmap and draws from it again when the picture comes back into the window: never dispose it
  (`KeptBitmapSourceTests`, §2.96).
- A closing window removes every handler on itself and its timers (`SettingsWindow.OnClosed`); no title-bar extension on a window
  that opens and closes often; `BitmapImage` to its `Image` before its source; no spell checker in search/shortcut/name boxes.
- A `ContentDialog` cuts off what does not fit it, and gives the keyboard to the first control of its content before or after
  `Opened`: a long list stands in a `DialogLinesPanel`, and a dialog that can delete keeps the keyboard on Cancel through
  `GettingFocus` (§2.97).
- WinUI shows a scroll bar only under the mouse: a list cut between two rows looks complete. The panel's `ListEnds` says where the
  middle of each row's words is, and a list that scrolls ends there (§2.97).
- An animation's end (`CompositionScopedBatch.Completed`) can come after its window's close, at an exit even after WinUI's own:
  whoever waits for it asks first whether the window is gone (`ScenePlayer.GiveUp`, §2.96). So can a picture made on the thread pool:
  it takes the window's token along, also for a page the window has given up before (`ScenePictures`).
- A WinUI template copied into App.xaml (`SearchBoxTextBoxStyle`) is diffed against the new `generic.xaml` after a WinUI upgrade;
  re-run `callback_exception_lab` and `dpi_move_lab` after a Windows App SDK upgrade.
- Windows reads fonts once per process: name fonts through `IsFontDrawable`; WinUI ends the app when its last window closes.

### Localization and the README
- Every UI text goes through `UiText` keyed by its English text with an `en.json` row and its description (`catalog.py add -d …`,
  `add-plural` for counts): whole phrases with a place for every value, `UiText.Plural`; stored words are translated where shown.
- What the code puts together: a list with the catalog's `", "`, a line of pieces with `JoinLine`, whole sentences with
  `JoinSentences` (a typed space is a hole in Chinese), a piece cut out of a shown text with `Piece`, a picture's size with
  `PixelSize` (its two numbers change places in Hebrew). A separator in front of a text that goes on with another element's line
  is an element of its own, or the text gets `TextReadingOrder="UseFlowDirection"`: a Hebrew word takes it to the far end.
- Every window names its language (`AppController.ApplyTextLanguage(Root)`), and so does every `Popup` and `ContentDialog` made in
  code (`Language = Root.Language`); the panel's teaching tips open through `OpenTip`. WinUI picks the font of Chinese by it alone.
- The What's new window can speak another language than the interface: every text of it is asked for with a language
  (`UiText.Translate(…, language)`), its markup holds none, and each page names its own (`WhatsNewLanguageTests`, §2.96).
- A new string gets its Chinese, Russian, Spanish and Hebrew too; update failures are `UpdateMessages` constants; before a release
  run the check for text that bypasses the catalogs (`docs/localization.md`).
- Logs and `bclip` stay English; never pass `UiText` output to `AppLog`.
- A reason BetterClipboard words itself and that can end a start joins `HistorySafetyText.StartFailureTemplates`: the box of a
  failed start shows it in the interface language, and a Windows error in Windows' words (§2.88).
- The owner decides when a feature reaches the README: name the would-be lines in the reply, write them only when asked; a README
  change goes into its four translations in the same commit and passes `tools/readme/check-translations.py`.
- Keep README anchors other files and released notes link (`#privacy`, `#use`, `#updates`, …); a section that leaves the README
  becomes a docs-site guide of the same name; `docs/website-src/build.ps1 -Strict` must pass.

### Tests
- Wait on conditions, never a fixed delay followed by "not yet"/"at least N"; busy-wait gaps on a `Stopwatch`; xunit's order
  follows the assembly's path, so a test that fails in one folder may only have met another order.
- Real-hook tests are opt-in outside CI; a registry watch test owns its parent key; file-based probes need `--no-cache` after
  their referenced project changed; mutation checks restore with `cp`/`touch`, never `mv` of an older copy.
- Theory rows that need a comment go into a `TheoryData` property: the documentation hook climbs only over lines ending in `]`;
  run its `find_gaps` yourself on work done in a scratchpad worktree (the hook skips it).
- A test that reads sources reads them with `ReplaceLineEndings("\n")`: GitHub's Windows runner checks out CRLF.

### Installer, PowerShell, Windows
- `install.ps1 -Update -Package -PackageSha256 -InstallDir -ResultPath -LogPath` and the portable helper's switches are contracts
  with every released app: never rename, remove or make mandatory; `test-update.ps1` guards them.
- No validation attributes in `install.ps1`'s param block (`irm | iex` breaks); every parameter of a mode belongs to its
  parameter set.
- Never `New-Item -Force` on a registry key that may exist (it wipes the key); HKLM writes through the 64-bit view.
- The installer deletes a program folder only through `Remove-ProgramFolder`; `test-install-folder.ps1` takes the functions out of
  the script by name, so a renamed one fails there.
- A new kind of file in the package, or a new folder, joins `$OwnFilePattern` and `$OwnFolderPattern` of `install.ps1`: a copy without
  the list of its files (an extracted zip) would keep it as somebody else's. Run `test-update.ps1` on a package before the push.
- What `install.ps1` does between closing BetterClipboard and the new folder being in place belongs into `Switch-ToNewVersion`'s try
  block. Folders are made with `[IO.Directory]::CreateDirectory`: Windows PowerShell 5.1's `New-Item` refuses a drive's root.
- The installer writes shortcuts with `Save-Shortcut` and reads them with `Get-ShortcutTarget`, never with `WScript.Shell`: that one
  refuses names in another alphabet and turns Łukasz into Lukasz. Files that hold paths are read with `-Encoding UTF8`: PowerShell 7
  writes them without a mark. A shortcut or a start that fails warns and never ends an install or update that worked.
- A Windows PowerShell started from PowerShell 7 or bash gets no `PSModulePath`; workflow scripts end every path with `exit`;
  `gh release` gets `--repo`; never pipe a script into `Select-Object -First`; `Start-Process -Wait` waits for the whole tree.
- A process counts as running only while it has a thread; a script counting copies leaves the crash watcher (`--watch-crashes`)
  out.
- `git config` inside a worktree changes the shared repository: use `git -c …` per command; repository files are LF (write with
  bytes or `newline=''`); check line endings with `git ls-files --eol`.

### Releases and the Store
- Notes drafts live in commit messages after a line starting "RELEASE NOTES (draft for the annotated tag vX.Y.Z"; the newest wins;
  the tag is annotated with them; a new draft updates its translations' stamps (`release_notes.py check`/`stamp`).
- Notes follow the earlier releases' shape (title line, install command, bold lead-ins, the fixes, the downloads table), nothing
  about older versions, wrapped at 117 columns; the Store's "What's new" stays ≤ 1,500 characters.
- The fixes stand in groups by area, `**Fixed: <area>**` right above its bullets, each bullet saying in a line or two what works
  now. No bullet goes under another: the Store's text counts a paragraph's own bullets ("Fixed: <area>: 6 fixes.").
- A release brings its What's new content: words, translations, pictures, its day (`docs/whats-new.md`). `release_notes.py check` and
  the release job refuse a version without it. About four versions stay: their pictures are in every download, and twice in the
  Chocolatey package, which may have 150 MB at most (§2.96).
- A version with its day has its What's new pictures in every language, each as what that language changes in the English one
  (`<name>.<language>.over.png`); before that day a language has all of them or none. An English picture made anew needs every
  language's again, from its photos: `make_pictures.py` and a test name them. A recipe clicks a control by its English words
  (`clickon`), never a place that words can move, and the script says when a clip's pointer misses its button (§2.96).
- A release PR merges with a merge commit (`--match-head-commit` with the full sha, from outside the repo), never a squash; while
  a release PR is open, every change goes to its branch.
- CI publishes x64 only: reproduce second-architecture faults with `package.ps1 -Stage Publish` for both before a release.
- The Store package version is computed (`(X+1).Y.Z.0`), never set by hand; the listing changes through the kit and one import,
  checked by export + `--check`; the Additional Testing Information page is pasted by hand; no tag or submit while a manual
  submission is pending; never edit an API-made submission before it is committed.
- Chocolatey's first push is a package-only fix or a new stable tag, never the old `.nupkg` attached to an early release page.
- Code signing is paused (`SIGNPATH_PAUSED`); the wiring stays so signing can resume (`docs/code-signing.md`).

### Desktops and QA
- GUI and Windows QA run in claude-desktops desktops (skill `claude-desktops`); delete them afterwards and check that the worker's
  gateway survived the delete.
- In a desktop: start helpers with `launch` through `cmd /c … > log`, never `Start-Process -RedirectStandardOutput` from
  `run_command`; write files into existing folders; give drags a dozen points; MCP calls are seconds apart, so time-sensitive
  checks run as a script inside the desktop.
