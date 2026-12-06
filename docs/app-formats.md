# Preserve app-specific formats: what it keeps, what it costs, what a paste needs, and how it could be right

User request (2026-12-05): "Preserve app-specific formats, learn all about it. and all around and whats missing and how
could it be perfect"

This report covers the switch *Settings › Capture › Preserve app-specific formats* (`AppSettings.PreserveAllFormats`,
off by default):
- what it does in the code today;
- what seven apps put on the clipboard, and which of those formats a paste from history really needs (measured by
  replaying saved copies with and without them);
- what reading all of them costs the app that copied, and everyone else;
- what is missing, and a proposal for getting it right, with the decisions that are the owner's.

Nothing in the app was built. The summary for the code is in `CLAUDE.md` §2.80.

**How it was learned.**
- **The code** at `9782359` (0.2.14 in development):
  - `ClipboardReader` (both passes), `ClipboardMonitor` (the read and the paste's write) and `CaptureOptions`;
  - `ContentClassifier`, `ReplayFormats`, `ClipHistoryService.StoreAsync` (the rules applied after reading);
  - `AppSettings` and the Settings card with its catalog strings;
  - and, for comparison, Ditto's capture (`refs/Ditto` at `a80fd35`, GPL-3.0: read, nothing copied; `docs/ditto.md`).
- **A new probe,** [`tools/probes/probe_app_formats.cs`](../tools/probes/probe_app_formats.cs):
  - `--describe` lists every format of the copy on the clipboard: its id, storage, size and how long Windows took to
    hand it over (a long wait is the app rendering it on request). It also gives BetterClipboard's treatment in each
    mode and a class (OLE bookkeeping, OLE object, shell, browser metadata, web custom data, editor semantics, picture,
    spreadsheet, text alternative). It prints names, sizes and times, never content.
  - `--save` writes a copy to disk, BC-TEST copies only.
  - `--replay` puts a saved copy back exactly as BetterClipboard's paste would, or any subset of it (by name or by
    class). It can also place the "marker" formats with a NULL handle, as the app did.
- **A disposable claude-desktops Windows 11 desktop on the worker** (`bc-appfmt`, Tiny11 25H2, 26200, 1600×900; deleted
  afterwards with its storage). It ran:
  - BetterClipboard `0.2.14-dev.86.g25f1bf8`, the owner's own dev build, with every integration off and the command
    line on, so that `bclip list --json` names what an entry kept;
  - Notepad++ 8.9.9.1, VS Code 1.149.0, LibreOffice 26.8.3.1, the desktop's Edge and File Explorer;
  - BC-TEST documents only: a text file, two TypeScript files, Calc, Writer and Draw documents, a web page served on
    `http://localhost:8099` (Edge, driven by Playwright, refuses `file:` pages), and a zip.
- **The owner's history,** read through `bclip list --json` on this PC with a content-free script: counts, sizes and
  format names only. Nothing else was printed or written.
- **Office (Word, Excel, PowerPoint, Outlook) was not run:** it needs a license, which does not belong in a test
  desktop. Its facts are **[docs]** or **[inferred]**, and §9 has a content-free check for the owner's PC.

Legend: **[verified]** = measured in the desktop (or read from the code), **[docs]** = public documentation and format
dumps (§11), **[inferred]** = deduced, not measured.

---

## 0. Summary

| Question | Answer |
|---|---|
| What does the switch do? | Next to the portable formats (text, HTML, RTF, a picture, a file list, a URL), it keeps every other format the copying app put on the clipboard that carries bytes, and writes them all back at paste **[verified]**. It is off by default, and the owner has it off: their 4,431 entries hold no format beyond the portable ones. |
| Does it work? | Yes, where the app's own format carries what the portable ones lose **[verified]**: Calc's cells (formula, merged cell, comment, styles: off, Calc pastes **a picture of them**); Writer's heading outline level; Draw's editable shapes (off: a picture); VS Code's whole-line paste; Notepad++'s rectangle; a web page's custom data. |
| What can it not do? | It never keeps a format that is announced without data. Notepad++ (Scintilla) marks a line copy that way, so **pasting a copied line from history inserts it mid-line in both modes** **[verified]**. A file inside a zip is not recorded at all, and the enhanced metafile (EMF) is never kept. |
| What does it cost in space? | 2.2× on a 3×3 Calc range (45 KB → 101 KB), 2.2× on Draw shapes, 3× on a Writer part, nothing on plain text **[verified]**. Part of it is duplicates and bookkeeping no paste needs (§6 D). |
| What does it cost in time? | BetterClipboard asks the app for every format, and an app that renders on request renders it then, while the clipboard stays open. On a 20,000-row Calc range BetterClipboard held the clipboard **71.5 s with the switch on and 43.6 s with it off**, and a paste in Notepad++ meanwhile did nothing **[verified]**. Formats over the 64 MB item limit are rendered first and refused after. |
| What is lost while it is off (the default)? | Tiny formats that carry real meaning: Notepad++'s 1-byte column marker, Chromium's web custom data (VS Code's line flag, a page's own types), the async clipboard's web formats **[verified]**. |
| How could it be right? | §6, in order of value: keep a short list of tiny semantic formats always; replay editor markers; read less and earlier (decide pause and ignored apps before reading, no forced picture renders for copied text, a time budget); store no duplicates or bookkeeping; make *Record images* cover every picture; virtual files and EMF later; honest wording; tests. |

---

## 1. What the switch does today **[verified from the code]**

