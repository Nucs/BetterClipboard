# The What's new window: its content, its pictures, and what a release adds

After every update BetterClipboard opens a window that shows what the new version brought (CLAUDE.md §2.96): a row of tiles, one
story per feature with moving pictures, the fixes, and the versions before. It opens once, at the next pause of somebody who is
there, beside their work and without the keyboard. The tray menu and Settings › Updates › *What's new* open it at any time.

Everything it shows is data. A release adds files, no code.

## What a release adds

| File | What it holds |
|---|---|
| `src/BetterClipboard.Core/WhatsNew/Content/<version>.json` | The words in English, the scenes, the pictures' sizes, the day of the release |
| `src/BetterClipboard.Core/WhatsNew/Content/<version>.<language>.json` | English text → translation, for `zh-Hans`, `ru`, `es` and `he` |
| `src/BetterClipboard.App/Assets/WhatsNew/<version>/<name>.png` | The pictures, one dark set in English |

1. **The words.** Take the release notes' paragraphs: the bold lead-in is a feature's `title`, the paragraph its `text`, and
   `summary` is a sentence or two for the tile, at most 122 characters in every language. What deserves no picture goes under
   `also`, the fixes under `fixes` in the notes' groups. The first feature gets the large tile: the one people notice most.
2. **The scenes** (below): at least one per feature. A feature that cannot be photographed gets a `sign`.
3. **The pictures** (below).
4. **The translations.** Every English text is a key. A missing one fails the tests and would show in English.
5. **The day.** Leave out `date` while the version is in the making; write it before the tag. `release_notes.py check` and the
   release job refuse a version without content or without its day.
6. **Old versions.** Keep the last four or so: their pictures are in every download. Removing one means removing its content files
   and its folder of pictures, nothing else: every update takes the pictures out of the user's copy too, a portable one included.

`WhatsNewContentTests` check a version by itself: every text is translated and keeps its markup, a link names a setting that exists,
every picture is there in the shape its scenes count on, nothing in a scene lies outside its picture or its time.

### The words' markup

The release notes' Markdown: `**bold**`, `*a setting's name*`, `` `a key or command` ``. A link into Settings is
`[Settings › Panel › Card titles](https://settings/Card%20titles)`, with the card's English title as its path; it never leaves the
app. `action` is the button under a story: `panel` opens the panel, `settings` opens Settings (at `card`, a card's English title),
`none` leaves it out.

"Shift+click" and "Notepad++" stay on one line by themselves: the app glues every plus sign to its word. Write them as they are.

### Scenes

All times are in milliseconds, all sizes and places in DIPs. A picture is drawn at the size the content file's `pictures` give it,
whatever the file's own resolution: photos are taken at 200 %, so they stay sharp on every screen.

| `kind` | Shows | Its own members |
|---|---|---|
| `clip` | Pictures on a surface, a camera over it, a mouse pointer: a recording made of still pictures | `size`, `layers`, `pointer`, `camera`, `closeUp`, `captions` |
| `looks` | One window in several looks, one fading into the next, with their names beside it | `looks` (`picture`, `name`, `pointer`, `top`), `closeUpTop` |
| `window` | One window, whole or rolling, or a second picture fading over it | `picture`, `then`, `thenFrom`, `largest`, `closeUp` |
| `grid` | Parts of pictures side by side, each under its name | `cellSize`, `cells` |
| `sign` | A glyph in circles, for what has no picture | `glyph` |

- Every scene has a `caption`, a `length` and a `still`: the one moment that says what it is about. A scene that does not play
  stands there, and all of them do while Windows' animations are off.
- `camera` and `closeUp` are keyframes of `[time, left, top, width]`: the corner of what is seen, and how much of the width must be
  in sight. `closeUp` is the camera of a tile, which is too small for a whole window.
- A layer can come and go (`from`, `to`, `fade`, `opacity`), follow the pointer (`follows`), or be a `window` that gets Windows 11's
  round corners, edge and shadow: a test desktop has no graphics card and draws none of them.
- Prefer small patches over whole pictures: four cards chosen one after the other are one panel and three patches.

## Taking the pictures

In a disposable Windows desktop (skill `claude-desktops`), never on a PC that somebody uses, with the demo data of the README's
photos.

1. A desktop of 3840 × 2160 at 200 % (`python dpi.py 200`, in `tools/whats-new`), Windows' dark theme and its dark bloom wallpaper.
2. In the desktop: the builds in `C:\apps\<version>`, the published `tools/readme/seed-demo.cs` in `C:\apps\seed`, and
   `tools/whats-new/photo.py`, `photos.json` and `chat.html` with `tools/readme/demo-data.zip` in one folder.
3. `photo.py take 0.2.17`: every photo by its recipe in `photos.json`, into `Z:\photos`. Start it with the desktop's `launch`, its
   output in a file: it runs for minutes. A new version adds its recipes; one that changes the history, or counts on a card's place,
   loads the demo history anew first (`"fresh": true`), so that every run photographs the same.
4. On the PC, with the photos fetched: `python tools/whats-new/make_pictures.py --photos FOLDER --version 0.2.17`. It cuts the
   pictures out, writes them beside the program and prints the sizes the content file needs. A new version adds its cuts there.
5. Look at every scene in the window itself, at 100 % and at 200 %, in the tile and in the story.

### Pictures in another language

`<name>.<language>.png` beside `<name>.png` is shown where the interface has that language; every other reader keeps the English one.
So languages can come one by one, and picture by picture. Take the photos with `InterfaceLanguage` set to the language (the recipes'
places move with the length of the words: check each), and run `make_pictures.py` with `--language ru`.
