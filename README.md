<div align="center">

# <img src="src/BetterClipboard.App/Assets/AppIcon.png" width="40" height="40" align="top" alt="BetterClipboard icon"> BetterClipboard

[![CI](https://github.com/Nucs/BetterClipboard/actions/workflows/ci.yml/badge.svg)](https://github.com/Nucs/BetterClipboard/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Nucs/BetterClipboard?sort=semver)](https://github.com/Nucs/BetterClipboard/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Docs](https://img.shields.io/badge/docs-nucs.github.io-6366F1)](https://nucs.github.io/BetterClipboard/)

**ENG** / [简体中文](docs/translations/README.zh-CN.md) / [Русский](docs/translations/README.ru.md) / [Español](docs/translations/README.es.md) / [עברית](docs/translations/README.he.md)

**The Win+V clipboard history Windows should have shipped.** Same shortcut, same panel by your cursor —
but it remembers everything, survives restarts, searches instantly, and keeps it all encrypted on your PC.

[Install](#install) · [Features](#features) · [Use](#use) · [Docs](https://nucs.github.io/BetterClipboard/) · [Releases](https://github.com/Nucs/BetterClipboard/releases/latest)

</div>

<p align="center">
  <img src="docs/images/hero.gif" width="760" alt="The BetterClipboard panel, opened with Win+V, widening until every tab shows and narrowing again. Left: the groups column. Top: the header's buttons, the search box with its Aa, W and .* toggles, and the tabs: All, Pinned, Text, Images, Links, Files, ShareX, Snipping, Notepad++, Run, Pwsh, Cmd, Claude, Codex and Everything. Cards: two pinned items, a Snipping Tool screenshot, a text and a link copied in Google Chrome.">
</p>

## Features

- <a id="taking-over-winv"></a><a id="choosing-shortcuts"></a>**Takes over <kbd>Win</kbd>+<kbd>V</kbd>.** The same
  shortcut opens the panel at once, by your text cursor. Add more shortcuts, any key or combination, or leave Win+V
  to Windows and pick your own
  ([Taking over Win+V](https://nucs.github.io/BetterClipboard/docs/taking-over-winv.html)).
- **Remembers everything, also after a restart.** 10,000 items of up to 64 MB each by default, all adjustable. Win+V
  keeps 25 items of up to 4 MB, and a restart wipes all but its pins.
- **Every kind of copy,** with the app and the time on each card. A copy you make again moves to the top instead of
  adding a duplicate ([Tabs](#tabs)):
  - **Text, links and colors**, rich text and HTML.
  - <a id="text-previews"></a>**Long texts** in full: rest the mouse on one to read it, or press <kbd>F3</kbd> for a
    viewer that draws Markdown and colors code
    ([Text previews](https://nucs.github.io/BetterClipboard/docs/text-previews.html)).
  - <a id="pictures-and-their-files"></a>**Images** with a full-size peek and a zoom viewer. A screenshot keeps its
    file, to paste as a file or to open its folder
    ([Pictures and their files](https://nucs.github.io/BetterClipboard/docs/pictures-and-their-files.html)).
  - **Files** copied in Explorer, and **paths** copied as text.
  - **Windows' own history**, its pins included, imported at each start. What you delete here is not imported again.
  - **Tabs for other apps,** each with its own switch. BetterClipboard only reads their sources, and the tab of an app
    you don't have stays hidden ([Tabs for other apps](#tabs-for-other-apps)):
    - **ShareX** and **Snipping:** every screenshot they save, the moment it is saved.
    - **Notepad++:** its unsaved "new" tabs, kept up to date as you edit them, and every file you open in it.
    - **Run:** every <kbd>Win</kbd>+<kbd>R</kbd> command, also after Windows' list of 26 forgets it.
    - **Pwsh** and **Cmd:** PowerShell's whole history, and the commands typed in your Command Prompt windows, kept
      after a window closes.
    - **Claude** and **Codex:** every prompt you send to Claude Code and Codex, kept for good.
    - **Everything:** the files you open from [Everything](https://www.voidtools.com/), to paste as a file or a path.
- **Instant search** in any language, with VS Code's toggles: match case, whole word and regular expression. Win+V
  has no search.
- **Made for the keyboard.** <kbd>Enter</kbd> pastes into the app you came from, <kbd>Shift</kbd>+<kbd>Enter</kbd>
  pastes plain text, and the arrow keys walk the items, the tabs and your groups ([Use](#use)).
- **Paste one item after another.** Pin the panel and it stays open: each item you click goes into the app you were
  last in ([Use](#use)).
- **A panel that fits you.** Move it, resize it, show 1 to 40 lines of each text, reorder or hide its tabs and its
  buttons; it opens in the tab you used last ([Tabs](#tabs)).
- <a id="groups"></a>**Pins and groups.** Pin what you reuse, and gather things in groups with your own icons. Pinned
  and grouped items outlive every limit ([Groups](https://nucs.github.io/BetterClipboard/docs/groups.html)).
- <a id="how-it-works"></a>**Light on memory.** After each use it frees the memory it no longer needs and keeps just
  what the next Win+V needs ready ([How it works](https://nucs.github.io/BetterClipboard/docs/how-it-works.html)).
- **Rapid copies.** BetterClipboard reads changes as they arrive. If a burst overwrites a copy before Windows lets
  the app read it, BetterClipboard keeps the latest eligible copy and counts the superseded changes
  ([How it works](https://nucs.github.io/BetterClipboard/docs/how-it-works.html)).
- **Private.** No telemetry and no account; the only request it makes by itself is a daily update check, which a
  switch turns off. The history is encrypted at rest, copies that apps mark as private and 46 password managers stay
  out, and *Forget forever* keeps a secret out for good ([Privacy](#privacy)).
- **A command line, `bclip`,** for scripts and AI agents: list, search, grep and read your history, or wait for your
  next copy, with JSON output ([Command line](#command-line-for-scripts-and-ai-agents)).
- **One line to install**, per user and without admin rights, or for every user of a PC ([Install](#install)).
- **Updates when you approve them.** The update button lights up when a release is out, and nothing is installed
  until you say so ([Updates](#updates)).
- **In your language:** English, 简体中文, Русский, Español and עברית, in every download. The first start asks which.
- **Settings you can search**, typos included, for everything from the theme to where the panel opens ([Use](#use)).

<table>
<tr>
<td width="33%" align="center"><img src="docs/images/gallery/regex-search.png" alt="The panel searching with a regular expression: the .* toggle on, and the items that match."><br><sub><b>Search,</b> regular expressions included</sub></td>
<td width="34%" align="center"><img src="docs/images/gallery/group-view.png" alt="The panel showing one group, NumSharp, with the groups column open on the left."><br><sub><b>Groups</b> for what you reuse</sub></td>
<td width="33%" align="center"><img src="docs/images/gallery/claude-tab.png" alt="The Claude tab: prompts sent to Claude Code, newest first, with their project and when they were sent."><br><sub><b>Your prompts</b> to Claude Code and Codex</sub></td>
</tr>
</table>
<table>
<tr>
<td width="50%" align="center"><img src="docs/images/gallery/text-viewer.png" alt="The text viewer showing a Markdown note: headings, lists and code drawn in color."><br><sub><b>The text viewer:</b> Markdown drawn, code in color</sub></td>
<td width="50%" align="center"><img src="docs/images/gallery/image-viewer.png" alt="The image viewer showing a screenshot zoomed in, with its file's name, format, size and folder above it."><br><sub><b>The image viewer,</b> with the picture's file</sub></td>
</tr>
</table>

## Install

<a id="for-every-user-of-a-pc"></a>Windows 10 (2004 or newer) or 11, x64 or ARM64.

- **PowerShell**, no admin rights. It takes over Win+V, so Explorer restarts once:

  ```powershell
  irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
  ```

- **Microsoft Store**, signed by Microsoft and updated by the Store:
  <a href="https://apps.microsoft.com/detail/9PHL574X9BF9"><img src="https://get.microsoft.com/images/en-us%20dark.svg" width="160" alt="Download from the Microsoft Store" align="absmiddle"></a>
  or `winget install 9PHL574X9BF9 --source msstore`
- **Portable**: extract the zip from the [latest release](https://github.com/Nucs/BetterClipboard/releases/latest)
  anywhere and run `BetterClipboard.exe`.

<details>
<summary><b>Advanced install</b></summary>

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1))) -NoTakeOverWinV
```

| Option | Effect |
|---|---|
| `-NoTakeOverWinV` | Leave Win+V to Windows; BetterClipboard opens with `-Hotkey`'s shortcuts, else <kbd>Win</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd> |
| `-Hotkey A, B, …` | Your own shortcuts, replacing the ones set before (Win+V stays first unless `-NoTakeOverWinV`) |
| `-TakeOverWinV` | Take Win+V again on an update whose shortcuts dropped it (the default for a new install) |
| `-AllUsers` | Install for every user of the PC, in PowerShell as administrator (with `-Uninstall`: remove that copy) |
| `-UIAccess` / `-NoUIAccess` | Program Files, and the panel opens above Start and Search (as administrator) / take that away again |
| `-AddToPath` | Put `bclip` on your PATH (it answers once *Command line (bclip)* is on in Settings) |
| `-NoUpdateCheck` | No daily update check (*Settings › Updates* turns it on later) |
| `-NoErrorReports` | No error reports, and no question about them (*Settings › Privacy* changes it later) |
| `-NoStartup` / `-NoShortcut` / `-NoLaunch` | No start with Windows / no Start menu shortcut / don't start it now |
| `-Version X.Y.Z` | A release other than the latest |
| `-Package <zip>` / `-PackageSha256 <hash>` | Install a release zip from disk (offline) / the SHA-256 that zip must have |
| `-InstallDir <path>` | Another folder (a copy installed elsewhere moves there) |
| `-Repository <owner/name>` | Install from a fork |
| `-Uninstall` | Remove it; Win+V and the other shortcuts it took from Explorer go back to Windows |
| `-RemoveData` / `-KeepWinVReleased` | With `-Uninstall`: delete the history too / don't give Win+V back to Explorer |

`-Update`, `-ResultPath`, `-LogPath` and `-KeepProcessId` are for the app's own update button and the Microsoft Store
edition. Releases are not code-signed: if SmartScreen stops a download, choose *More info › Run anyway*.

</details>

Intune, RMM tools, Chocolatey and every other way:
[the docs site](https://nucs.github.io/BetterClipboard/docs/ways-to-install.html).

### Microsoft Store edition

<a href="https://apps.microsoft.com/detail/9PHL574X9BF9"><img src="https://get.microsoft.com/images/en-us%20dark.svg" width="160" alt="Download from the Microsoft Store"></a>

Signed by Microsoft and updated by the Store. It asks before it records anything, answers Win+V while it runs without
changing a Windows setting, and shares your history with every other kind of install.

## Updates

**New versions arrive when you say so.** The update button in the panel lights up when a release is out. *Update and
restart* downloads it from GitHub, checks it against the release's checksums and installs it, your history untouched.
Nothing is ever installed without your click.

The check runs once a day, sends only the app's version, and turns off in *Settings › Updates*. The Store edition is
updated by the Store.

<p align="center">
  <img src="docs/images/update.png" width="640" alt="The update dialog, open under the highlighted update button in the panel's header. It says that BetterClipboard 0.2.5 is available and which version you have, with the buttons Update and restart and Later, and the link Skip this version. Below them: What is new, a View on GitHub link, and the release notes with a command, text, a link and a list.">
</p>

## Use

Press <kbd>Win</kbd>+<kbd>V</kbd>: the panel opens by your text cursor on your newest copy. Type to
search, <kbd>Enter</kbd> pastes into the app you came from, <kbd>Esc</kbd> closes. The pin in its header keeps it
open, to paste one item after another.

| Key | Action |
|---|---|
| <kbd>↑</kbd> <kbd>↓</kbd> · <kbd>←</kbd> <kbd>→</kbd> | Items · tabs |
| <kbd>Enter</kbd> · <kbd>Shift</kbd>+<kbd>Enter</kbd> | Paste · paste as plain text |
| <kbd>Ctrl</kbd>+<kbd>P</kbd> · <kbd>Del</kbd> | Pin · delete |
| <kbd>F2</kbd> · <kbd>F3</kbd> | Edit · view in full |
| <kbd>Ctrl</kbd>+<kbd>G</kbd> | Groups |

<details>
<summary><b>Every key</b></summary>

| Key | Action |
|---|---|
| *type* | Search; <kbd>Alt</kbd>+<kbd>C</kbd> / <kbd>W</kbd> / <kbd>E</kbd> / <kbd>F</kbd> toggle match case, whole word, regular expression, FUZZ |
| <kbd>↑</kbd> on the top item | Step into the groups column |
| <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd> | Paste the n-th item |
| <kbd>Ctrl</kbd>+<kbd>Enter</kbd> | Run a Win+R command again (<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Enter</kbd>: as administrator) |
| <kbd>Ctrl</kbd>+<kbd>T</kbd> | Give the item a title |
| <kbd>Menu</kbd> or right-click | The item's menu; on a tab, the tab's (move, hide) |
| Drag empty space / an edge | Move / resize the panel |
| Rest the mouse on a picture or a long text | Peek at all of it |

</details>

<details>
<summary><b>Settings</b></summary>

From the tray icon; <kbd>Ctrl</kbd>+<kbd>F</kbd> searches them, typos included.

- **Shortcut:** the keys that open the panel
  ([Choosing shortcuts](https://nucs.github.io/BetterClipboard/docs/choosing-shortcuts.html)).
- **Panel:** where it opens, leaving the keyboard with your app, pinned items first, *Always open in All*, card
  titles, lines per card, peeks on hover, header buttons, theme and transparency.
- **Pasting** and **Capture:** paste after choosing, pausing, and what to record.
- **History:** how many items, how old, how large, and the size budget.
- **Privacy:** ignored apps, *Forgotten forever*, the command line, clearing the history.
- **Windows clipboard**, **Integrations**, **App**, **Updates** and **Third party**.

</details>

### Tabs

| Tab | Lists | Shown |
|---|---|---|
| All, Pinned, Text, Images, Links | Your history, and its pinned items, texts, pictures and links | Always |
| Files | Files copied in Explorer, and text that is nothing but paths | Always |
| [ShareX](#sharex-screenshots), [Snipping](#snipping-tool-and-winprtscn) | Their saved screenshots | Once you have one |
| [Notepad++](#notepad) | Its unsaved tabs, and the files you open in it | Once you have one |
| [Run](#winr-history) | Your Win+R commands | Once you run one |
| [Pwsh](#powershell-and-command-prompt) | PowerShell's own history | When it has one |
| [Cmd](#powershell-and-command-prompt) | What you type in Command Prompt windows | Always |
| [Claude, Codex](#claude-code-and-codex-prompts) | The prompts you send them | When they have prompts |
| [Everything](#everything) | Files you open in Everything | When it is installed |

Right-click a tab to move it, hide it, or hide it together with its items; *Show all hidden* brings them back. The
panel opens in the tab you used last, or always in All (*Settings › Panel › Always open in All*).

## Tabs for other apps

1. Use your apps as usual: ShareX, Snipping Tool, Notepad++, Win+R, PowerShell, Command Prompt, Claude Code, Codex,
   Everything.
2. Each one you use gets a tab in the panel, with what it saved, ran or sent.
3. Don't want one? Turn its switch off in *Settings › Integrations*; *Delete stored…* removes what was kept (the
   app's own files are never touched).

<p align="center">
  <img src="docs/images/prompts.png" width="417" alt="The Claude tab of the panel: prompts sent to Claude Code in the Acme project, newest first, each with when it was sent; one was sent 2 times. Above them, the tabs are scrolled to Files, Snipping, Run, Pwsh, Cmd, Claude and Codex.">
</p>

### ShareX screenshots

With [ShareX](https://getsharex.com) installed, every screenshot it saves is in your history the moment the
file is written. The panel gets a **ShareX** tab holding those screenshots and everything you copied from
ShareX. Paste one with <kbd>Enter</kbd> like any other item.

- **Where it looks.** BetterClipboard reads ShareX's own settings:
  - the personal folder: portable mode, the `PersonalPath` registry value, or `PersonalPath.cfg`;
  - the screenshots folder: the custom path and its fallback;
  - the subfolder patterns: `%y-%mo` by default, plus per-hotkey folder overrides.

  It imports only from folders those patterns can produce, so other images saved nearby (a synced phone
  folder, say) stay out. `UploadersConfig.json`, where ShareX keeps upload credentials, is never opened.
- **Nothing half-written, nothing missed.** A file is read only after ShareX has finished writing it.
  Screenshots saved while BetterClipboard wasn't running arrive at its next start, up to the 100 newest.
  The first time, only new screenshots count; your existing archive is left alone.
- **Skipped:**
  - thumbnails;
  - GIF screen recordings and videos;
  - everything while *Pause capturing* is on.

  Add `ShareX` to *Ignored apps* to leave ShareX out entirely, or turn off *Settings › Integrations › ShareX
  screenshots*.
- Screenshots that ShareX only uploads or only copies aren't files. The copies still arrive through
  normal clipboard capture and show up in the same tab. A picture that was both copied and saved is kept
  once.

### Snipping Tool and Win+PrtScn

Windows saves your screenshots in *Pictures › Screenshots*: Snipping Tool's auto-save (<kbd>Win</kbd>+<kbd>Shift</kbd>+<kbd>S</kbd>, <kbd>PrtScn</kbd>)
and <kbd>Win</kbd>+<kbd>PrtScn</kbd>. Each one is in your history the moment Windows finishes writing it, in the **Snipping** tab. The
tab shows once your history has a screenshot from them, and goes when you delete the last one.

- **One item per picture.** Snipping Tool also copies each snip to the clipboard. The copy and the saved file
  become one item.
- **Nothing missed.** Screenshots saved while BetterClipboard wasn't running arrive at its next start, up to the
  100 newest. The first time, the screenshots already in the folder are left alone.
- **Never in the way.** BetterClipboard reads a file without locking it, so Windows can always finish writing it.
- **Only fresh screenshots.** A picture you copy or move into the folder later is not imported.
- **Snipping Tool's own settings** show in *Settings › Integrations*: whether it auto-saves, and whether it
  saves to a folder of its own (BetterClipboard does not watch that folder).

### Notepad++

[Notepad++](https://notepad-plus-plus.org/) keeps the text of its unsaved "new" tabs in backup files, and forgets it
when you close such a tab. BetterClipboard keeps it in the **Notepad++** tab, with the full path of every file you
open in Notepad++ and whatever you copy in it. The tab shows once your history has something from Notepad++. Two
switches in *Settings › Integrations*: *Notepad++ unsaved tabs* and *Files opened in Notepad++*.

- **Unsaved tabs, kept up to date.** A tab is read from Notepad++'s backup once you stop typing in it for a minute
  (at the latest five minutes after its first change, if you keep typing). A small change updates the tab's item
  where it is, and the card says when it was edited. Once more than a fifth of the text is gone (deleted or
  rewritten, added up over the edits), the old version stays as an item of its own and the new text becomes a new
  item. Typing more never splits a tab. The card names the tab ("new 3"), also after you rename it.
- **Files you open, as if you copied their path.** Opening a file in Notepad++ puts its full path in your history;
  opening it again later moves that item from its old date to the top. BetterClipboard asks a running Notepad++
  which files it has open. The files Notepad++ restores from its last session at start do not count; the files you
  start it with (a double-click in Explorer) do.
- **The first time,** the unsaved tabs Notepad++ remembers then are imported. Files opened before are not.
- **Never in Notepad++'s way.** Its files are read without locking them, and nothing of Notepad++ is ever changed.
  BetterClipboard asks only a Notepad++ signed by its makers. *Pause capturing*, *Ignored apps* (add `notepad++`)
  and the size limit apply.
- **Deleting a tab's item** is respected: that text does not come back, and the tab's next change is a new item.
- **Not seen:** a file opened again while it is still open in Notepad++ (Notepad++ only switches to its tab); unsaved
  tabs while Notepad++'s *Settings › Preferences › Backup › Enable session snapshot and periodic backup* is off
  (*Settings › Integrations* says so); a Notepad++ running as administrator while BetterClipboard does not.

### Win+R history

Windows remembers only your last 26 Win+R commands. BetterClipboard keeps every command you run with <kbd>Win</kbd>+<kbd>R</kbd>, in
the **Run** tab, starting with the 26 that Windows remembers today. The tab shows once there is a command in it:
if Windows remembers none, with the first one you run.

- <kbd>Enter</kbd> pastes a command. <kbd>Ctrl</kbd>+<kbd>Enter</kbd> runs it again, the way the Run dialog does; <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Enter</kbd> runs it
  as administrator. Both are also in the item's menu.
- Windows' own list is never changed.
- Windows records a command only when it ran successfully. When you run your newest command again, Windows'
  list does not change, so that run is not seen (the command is already in the tab).

### PowerShell and Command Prompt

- **Pwsh** lists [PowerShell](https://learn.microsoft.com/powershell/)'s own history file: every command you typed
  in PowerShell 7 or Windows PowerShell, newest first. The search reaches all of them, also the old ones that
  PowerShell's Up arrow no longer loads.
- **Cmd** lists the commands typed in your Command Prompt windows. Command Prompt forgets them when its window
  closes, so BetterClipboard reads your open windows every 30 seconds and keeps what it saw. Windows that other
  programs start (build tools, AI agents) are skipped. A window closed within 30 seconds of its last read loses
  the commands typed since.

Neither tab fills your history: a command becomes a history item only when you paste, copy, pin or group it. It
still shows once, in its place among the commands: on top only while you used it after the newest one. <kbd>Del</kbd> hides
a command until you type it again, and *Forget forever* keeps one out for good. PowerShell's file and the Command
Prompt windows are never changed.

### Everything

With [Everything](https://www.voidtools.com/) by voidtools installed, the **Everything** tab lists the files and
folders you opened from Everything's results, newest first and how often, plus everything you copied in
Everything.

- <kbd>Enter</kbd> pastes the file itself, as Explorer's *Copy* would. <kbd>Shift</kbd>+<kbd>Enter</kbd> pastes its path as text.
- The item's menu has *Open*, *Show in Explorer* and *Show in Everything*. File items anywhere in your history
  get *Show in Everything* too.
- <kbd>Del</kbd> hides a file until you open it in Everything again. Nothing in Everything is ever changed.
- BetterClipboard talks only to an Everything that voidtools signed, and asks it for your opened files only
  when the tab loads. While Everything isn't running, the tab shows the history that Everything saved on disk.
- Everything Lite has no interface for this, so it is not supported.

### Claude Code and Codex prompts

Every prompt you send to [Claude Code](https://claude.com/product/claude-code) or
[Codex](https://openai.com/codex/) is kept in BetterClipboard's encrypted database, also after Claude Code's own
cleanup removes old prompts from its history.

- **Where from:** Claude Code's `history.jsonl` in its config folder (`%USERPROFILE%\.claude`, or
  `CLAUDE_CONFIG_DIR`), and Codex's session files and history in `%USERPROFILE%\.codex` (or `CODEX_HOME`).
- **When:** the prompts you sent before are imported at the first start. After that, each new prompt arrives the
  moment the agent writes it; BetterClipboard reads only the new bytes.
- **The Claude and Codex tabs** list one card per prompt, newest first, with its project folder, when you last
  sent it and how often. <kbd>Enter</kbd> pastes it, <kbd>Ctrl</kbd>+<kbd>P</kbd> keeps it in your clipboard history, and <kbd>Del</kbd> deletes it
  until you send it again. A prompt you pasted or pinned shows once, at the later of when you used it and when you
  last sent it.
- **Kept apart:** prompts never appear under *All*, and they never count against your history's limits.
- **Only yours:** Codex's subagents and `codex exec` runs are left out. Images are counted, not kept.
- `bclip prompts` lists and searches them from a terminal. *Delete stored…* on the card in Settings deletes what
  was kept ([Deleting what a source left](#tabs-for-other-apps)).

## Command line for scripts and AI agents

`bclip` lets terminals, scripts and AI coding agents (Claude Code, Codex, Copilot CLI, …) work with your
history: list, search and grep it, read any item exactly as it was copied, put something back on the
clipboard, or wait for your next copy. It ships next to the app and asks the running BetterClipboard —
it never opens the encrypted history itself — and starts BetterClipboard in the background if needed.

> [!IMPORTANT]
> **It is off by default.** Turn it on in *Settings › Command line (bclip)* and click *Add bclip to PATH*
> (or install with `-AddToPath`). While it is on, any program running as you can read your clipboard history
> through it — the same trust you already give those programs with your files. Other Windows accounts and
> the network cannot connect, and each command is logged by name only, never with content.

| Command | What it does |
|---|---|
| `bclip list [-n 20] [-f FILTER] [-s 2h]` | Recent items: id (`*` = pinned), kind, age, source app, first line. `FILTER` is `pinned`, `text`, `images`, `links` or `files` (copied paths included, as kind `path`), or a tab: `sharex`, `snipping`, `notepad++`, `run`, `pwsh`, `cmd`, `claude`, `codex`, `everything` |
| `bclip search <words…>` | Items containing all the words (substring, any language) |
| `bclip grep [-i] <regex>` | Matching lines as `id:line: text`, like `grep -n` |
| `bclip get [ID \| -r N] [--format text\|html\|rtf\|files\|png] [-o FILE]` | An item's content, byte for byte (default: the latest); images need `-o file.png` |
| `bclip copy [ID] [--plain]` | Put an item back on the clipboard, like picking it in the panel |
| `bclip put <text>` or `… \| bclip put` | Copy text (or standard input) to the clipboard and the history |
| `bclip pin [ID]` · `unpin [ID]` · `delete ID` | Keep an item forever, release it, or delete it |
| `bclip forget ID` | Forget forever: delete the item and never record its content again (undo only in Settings) |
| `bclip wait [-t 60]` | Block until you copy something, then print it |
| `bclip prompts [words…] [-a claude\|codex] [--all]` | Your archived Claude Code and Codex prompts, newest first, one row per text (`--all`: one row per send); words search them |
| `bclip prompt ID [-o FILE]` | One archived prompt, exactly as you sent it |
| `bclip status` | Version, item counts, archived prompts, capture statistics |

With the `pwsh`, `cmd`, `claude`, `codex` and `everything` filters, `bclip list` shows what you pasted, copied or
kept from those tabs. The prompts themselves are in `bclip prompts`.

Add `--json` to any command for structured output (ids, kinds, times, source app, formats, grep matches, and a
picture's file: path, name, format, size and dates).
Exit codes: `0` ok · `1` nothing found or timed out · `2` bad usage · `3` BetterClipboard unreachable or the
command line is off · `4` other error. `bclip help <command>` shows every option. `bclip` always answers in English,
whatever the app's or Windows' language: scripts and agents rely on its output.

```powershell
bclip get                                 # what did I just copy?
bclip grep -i "exception|error" -s 1h     # errors copied in the last hour, as id:line: text
bclip search invoice --json               # structured results for an agent
bclip get 42 -o shot.png                  # an image, as a PNG file an agent can open
bclip wait -t 120                         # "copy the stack trace and I'll read it"
git diff | bclip put                      # hand text back to you on the clipboard
bclip list -f run -n 5                    # the last five Win+R commands
bclip prompts migration -a claude         # what did I ask Claude Code about the migration?
```

## Privacy

**Your clipboard never leaves your PC.** BetterClipboard has no telemetry and no account, and sends nothing about
you, your PC or your clipboard to anyone, apart from the error reports you allow.

- **One request of its own:** once a day it asks GitHub for this project's public release list
  (`https://api.github.com/repos/Nucs/BetterClipboard/releases`), naming only the app's version
  ([GitHub's privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)).
  *Settings › Updates*, or installing with `-NoUpdateCheck`, turns it off. The Microsoft Store edition makes none.
- **Error reports, only with your OK:** when BetterClipboard crashes or stops responding, it can send its developer a
  report (to `https://reports.nucs.dev`, which runs on Cloudflare): the error's type, message and where in the code it
  happened, the app's and Windows' versions, how it was installed, a random number for this copy, the time, and what
  you typed into its *What were you doing?* box, if anything. It asks once before any is sent, showing what a report
  holds; with *Ask each time*, each report is shown before it goes. Reports become public GitHub issues; your
  clipboard is never added to one, though an error's message can name a file or folder. *Settings › Privacy* changes
  the answer, and installing with `-NoErrorReports` turns them off. The server keeps a report 90 days, and the country
  of your network address, never the address
  ([Cloudflare's privacy policy](https://www.cloudflare.com/privacypolicy/)).
- **Everything else is your click:** *Check now*, *Update and restart*, the installer, a link you open.
- **Encrypted at rest:** the history opens only for your account, on this PC.
- **Kept out:** copies marked private, 46 password managers, and anything you *Forget forever*.
- **Read, each on by default and behind its own switch in Settings:** Windows' own clipboard history, your screenshot
  folders, Notepad++, the Win+R list, PowerShell and Command Prompt history, Everything, and the prompts you send
  Claude Code and Codex. They are only read, never changed.
- **The command line is off by default:** while *Command line (bclip)* is on, programs running as you can read the
  history through it.

Apart from the update check, **this program will not transfer any information to other networked systems unless
specifically requested by the user or the person installing or operating it.**

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

```powershell
dotnet build BetterClipboard.sln
dotnet test --solution BetterClipboard.sln        # clipboard tests run in a private window station,
                                                  # so they never touch your real clipboard
pwsh tools/release/package.ps1 -Version 0.1.0     # the exact release zips and .7z archives + SHA256SUMS.txt
pwsh tools/release/package-msix.ps1 -Version 0.1.0 -Architectures x64 -NewTestCertificate
                                                  # the Microsoft Store package, signed for a test PC
```

> [!TIP]
> Set `BETTERCLIPBOARD_DATA_DIR` to a scratch folder when experimenting so your real history stays clean.

To run your own build as your installed app, publish it to this PC's dev-builds folder
(`%LOCALAPPDATA%\BetterClipboard\dev-builds`); the installed app's update button then offers it:

```powershell
pwsh tools/release/publish-dev.ps1             # builds HEAD's commit (never uncommitted changes) as X.Y.Z-dev.N.g<sha>
pwsh tools/release/publish-dev.ps1 -Install    # the first time: installs it now (an installed 0.2.9 or older cannot
                                               # read the folder); the update button does the rest
```

A development build's update button always offers GitHub's latest release too, as the way back.
Releases are built by [`.github/workflows/release.yml`](.github/workflows/release.yml) from a `v*` tag.
Translations live in the build itself, one file per language: [docs/localization.md](docs/localization.md) explains how
to add one or fix a string.

## License

[MIT](LICENSE). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), and in
the app under *Settings › Third party*, together with the apps it works with (Claude Code, Codex, Everything,
PowerShell and ShareX), each with its official link. BetterClipboard is not affiliated with Anthropic, Microsoft,
OpenAI, voidtools or the ShareX team.