### 1.1 Reading a copy

[`ClipboardReader.Read`](../src/BetterClipboard.Windows/Clipboard/ClipboardReader.cs), on the clipboard thread, with the
clipboard open:
1. **The privacy markers first** (`IsExcludedByProducer`): a copy marked private is never read.
2. **The list of formats,** in the producer's order. Handle formats (`CF_BITMAP`, `CF_METAFILEPICT`, `CF_ENHMETAFILE`,
   `CF_PALETTE`, the display formats, the GDI object range) and the privacy markers are left out.
3. **Pass 1, the portable formats,** in this priority: `CF_UNICODETEXT`; with *Record copied files* `CF_HDROP` and
   `Preferred DropEffect`; `HTML Format`, `Rich Text Format`, `UniformResourceLocatorW`; with *Record images* `PNG`,
   `image/png` and the first DIB flavor (the second is synthesized).
4. **Pass 2, only with the switch on:** every other format, in the producer's order. It skips the portable ones,
   `CF_TEXT` and `CF_OEMTEXT` next to Unicode text (synthesized), both DIB flavors, `CF_LOCALE`, and, with
   *Record images* off, the four standard picture names (`ClipFormatNames.IsImage`: DIB, DIBV5, PNG, `image/png`).
5. **One byte budget** for the whole copy (*Settings › History › Largest item*, 64 MB by default). Pass 1 spends it
   first, so pass 2's formats are the first to be left out.
6. **Each format:** `TryCopy` calls `GetClipboardData` and then checks the size against what is left of the budget.
   - `GetClipboardData` "renders delayed formats synchronously in the producer" (its comment), so **the render
     happens before the size is known**.
   - A handle of 0 (the app declined, or the format is a marker, §2.1) is skipped.
   - Memory that is not an HGLOBAL (`GlobalSize` 0: OLE's stream formats) is skipped.
7. The kept formats are returned in the producer's order.

`CaptureOptions.MaxItemBytes` says a larger format "is skipped before it is ever copied out of the producer's memory".
That is true of the copy into BetterClipboard's memory. The producer has rendered it by then.

### 1.2 Storing it

- **Classification** (`ContentClassifier.Classify`) looks at the portable formats only: Files, then text (a link, a
  color, rich text, text), then a picture, then HTML or RTF alone. A copy with nothing but app-specific formats
  classifies as nothing and is **not recorded**.
- **The content hash comes from that primary content alone,** so the same text copied from two apps is one entry. When
  it is copied again, the entry is bumped, and **the latest copy's formats replace the stored ones** ("latest copy
  wins", `CLAUDE.md` §2.6). The *Record images* row of §5 shows it: the same Calc range copied again replaced the entry's
  17 formats with 15.
- **Pause and ignored apps are decided after the read** (`ClipHistoryService.StoreAsync`, on the history worker). The
  app is known before the read (`ResolveSource` runs before `OpenClipboard`), but a paused BetterClipboard, or a copy
  from an ignored app (a password manager), is still read whole first, renders included, and then dropped.

### 1.3 Pasting it

- `ReplayFormats.Prepare` passes every stored format on in its stored order, except privacy markers. It rewrites a
  stored "move" drop effect to "copy". *Paste as plain text* keeps `CF_UNICODETEXT` only.
- `ClipboardMonitor.WriteCore` empties the clipboard and places every format at once: one `GlobalAlloc` each,
  no delayed rendering. A format of 0 bytes would become a 1-byte block, but none is ever stored.
- An entry's formats over 4 MB are read from the store at the paste, not while the card is selected
  (`CLAUDE.md` §2.52). The 32.5 MB Calc entry of §2.4 logged "formats 505 ms".

### 1.4 The switch and its words

- `AppSettings.PreserveAllFormats` (off): "Also keep app-private formats (Office, IDEs, design tools) for highest paste
  fidelity. Costs a lot more disk space (Excel copies carry many formats), hence off by default."
- The card (*Settings › Capture*, since `CLAUDE.md` §2.65): "Also keep app-specific formats (Office, IDEs, design tools)
  for pixel-perfect pastes. Uses much more disk space." Search keywords: "Office, Word, Excel, rich formats, design
  tools".
- **No test turns it on.** Every test that builds `CaptureOptions` leaves `PreserveAllFormats` false
  (`git grep` in `tests/`), so pass 2 has no test at all.

---

## 2. What each app puts on the clipboard, and what a paste from history needs

"Kept" columns: what BetterClipboard stores with the switch off (portable) and on (preserve), as the probe computes it
from the code's rules; §5 has the same through BetterClipboard itself. "Replay" is the saved copy put back by the probe
exactly as BetterClipboard's paste writes it, then pasted into the app.

### 2.1 Notepad++ 8.9.9 (Scintilla) **[verified]**

**A column copy** (Alt+Shift+arrows over four lines, then Ctrl+C). Owner `notepad++` (window class `Scintilla`), the
clipboard held 21–25 ms, nothing rendered late.

| Format | Bytes | Kept off / on |
|---|---|---|
| `CF_UNICODETEXT` | 138 | ✓ / ✓ |
| `MSDEVColumnSelect` | — (a **marker**: listed, but `GetClipboardData` answers 0) | never |
| `Borland IDE Block Type` | **1** | — / ✓ |
| `CF_LOCALE` | 4 | never |
| `CF_TEXT`, `CF_OEMTEXT` | 69 each (synthesized) | never |

- Replay of the portable set: the four lines are pasted as new lines, not as a block.
- Replay of the preserve set (adds the Borland byte): **a rectangle.**
- Replay of `CF_UNICODETEXT` plus the `MSDEVColumnSelect` marker, placed with a NULL handle by the probe's window (held
  open with `--hold`): a rectangle too. Scintilla accepts either sign.
