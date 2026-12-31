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
| `src/BetterClipboard.App/Assets/WhatsNew/<version>/<name>.<language>.over.png` | What a language changes in that picture (below) |

1. **The words.** Take the release notes' paragraphs: the bold lead-in is a feature's `title`, the paragraph its `text`, and
   `summary` is a sentence or two for the tile, at most 122 characters in every language. What deserves no picture goes under
   `also`, the fixes under `fixes` in the notes' groups. The first feature gets the large tile: the one people notice most.
2. **The scenes** (below): at least one per feature. A feature that cannot be photographed gets a `sign`.
3. **The pictures** (below).
4. **The translations.** Every English text is a key. A missing one fails the tests and would show in English.
5. **The day.** Leave out `date` while the version is in the making; write it before the tag. `release_notes.py check` and the
   release job refuse a version without content or without its day, and with its day the tests want its pictures in every language.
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

### The window in English

Where BetterClipboard speaks another language, a button at the foot of the window's list shows all of it in English, and back: the
words, the pictures, the dates, the title. No text in the window may take the interface's language, then: in code every text is asked
for with one (`UiText.Translate("Pause", language)`), and the markup has none (`{loc:Tr}` is the interface's). `WhatsNewLanguageTests`
name what forgets it.

Look at a new version both ways: press the button at the top of its page and in the middle of a story. The place, the picture and its
moment stay, so whatever moves is a difference between the two languages.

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
  stands there: every small tile until the mouse comes, and all of them while Windows' animations are off. Choose a moment when
  nothing is on its way, whatever the window's size: in the middle of a move letters are blurred (`Still_FindsTheSceneAtRest`).
- `camera` and `closeUp` are keyframes of `[time, left, top, width]`: the corner of what is seen, and how much of the width must be
  in sight. `closeUp` is the camera of a tile, which is too small for a whole window. In the window as it opens a story's picture is
  788 wide and the large tile's 536: ask for no more than that, or for clearly more. At 97 % nobody sees the size, only that the
  letters are soft. The pictures are made for the camera's closest look, so another place where it rests asks for the same width or
  for at least a quarter more (`Camera_IsNeverNearlyAtFullSize`). Then look at the picture's four edges, in the story and in the
  tile: a card that loses its last few pixels, or a title bar cut in two (`Camera_CutsNoTitleBar`), looks like a mistake.
- Write the camera for what the scene is about, and leave the pointer to it. How much is in sight besides depends on the window's
  width and on the tile, so the camera goes by itself where something would happen outside (`SceneMotion.Look`): it is at a click a
  quarter of a second before and after it, and goes along with the hand that drags a card, all of the card in sight. A look whose
  `pointer` would be cut off rolls up to it; only a tile stays at its `closeUpTop`. `Pointer_IsInSightWhereItActs` looks into every
  window from 500 to 2,600 DIPs.
- A layer can come and go (`from`, `to`, `fade`, `opacity`), follow the pointer (`follows`), or be a `window` that gets Windows 11's
  round corners, edge and shadow: a test desktop has no graphics card and draws none of them.
- Prefer small patches over whole pictures: four cards chosen one after the other are one panel and three patches. Let a patch end
  where every language has nothing but the ground: Chinese characters and a Spanish "j" reach lower than "4 selected" does. It may lie
  anywhere: all of a clip's pictures are made for the screen's pixels as if they were one (`PictureSampler`).
- `pathIn` in a clip's `pointer` moves the pointer in one language's pictures: its keyframes replace those of the same time. A button
  stands elsewhere when the words on it and beside it are longer, and the pointer would click its neighbor.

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

`<name>.<language>.over.png` beside `<name>.png` holds only what differs from the English picture. Where the interface has that
language the window lays it over the English one, pixel for pixel, before it scales anything: nothing is lost, and the file has about
a tenth of a whole picture's weight. Most of it is gray letters on a few grounds, so where 256 colors are enough the file has a table
of them and one byte per pixel. A picture with transparent parts comes whole, as `<name>.<language>.png`.

Languages can come one by one while a version is in the making (until then a language shows the English ones), but a language gets all
of a version's pictures or none: a clip made of both would change its language halfway. A version with its day has them in every
language (`Pictures_OfALanguageAreAllThereOrNone`). `sameInEveryLanguage` in the content file names the pictures that need no second
file: the desk, and windows of File Explorer, which speak Windows' language (a test desktop's is English) and not BetterClipboard's.

1. In the desktop: `photo.py --language ru take 0.2.17`. BetterClipboard and the chat page speak Russian then, and the photos go into
   `Z:\photos\ru`. One recipe serves every language, so no step may count on a place that depends on words:
   - `clickon:First_line` clicks a control by its English words. They are looked up in the catalogs inside the build that runs, so an
     older version's recipe keeps its own words. Where the control stood goes into `places.json` beside the photos.
   - `bring:First_line@535` scrolls a page until that control begins 535 DIPs below the window's upper edge. The wheel stops where the
     words above leave the page, elsewhere in every language.
   - Or a key: Enter pastes the chosen cards.
2. On the PC: `python tools/whats-new/make_pictures.py --photos FOLDER --version 0.2.17 --language ru`, after the English pictures.
   Every language's have the same sizes and places. What longer words move is looked for in each photo: the label beside a dragged
   card, the group of Settings' card, a card's lower edge (its rows too many go out of its padding). A pointer that misses its button
   is printed with the places to write into `pathIn`; a new clip's clicks join `CLICKS` there.
3. Look at every scene in that language, in the tile and in the story. BetterClipboard's own windows keep their layout in Hebrew, but
   another program's page turns around (the chat), so the camera has to show both of its sides.

Two things come from the desktop and not from a recipe:

- After some hours a test desktop writes "Activate Windows" into the lower right corner of the screen, over a notification too.
  Restart it before such a photo, and look at the corner.
- Windows' own notifications, and BetterClipboard up to 0.2.15, take the font of Chinese characters from Windows' languages: on an
  English desktop some characters come out in another font than their neighbors. For these photos put Chinese first and restart
  (`Set-WinUserLanguageList zh-Hans-CN,en-US -Force`), and English again afterwards.

**An English picture that is made anew** takes the ground from under the languages' files: laid over another picture, they would show
the words of both. Each notes the picture it was made for (its SHA-256), the script and `Overlays_BelongToTheirEnglishPicture` name
those that no longer fit, and every language has to be made again from its photos. So take the English ones first, and change nothing
in them afterwards.

Four versions' pictures are some 12 MB of every download, and 4 MB of these are the four languages. `Pictures_StayLight` keeps all
pictures together below 20 MB: the Chocolatey package holds the program for two processors and so every picture twice, and its
Community Repository takes no package over 150 MB. When a new version meets that limit, the oldest version is the first that can go.