- Through BetterClipboard with the switch on: pasted back as a rectangle.

**A line copy** (Ctrl+C with nothing selected: Scintilla copies the whole line).

| Format | Bytes | Kept off / on |
|---|---|---|
| `CF_UNICODETEXT` | 56 | ✓ / ✓ |
| `MSDEVLineSelect` | — (marker) | never |
| `VisualStudioEditorOperationsLineCutCopyClipboardTag` | — (marker) | never |
| `CF_LOCALE`, `CF_TEXT`, `CF_OEMTEXT` | 4, 28, 28 | never |

- Replay of either set: the line is **inserted mid-line**, at the caret, where Notepad++ itself would insert it as a
  whole line above.
- Replay with both markers (`--markers --hold 45`): **a whole line.**
- Through BetterClipboard with the switch on: entry 9 kept `CF_UNICODETEXT` only (56 B) and pasted mid-line.
- So **the switch cannot fix it**: nothing in this copy has bytes to keep. The marker is the message, and it lives as
  long as its owner window: Windows drops a format that was never rendered when its owner goes away **[docs]**, so the
  probe holds its window open with `--hold`.

### 2.2 VS Code 1.149 (Chromium) **[verified]**

**A line copy** (Ctrl+C with nothing selected). Owner `Code` (`Chrome_MessageWindow`), held 21 ms.

| Format | Bytes | Kept off / on | Class |
|---|---|---|---|
| `HTML Format` | 434 | ✓ / ✓ | standard |
| `CF_UNICODETEXT` | 62 | ✓ / ✓ | standard |
| `Chromium Web Custom MIME Data Format` | 340 | — / ✓ | web custom data |
| `Chromium internal source RFH token` | 24 | — / ✓ | browser metadata |
| `Chromium internal source URL` | 165 | — / ✓ | browser metadata |
| `CF_LOCALE`, `CF_TEXT`, `CF_OEMTEXT` | 4, 31, 31 | never | |

- The web custom data holds VS Code's `vscode-editor-data`: `{"version":1,…,"isFromEmptySelection":true,
  "isBlock":false,"multicursorText":null,"mode":"typescript"}`. `isFromEmptySelection` is what makes VS Code paste a
  whole line.
- The source URL is `vscode-file://vscode-app/c:/Users/<user>/AppData/Local/Programs/Microsoft%20VS%20Code/…/workbench.html`:
  the install path and the user name, for nothing a paste uses.
- Replays: the portable set pastes mid-line; the preserve set pastes **a whole line**, also without the two metadata
  formats.
- Through BetterClipboard with the switch on: the entry kept all five formats and pasted a whole line into a second VS
  Code window.

### 2.3 LibreOffice Calc 26.8: a 3×3 range **[verified]**

The range had a header, a formula (`=[.B1]*21` → 42), a merged cell, a comment, cell styles and a percentage. Owner
`soffice.bin` through OLE's clipboard window (`CLIPBRDWNDCLASS`), held 131 ms; every format is rendered on request.

| Format | Bytes | ms | Kept off / on | Class |
|---|---|---|---|---|
| `DataObject` | 8 | 0.8 | — / ✓ | OLE bookkeeping |
| `Star Embed Source (XML)` | 6,224 | **61.7** | — / ✓ | OLE object (the cells as ODF) |
| `Star Object Descriptor (XML)` | 108 | 0.3 | — / ✓ | OLE object |
| `GDIMetaFile` | 1,686 | 2.0 | — / ✓ | picture |
| `CF_ENHMETAFILE` | 4,904 | 9.9 | never (handle) | |
| `CF_METAFILEPICT` | handle | | never | |
| `image/svg+xml` | 4,305 | 2.2 | — / ✓ | picture |
| `PNG` | 3,064 | 5.4 | ✓ / ✓ | |
| `CF_DIB` | 39,208 | 1.8 | ✓ / ✓ | |
| `Windows Bitmap` | 39,222 | 1.7 | — / ✓ | picture (the DIB plus a 14-byte file header, by size) |
| `HTML (HyperText Markup Language)` | 1,896 | 1.6 | — / ✓ | a second HTML |
| `HTML Format` | 2,002 | 0.7 | ✓ / ✓ | |
| `CF_SYLK`, `Link`, `CF_DIF` | 162, 114, 198 | 0.2–16.3 | — / ✓ | spreadsheet |
| `CF_UNICODETEXT` | 124 | 2.4 | ✓ / ✓ | |
| `Rich Text Format` | 648 | 0.6 | ✓ / ✓ | |
| `Richtext Format` | 648 | 0.4 | — / ✓ | a second RTF |
| `Ole Private Data` | 984 | 0.0 | — / ✓ | OLE bookkeeping |
| `CF_LOCALE`, `CF_TEXT`, `CF_OEMTEXT`, `CF_BITMAP`, `CF_DIBV5` | | | never | |

Portable: 5 formats, 45,046 B. Preserve: 17 formats, 100,601 B. The EMF (4,904 B) is never kept.

- Replay of the portable set into a new Calc document: **a picture of the cells,** not cells. With no format of its
  own on the clipboard, Calc took the bitmap.
- Replay of the preserve set: the cells, with the formula, the merged cell, the comment and the styles.
- The same without the OLE bookkeeping (15 formats), and with the stale `DataObject` (the window handle of a clipboard
  window that no longer existed): both fine. The paste landed 506–514 ms after Ctrl+V either way.
- Through BetterClipboard with the switch on: entry 10 (100,601 B) pasted into a new Calc document with everything
  intact.
- `Link` holds the source document's path. A paste of cells does not need it.

### 2.4 LibreOffice Calc: 20,000 rows × 10 columns, the cost **[verified]**

`=ROW()*COLUMN()` in A1:J20000, all selected, Ctrl+C. The probe's `--describe` (with nothing else reading first) held
the clipboard **71,221 ms**:

| Format | Bytes | ms |
|---|---|---|
| `Star Embed Source (XML)` | 1,325,378 | 2,635 |
| `GDIMetaFile` | 65,048 | 36 |
| `CF_ENHMETAFILE` | 598,516 | 55 |
| `image/svg+xml` | 407,233 | 48 |
| `PNG` | 313,270 | **19,911** |
| `CF_DIB` | 46,575,048 | **20,773** |
| `Windows Bitmap` | 46,575,062 | **20,515** |
| `HTML (HyperText Markup Language)` | 20,146,607 | 2,580 |
| `HTML Format` | 20,146,713 | 2,513 |
| `CF_SYLK` | 3,911,887 | 211 |
| `CF_DIF` | 2,183,003 | 393 |
| `CF_UNICODETEXT` | 2,445,860 | 235 |
| `Rich Text Format`, `Richtext Format` | 9,623,005 each | 501, 432 |
| `CF_TEXT`, `CF_OEMTEXT`, `CF_DIBV5` | 1,222,930, 1,222,930, 46,575,132 | 202, 8, 150 (never asked for by BetterClipboard) |

The portable set asks 79,103,896 B and 43.9 s of rendering. The preserve set asks 163,342,293 B and 70.8 s. The three
pictures alone take 61.2 s of it: a picture of 20,000 rows that a text copy does not need to paste.

Through BetterClipboard. A watcher in the desktop sampled every 20 ms which process had the clipboard open
(`GetOpenClipboardWindow`) and whether Calc's window answered within 250 ms:
- **Switch on:** `soffice.bin` held the clipboard at 1.53 s (the copy), BetterClipboard from **1.57 s to 73.03 s**. It
  stored 60,569,178 B in 14 formats. **`CF_DIB`, `Windows Bitmap` and `Richtext Format` were rendered and then refused**
  by the 64 MB budget: 41.7 s of rendering for nothing.
- **Switch off:** BetterClipboard held it from **1.49 s to 45.08 s** and stored 32,528,848 B (`PNG`, `HTML Format`,
  `CF_UNICODETEXT`, `Rich Text Format`). `CF_DIB` was rendered for 20.8 s and refused.
- **Calc stayed responsive** throughout both holds: LibreOffice answers the clipboard from a thread of its own
  **[verified: every ping answered; why: inferred]**. It missed one 250-ms ping, at the copy itself, before the
  clipboard changed. Office renders on its UI thread **[inferred]**, where the same copy would freeze the app.
- **A paste in Notepad++ during the hold** (switch on, a few seconds after the copy) **pasted nothing**, most likely
  because the clipboard was open in BetterClipboard **[inferred]**. Copies in other apps during the hold would fail the
  same way **[inferred]**.
- Pasting the 32.5 MB entry into Notepad later logged "Pasted: Ctrl+V sent 627 ms after the key (search 1 ms,
  **formats 505 ms**, panel away 3 ms, clipboard 73 ms, …); Ctrl held 1007 ms (released before the window took the
  keys)". The paste landed: Notepad's title showed the grid's first row.

### 2.5 LibreOffice Writer **[verified]**

A part of a document with a heading at outline level 1, a paragraph in the style "BC Test Quote", a span in the
character style "BC Test Emphasis", a footnote, a comment by BC-TEST, a page-number field, a picture and a table.
Held 100 ms, 13 formats: `DataObject` 8, `Star Embed Source (XML)` 8,001 (65.8 ms), `Rich Text Format` 6,112,
`Richtext Format` **6,314** (not the same as the RTF here), `HTML (HyperText Markup Language)` 2,312, `HTML Format`
2,213, `CF_UNICODETEXT` 436, `CF_TEXT` 218, `Link` 118, `Star Object Descriptor (XML)` 112, `Ole Private Data` 552,
`CF_LOCALE`, `CF_OEMTEXT`. No picture formats. Portable 3 formats, 8,761 B; preserve 10 formats, 26,178 B.

Each replay was pasted into a new Writer document, saved as `.odt`, and its `content.xml` read for elements and styles:
- **Portable** (RTF, HTML and text on the clipboard): the footnote, the comment and its author, the field, the picture, the table, both
  styles and the span were kept. **The heading became a plain paragraph** (no `text:h`). The quote paragraph got an
  automatic style whose parent is "BC Test Quote", plus direct formatting.
- **Preserve:** the heading kept outline level 1, and the paragraph used "BC Test Quote" itself.

So Writer to Writer loses little without the switch. The heading's level is what it adds.

### 2.6 LibreOffice Draw: shapes **[verified]**

Held 78 ms, 14 formats:

| Format | Bytes |
|---|---|
| `DataObject` | 8 |
| `Star Object Descriptor (XML)` | 104 |
| `Star Embed Source (XML)` | 6,799 |
| `Drawing Format` | 39,012 |
| `GDIMetaFile` | 8,203 |
| `CF_ENHMETAFILE` | 19,220 |
| `CF_METAFILEPICT` | (handle) |
| `image/svg+xml` | 2,491 |
| `PNG` | 13,325 |
| `CF_DIB` | 245,560 |
| `Windows Bitmap` | 245,574 |
| `Ole Private Data` | 600 |
| `CF_BITMAP` | (handle) |
| `CF_DIBV5` | 245,644 |

Portable 2 formats, 258,885 B; preserve 10 formats, 561,676 B.
- Portable replay: **a picture.** Preserve replay: **editable shapes.**
- The smallest set that still pastes editable shapes: `Star Embed Source`, its descriptor, `PNG` and `CF_DIB`
  (265,788 B). `Drawing Format`, `GDIMetaFile`, the SVG, `Windows Bitmap` and the bookkeeping were not needed by Draw.
- A second `--describe` right after held the clipboard 22 ms with every render under 1 ms: **Windows keeps what an app
  rendered for every later reader.** The first reader pays the render, and the rendered data then sits in the
  clipboard's memory until the next copy.

### 2.7 Edge (Chromium): a page's custom data, and the async clipboard's web formats **[verified]**

The test page put data on the clipboard two ways:
- **A copy event** that adds a custom type (`clipboardData.setData('application/x-bc-test', …)` next to text and HTML).
  8 formats:
  - `HTML Format` 204, `CF_UNICODETEXT` 40;
  - `Chromium Web Custom MIME Data Format` 104 (the custom type);
  - the RFH token 24 and the source URL 31;
  - `CF_LOCALE`, `CF_TEXT`, `CF_OEMTEXT`.

  Portable 2 formats, 244 B; preserve 5, 403 B. On the page's paste after a replay:
  - portable: "types: text/plain, text/html / custom: (none)";
  - preserve without the metadata: "… application/x-bc-test / custom: {"bc":"custom","at":1}".
- **An async write of a web custom format** (`navigator.clipboard.write` with `web application/x-bc-web`, the
  "web custom formats" of Chrome 104 and later; Edge first asked for the clipboard permission). 8 formats:
  - `Web Custom Format0` 19 (the data), `Web Custom Format Map` 45 (which format holds which type);
  - `CF_UNICODETEXT` 28;
  - the RFH token, the source URL, `CF_LOCALE`, `CF_TEXT`, `CF_OEMTEXT`.

  Portable 1 format, 28 B; preserve 5, 147 B. On the page's async read after a replay:
  - portable: the text only;
  - preserve without the metadata: "web application/x-bc-web = {"bc":"web custom"} | text/plain = BC-TEST async".

Web apps keep their own clipboard data this way (rich editors, design tools, spreadsheets in the browser)
**[docs: Chrome's web custom formats; inferred for which apps]**. Without the switch a paste from history gives them
plain text and HTML only.

### 2.8 File Explorer: a file, and a file inside a zip **[verified]**

**A file** (Ctrl+C on `BC-TEST explorer file.txt`). 13 formats: `DataObject`, `Shell IDList Array` 339,
`DataObjectAttributes` 12, `DataObjectAttributesRequiringElevation` 12, `Shell Object Offsets` 8,
`Preferred DropEffect` 4, `AsyncFlag` 4, `CF_HDROP` 96, `FileName` 24, `FileContents` (a stream: no HGLOBAL, so it reads
as a marker), `FileNameW` 74, `FileGroupDescriptorW` 596, `Ole Private Data` 648. Portable 2 formats, 100 B; preserve
12, 1,825 B. Both pasted the file into an empty folder: the switch adds nothing a file paste uses here.

**A file inside a zip** (Ctrl+C in the zip's folder view). 6 formats: `DataObject`, `Shell IDList Array` 437,
`FileGroupDescriptorW` 596, `FileContents` (stream), `AsyncFlag`, `Ole Private Data` 312. Portable 0 formats; preserve
5, 1,357 B. **BetterClipboard recorded nothing, in either mode:** no text, no file list, no picture, so the classifier
returns nothing. The file's bytes are only reachable through OLE (`IDataObject::GetData` with `FileContents` and an
index), which BetterClipboard does not use. Outlook attachments and files on a phone (MTP) arrive the same way
**[inferred]**.

### 2.9 Office: Word, Excel, PowerPoint, Outlook **[docs/inferred]**

`docs/rich-previews.md` §2.4 has their formats from public dumps:
- Word: `Embed Source`, `Link Source`, `Object Descriptor`, RTF, HTML, the EMF;
- Excel: Biff12/8/5, `XML Spreadsheet`, `Csv`, SYLK, DIF, `Embed Source`, `Link Source`, `Hyperlink`, a bitmap and the
  EMF.

What matters for this switch, all unmeasured:
- **Excel's paste from a replay:** it most likely takes its own Biff12 or XML Spreadsheet (formulas and formats) when
  they are there, and HTML otherwise **[inferred]**.
- **`Embed Source` may be the whole workbook.** A Mac clipboard manager found Excel's `Embed Source` to be "a workbook
  zip", and that putting it back made Excel embed an object instead of pasting cells (ClipFlow, §11). On Windows that
  would mean:
  - a one-cell copy from a large workbook stores the whole workbook with the switch on;
  - a paste into Word could become an embedded object **[inferred]**.
- **Excel draws its range's picture** (`CF_BITMAP`, from which Windows makes the DIB BetterClipboard stores) **when
  asked, on its UI thread** **[inferred]**. The owner's history shows what that costs with the switch off (§3).
- `Link Source` and `ObjectLink` describe a link back to the source document. Replayed, they may offer *Paste Link* to
  a file that has moved since **[inferred]**.

---

## 3. The owner's history (content-free) **[verified]**

4,431 entries, read through `bclip list --json` on 2026-12-05:
- **Kinds:** text 3,140, rich text 789, link 329, image 159, files 14.
- **Formats** (entries holding each): `CF_UNICODETEXT` 4,258, `HTML Format` 830, `PNG` 138, `CF_DIBV5` 138,
  `Rich Text Format` 48, `CF_DIB` 37, `UniformResourceLocatorW` 20, `CF_HDROP` 14, `Preferred DropEffect` 11. **No
  app-specific format at all**: the owner has the switch off.
- **Sources by size:**

  | Source | Entries | Size |
  |---|---|---|
  | ShareX | 131 | 344 MB |
  | Google Chrome | 1,221 | 156.9 MB |
  | **Microsoft Excel** | **11** | **103.9 MB** |
  | Notepad++ | 295 | 44.6 MB |
  | Agentmaster | 425 | 38.3 MB |
  | Word | 29 | 15.1 MB |
  | Photos | 3 | 14.8 MB |
  | Firefox | 198 | 12.6 MB |
  | Rider | 19 | 3.6 MB |
  | Windows PowerShell | 1,374 | 1.1 MB |
  | VS Code | 74 | 0.2 MB |
- **The 11 Excel entries are text with a picture:** all 11 hold `HTML Format`, `CF_UNICODETEXT`, `Rich Text Format` and
  `CF_DIB`, about 9.4 MB each, with the switch off. They are the only text entries in the history that carry a picture.
  The picture is most of the size **[inferred]**. Excel rendered it for BetterClipboard at each copy.

What the switch would add for this owner, by source:
- **Chrome (1,221) and VS Code (74):** the web custom data, small. VS Code's whole-line pastes would work.
- **Notepad++ (295):** the 1-byte column marker. The line marker is lost either way (§2.1).
- **Excel and Word:** their native formats, of unknown size until §9's check runs.

---

## 4. What reading costs, and who pays **[verified unless marked]**

- **The clipboard is open for the whole read.** No other app can paste or copy until BetterClipboard closes it (§2.4: a
  Notepad++ paste did nothing). The class comment of `ClipboardReader` says so: "other apps cannot copy or paste
  meanwhile".
- **Delayed rendering makes the read the producer's work.** LibreOffice renders everything on request, so asking for a
  format costs Calc its render: 61.7 ms for a 3×3 range's ODF, 20.8 s for a 20,000-row range's bitmap. Apps that place
  their data at once cost nothing: Notepad++, Chromium and Explorer answered in 0–2 ms.
- **The size is known only after the render.** A format over the remaining budget is rendered and then refused
  (§2.4: three formats, 41.7 s).
- **What is rendered stays rendered.** Windows keeps every rendered format on the clipboard until the next copy (§2.6),
  so a full read of the large range left about 163 MB in the clipboard's memory **[inferred from the totals]**.
- **Pause and ignored apps pay too:** they are applied after the read (§1.2). A paused BetterClipboard still renders a
  large Calc copy, and an ignored password manager's copy is read into BetterClipboard's memory before it is dropped
  (the privacy markers, by contrast, are checked first).
- **The read runs on the clipboard thread,** which also answers the next change notifications. While a 71-s read runs,
  later copies queue, and only the newest state is read afterwards; the rest count as superseded (`CLAUDE.md` §1.9,
  §2.3) **[inferred for this case]**.
- **The switch multiplies all of it.** For the large range it took the hold from 43.6 s to 71.5 s, and the bytes asked
  from 79 MB to 163 MB.

---

## 5. What is missing

1. **Editor markers are never kept** (§2.1). Notepad++'s line paste from history breaks in both modes, and its column
   paste works only through the Borland byte. Visual Studio's own line tag is probably a marker too **[inferred]**.
2. **Tiny formats with real meaning are lost while the switch is off,** which is the default: the Borland byte (1 B),
   Chromium's web custom data (VS Code's `isFromEmptySelection`, a page's own types), the async clipboard's web formats
   (§2.1, §2.2, §2.7). They are a few hundred bytes. The switch is all or nothing, so getting them means taking every
   picture and OLE format too.
3. **The cost is blind** (§4): every format is rendered before its size is known, the whole read holds the clipboard,
   and pictures of copied text are rendered even with the switch off. The owner's Excel copies average 9.4 MB, and the
   large Calc range cost 43.6 s with the switch off.
4. **Duplicates are stored twice:** `Windows Bitmap` (the DIB plus a file header), LibreOffice's second RTF (identical
   in Calc, not in Writer) and second HTML.
5. **Bookkeeping and metadata are stored** (`DataObject`, `Ole Private Data`, `AsyncFlag`, `Shell Object Offsets`, the
   Chromium RFH token and source URL). No paste in §2 needed them. `DataObject` replays a dead window handle.
6. ***Record images* off leaks pictures with the switch on:** only the four standard picture names are skipped. The
   same Calc range copied again with images off still stored `Windows Bitmap`, `GDIMetaFile` and the SVG (58,329 B).
7. **Privacy:**
   - `Link` (LibreOffice) stores the source document's path;
   - the Chromium source URL stores the page's address, or VS Code's install path with the user name;
   - Explorer's `FileName`/`FileNameW` repeat what the file list already holds (no news there).
   None of them helps a paste.
8. **Virtual files are not recorded at all** (§2.8), in either mode.
9. **The enhanced metafile is never kept**, the vector picture Office and LibreOffice give of a selection (4.9 KB in
   10 ms for the 3×3 range; 0.6 MB in 55 ms for the large one).
10. **`CF_LOCALE` is dropped.** That is harmless for Unicode text; it only matters to apps that read `CF_TEXT` in a
    code page.
11. **Pause and ignored apps are applied after the read** (§1.2): wasted renders, and an ignored app's data in memory.
12. **Paste writes everything eagerly:** a big entry's formats are read from the store and copied into the clipboard
    before the Ctrl+V ("formats 505 ms" for 32.5 MB). Nothing is rendered on request.
13. **The words promise more than it does:** "pixel-perfect pastes", while markers, the EMF and virtual files are
    lost. "Office, IDEs, design tools" names the apps; Office is the one never measured.
14. **No test covers pass 2**, the switch, or a paste of app-specific formats.

---

## 6. How it could be right (a proposal, nothing built)

In order of value for effort.

**A. Keep a short list of small semantic formats in both modes.** A list by exact name, each up to a cap (say 64 KB):
- `Borland IDE Block Type`;
- `Chromium Web Custom MIME Data Format`;
- `Web Custom Format Map` with its `Web Custom Format0…N`;
- Firefox's `application/x-moz-custom-clipdata` **[inferred]**;
- whatever §9's check finds small and meaningful.

Effect: VS Code's whole-line paste, Notepad++'s column paste and a page's own data come back from history with the
switch off, for a few hundred bytes per copy. These formats render in under a millisecond.

**B. Record editor markers and give them back.** For a short list of marker names only (`MSDEVColumnSelect`,
`MSDEVLineSelect`, `VisualStudioEditorOperationsLineCutCopyClipboardTag`):
- **Store** the marker as present, with no data (a zero-length row with a flag).
- **Paste:** `WriteCore` places it with `SetClipboardData(id, NULL)` from BetterClipboard's own clipboard window,
  exactly as Scintilla does.
- **Rendering:** that window answers `WM_RENDERFORMAT` for a marker by placing nothing, as Scintilla's does, and lets
  markers vanish at exit (`WM_RENDERALLFORMATS`), as Notepad++'s do.
- **Never generic:** `FileContents` and other OLE stream formats also answer 0 to `GetClipboardData`, but they mean
  "ask the data object", and a marker in their place would break pastes.

Effect: Notepad++'s line and column pastes from history behave as in Notepad++ (§2.1's replays prove both).

**C. Read less, and earlier** (both modes).
1. **Decide pause and ignored apps before opening the clipboard.** The app is known at the notification, so nothing is
   rendered or read for a copy that will be dropped. The monitor's accounting then needs a counter for these.
2. **No forced picture of copied text,** an owner decision (§8).
   - When a copy has text and the app is one that pictures its selection (Excel, Calc, OneNote, PowerPoint), do not
     ask for its bitmap, PNG, SVG or metafile.
   - Ditto ships this as an option, "Ignore CF_DIB when a clip is detected as text content", with "excel.exe;
     onenote.exe; powerpnt.exe" recommended. It checks before asking for the format, so nothing is rendered.
   - For the large range it would cut the switch-off hold from 43.6 s to about 3.3 s (text 0.2 s, HTML 2.5 s, RTF
     0.5 s), and the owner's Excel entries from about 9.4 MB each to their text, HTML and RTF. With the switch on, the
     71.5-s hold would drop to about 9.5 s (the pictures' 61 s left out).
3. **A time budget:** once the read has taken longer than about 2 s, ask for no more pass-2 formats, and log what was
   left out.
4. **Shorter holds:** read pass 2 one format per open. Close the clipboard after pass 1, then reopen for each further
   format while `GetClipboardSequenceNumber` is unchanged, and stop as soon as it changes. Other apps' copies and
   pastes then get in between formats instead of waiting for all of them **[inferred]**.

**D. Store no duplicates or bookkeeping, and let *Record images* mean every picture.**
- Never keep the OLE bookkeeping (`DataObject`, `Ole Private Data`, `OleClipboardPersistOnFlush`), the shell's
  (`AsyncFlag`, `Shell Object Offsets`, drag-and-drop formats) or Chromium's source URL and RFH token. Replays worked
  without them (§2.3, §2.2, §2.7).
- Keep a format whose bytes equal one already kept as an alias, not a second copy: compare bytes, not names, because
  LibreOffice's second RTF equals the first in Calc but not in Writer.
- `Windows Bitmap` is the DIB with a 14-byte file header **[inferred from sizes]**: rebuild it at paste instead of
  storing it.
- *Record images* off skips every picture class: `Windows Bitmap`, `GDIMetaFile`, `image/*`, JFIF, GIF, Office Art.
- Effect on the 3×3 range: 100,601 → about 60 KB. On Draw: 561,676 → about 315 KB; the smallest working set measured
  was 266 KB.

**E. The switch itself,** an owner decision (§8): keep one switch, made cheap by A to D; or let it apply only to a list
of apps (like *Ignored apps*); or give it a size limit per format. In every case, honest words (I).

**F. Big formats rendered at paste.** Place formats over a threshold with a NULL handle and render them from the store
on `WM_RENDERFORMAT`. The paste then needs only the small formats before its Ctrl+V. Costs and risks:
- an app that asks for every format still waits for them;
- at BetterClipboard's exit, `WM_RENDERALLFORMATS` must render them or let them go;
- the paste's careful timing (`CLAUDE.md` §2.52, §2.54) gains a renderer on the monitor thread.

**G. Virtual files.** Read `FileGroupDescriptorW` and each `FileContents` through OLE on the clipboard thread (an STA):
`OleGetClipboard`, then `IDataObject::GetData` with the file's index. Store them as a new kind. Paste them back as a
file list of temp copies, or as virtual files again. Today such copies vanish from history (§2.8).

**H. The enhanced metafile,** optionally: read it with `GetEnhMetaFileBits` and write it with `SetEnhMetaFileBits`. It is
cheap for LibreOffice (§2.3, §2.4); its cost for Office is unknown until §9's check runs.

**I. Words and tests.**
- **The card,** for example: "Also keep each app's own formats, so pasting into the same app keeps what only it
  understands: formulas, shapes, styles. Uses more disk space, and makes some apps slower to copy."
- **Tests in the private window station:**
  - a producer that places a private format, a marker, a delayed format and one over the budget;
  - the read in both modes;
  - `ReplayFormats` with private formats and markers;
  - a paste end to end.

---

## 7. Decided by Claude, for this report

- The classes and the treatment rules in the probe follow the code exactly (`ClipboardReader`, `ClipFormatNames`,
  `ClipboardFormatRegistry`), so `--replay --only @bc-preserve` writes what BetterClipboard's paste writes today.
- "Needed" means: the paste in the app that copied came out the same as the app's own paste.
- Office was left to the owner's check (§9).

---

## 8. Decisions for the owner

1. **What to build first** among A to I. Recommended: A and B (small, and they fix pastes in the default mode), with
   C1 and D (cheaper and more private at once).
2. **A picture next to copied text** (C2):
   - keep it, as today;
   - skip it for a list of apps, Ditto's way;
   - or skip it always when the copy has text.
3. **The switch** (E): one switch made cheap; per app; or per size.
4. **The Office check** (§9): run it on the owner's PC, or leave Office unmeasured.

Asked on 2026-12-05 in one question form, which timed out after 24 hours unsubmitted:
- **Question 1:** the owner had ticked A+B and C+D.
- **Questions 2 to 4:** no answer.

---

## 9. Live check on the owner's PC (Word, Excel, PowerPoint, Outlook)

```bash
dotnet run tools/probes/probe_app_formats.cs -- --describe
```

Run it right after a copy in each app. Useful copies:
- a few cells in Excel, then one cell in a large workbook (to see whether `Embed Source` is the whole workbook);
- a paragraph with a picture and a table in Word;
- a shape or a slide in PowerPoint;
- part of an e-mail in Outlook.

What it does:
- **It prints** format names, ids, sizes and render times only, and **writes nothing** without `--save`.
- **It holds the clipboard while it reads,** and asks the app for every format, as BetterClipboard does with the switch
  on. Keep the copies small: a large Excel range can freeze Excel while it renders.
- BetterClipboard's own read comes first. With the switch off, the app-specific formats are still unrendered when the
  probe asks for them, so their render times show.
- A replay test needs a BC-TEST document: `--describe --save DIR`, then `--replay DIR --only '@bc-portable'` or
  `'@bc-preserve'`, and a paste into the same app. Each replay puts its copy on the real clipboard, and so into the
  history.

---

## 10. Found on the way

- **A marker reads exactly like an OLE stream format.** Both are listed by `EnumClipboardFormats`, and both answer 0
  to `GetClipboardData` (`MSDEVLineSelect`, Explorer's `FileContents`). Only a list of names tells them apart, which B
  relies on.
- **LibreOffice answers the clipboard on its own thread** (Calc stayed responsive through a 71-s read); its second RTF
  and HTML are separate exports, not copies (Writer's RTFs differ by 202 bytes).
- **Edge under Playwright refuses `file:` pages:** the test page was served from an `HttpListener` on localhost.
- **LibreOffice keeps a saved document locked** while it is open: the `.odt` files were copied before reading.
- **LibreOffice reuses window titles** ("Untitled 4" in several windows): waiting for a window by title is unreliable;
  list the windows instead.
- **A replay is a copy:** the running BetterClipboard recorded each replay as a new entry, with the probe as its source.
- **PowerShell eats a bare `@name`** (splatting): quote the probe's classes, `'@bc-preserve'`.

---

## 11. Sources

- `SetClipboardData` (a NULL handle means delayed rendering; `WM_RENDERFORMAT`):
  https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setclipboarddata (read 2026-12-05)
- Chrome's web custom formats for the async clipboard API:
  https://developer.chrome.com/blog/web-custom-formats-for-the-async-clipboard-api (read 2026-12-05)
- Excel's `Embed Source` as a workbook, and what replaying it does (a Mac clipboard manager):
  https://github.com/FOREST227/ClipFlow/pull/34 (read 2026-12-05)
- Ditto's "Ignore CF_DIB when a clip is detected as text content": `refs/Ditto/src/AdvGeneral.cpp`, `Clip.cpp`
  (`sabrogden/Ditto` at `a80fd35`, GPL-3.0, read for the idea only)
- Office format dumps: `docs/rich-previews.md` §11
