# Localization: how BetterClipboard speaks more than one language

BetterClipboard ships every interface language inside one build: there is no "Chinese build", no language pack to
download, and no language file next to the program that a copy could lose. This page is for anyone who adds a
language, fixes a translation, or adds a new piece of UI text.

The first version came from [pull request #1](https://github.com/Nucs/BetterClipboard/pull/1) by Johnson-Tang2019
(Simplified Chinese); the language picker, the flags, the English-only rules for logs and `bclip`, the English-text
keys, plurals and partial languages came after it. Russian, Spanish and Hebrew, a description for translators on every
English row, and right-to-left text in the left-to-right windows came on 2026-11-09.

## What the user sees

- **A start asks until a language is chosen.** On the app's first start, and on the first start after an update from a
  version that never asked, a small window lists every offered language as *own name · flag · English name*
  (`简体中文 · 🇨🇳 · Chinese (Simplified)`), with the one that fits Windows' display language selected. The heading
  switches to the language under the selection. A green check (or `Enter`, `Esc`, a double click, or closing the
  window) keeps the selection. The picker runs before any other window exists, so the whole app opens in that language
  at once.
- **Settings › App › Language** changes it later: *Use Windows setting* (with the flag and name of the language it picks
  now) or any offered language, each with its flag. The closed box shows the language in effect with its flag, and a
  dimmed "· Windows setting" after it while BetterClipboard follows Windows ("🇺🇸 English · Windows setting",
  "🇨🇳 简体中文"). The choice is saved at once; a **Restart now** button appears next to the list while
  the chosen language differs from the one on screen, and restarts BetterClipboard (the new process waits for the old
  one, then opens Settings in the new language). Windows read their labels when they are built, so a restart is what
  applies a language everywhere at once.
- **Who is asked:** every start until the language question is answered. The answer is `AppSettings.LanguageChosen`,
  which the picker sets whichever way it closes, and so does a change in *Settings › App › Language* (*Use Windows
  setting* included). Since 2026-11-09:
  - a first start is asked, also when the installer wrote `settings.json` before it (`-Hotkey`, `-NoUpdateCheck`):
    such a file names no language;
  - so is the first start after an update from a version that never asked: 0.2.9 and older, which have no languages,
    and the development builds of 2026-11-08 and 2026-11-09, which asked only in a data folder without a history;
  - a start whose settings name a language is never asked: an administrator's pre-seeded `settings.json`, and every
    user who answered the earlier builds' picker (it saved an explicit language). To pre-seed "follow Windows"
    without the picker, write `"InterfaceLanguage": "system"` with `"LanguageChosen": true`;
  - an exit from the tray while the picker is open saves nothing, so the next start asks again;
  - a user who goes back to 0.2.9 loses the answer (0.2.9 drops the members it does not know when it saves its
    settings) and is asked once more after updating again.

  `LanguageChoice.ShouldAsk` is the rule; the history store only words the log line ("Interface language chosen at
  the first start" or "… at a start with a history already kept").
- **A language may be partly translated.** Every string a catalog lacks shows in English. A language that lacks more
  than one string in ten is not offered at all (not in the picker, not in Settings, not picked for Windows' language),
  so a half-done translation can be merged without putting half-English screens in front of people. No percentage is
  ever shown.

## Where the text lives

```text
src/BetterClipboard.Core/Localization/
├── en.json            the English catalog: the list of every UI string, each row with its description
├── zh-Hans.json       one catalog per language, named by its tag
├── ru.json, es.json   (Russian, Spanish)
├── he.json            (Hebrew: "direction": "rtl")
├── Flags/us.svg       the flags the catalogs name (drawn by tools/make_flags.py)
├── Flags/cn.svg, ru.svg, es.svg, il.svg
├── UiText.cs          finds the catalogs, picks the language, looks strings up, words plurals, embeds right-to-left text
├── UiLanguage.cs      one language: names, flag, plural rules, strings, the name its windows give their text
├── PluralRules.cs     CLDR's plural rules: which form a count takes
└── LanguageChoice.cs  when a start asks, and what it suggests
```

All of `Localization/*.json` and `Localization/Flags/*.svg` are embedded resources of `BetterClipboard.Core.dll`
(see `BetterClipboard.Core.csproj`). `UiText` finds every catalog by its resource name when it is first used.

A catalog is one JSON object:

```json
{
  "$language": {
    "name": "简体中文",
    "englishName": "Chinese (Simplified)",
    "flag": "cn",
    "alsoFor": [ "zh" ],
    "plurals": { "other": "@integer 0~15, 100, 1000, … @decimal 0.0~1.5, …" }
  },
  "$review": [ "Restart now" ],
  "Choose your language": "选择语言",
  "{0:N0} items#other": "{0:N0} 项",
  "…": "…"
}
```

- **`$language`** is the header: the language's own name, its English name, its flag (the lowercase two-letter country
  code that names `Flags/{flag}.svg`), optionally `alsoFor` (Windows display-language names that pick this catalog by
  their exact name: `zh` for `zh-Hans`), optionally `direction` (`"rtl"` for a language written right to left, below;
  `"ltr"` or nothing for every other, and any other value makes the app leave the catalog out), and `plurals` (below).
  Other `$` properties are reserved and skipped.
- **`$review`** lists translations whose English changed since they were written (`catalog.py rename` adds them, a
  reviewer clears them with `catalog.py reviewed`). The app uses them meanwhile; the list is for people.
- **Every other property is one UI string, keyed by its English text.** `en.json` maps each text to itself: it is the
  list of every string, which the tests check against the code and which says how much of each language is translated.
- **Plural strings** have one key per form: the English *other* form, `#`, and the CLDR category
  (`{0:N0} items#one`, `{0:N0} items#few`). `en.json` holds English's `#one` and `#other`; each other catalog holds the
  forms its own `plurals` name, always including `#other`.
- **Hash keys** (`T` plus the first 12 hex digits of the SHA-256 of the English text) are allowed for a text better
  kept out of the code: one XAML cannot quote (it holds both kinds of quote mark, a backslash or a brace) or a very long
  one. `en.json` maps the hash key to the English text.

**The What's new window tells each version's news from files of their own**, since they go again some versions later:
`src/BetterClipboard.Core/WhatsNew/Content/<version>.json` has them in English, `<version>.<tag>.json` beside it maps each
English text to its translation (`docs/whats-new.md`). The window's buttons and headings ("More details", "Keep scrolling
for {0}") are rows of the catalogs like every other text.

## Descriptions for translators

Every row of `en.json` ends with a `//` comment: the string's description, written from the code that shows it.

```json
  "Add to {0}": "Add to {0}", // Card menu: adds the card to a group. {0} = the group's name (the user's own words).
```

- **What a description says:** where the string shows (a menu item, a Settings card's status line, a tooltip), what
  each `{0}` holds and in which language it arrives (a name stays as the user wrote it; a status may be Windows'
  English), how much room there is (a placeholder, a button, a tab label), and which words to keep (product names,
  key names). A string that is only part of a sentence says which sentence and what comes before or after it.
- **A plural string is described once:** its `#one` row carries the description (plus "This row: the form for a count
  of 1."), its `#other` row a fixed note. A translation's own forms (`#few`, `#many`) need no description.
- **Only `en.json` carries descriptions;** the translations are plain. The loader skips comments
  (`UiText.CatalogParseOptions`), so the app never reads them.
- **Kept complete:** `catalog.py check` fails on a row without a description, and so does
  `LocalizationTests.EnglishCatalog_EveryRowHasItsDescription` (a comment on a line of its own, which the tool's layout
  would drop, fails it too). `catalog.py add`, `add-file` and `add-plural` take the description with the string,
  `describe` changes one, `rename` and `remove` carry it along, and `missing` prints each missing string with it.

## How each language writes

What the shipped translations keep to, so that a new text looks like its neighbors. `TranslationWordingTests` fails on a
text that does not.

- **Quotation marks:** Chinese “ ”, Russian « » (with „ “ only inside them), Spanish “ ”, Hebrew " ".
- **Chinese has no spaces:** none behind a full stop, a comma or a colon (the sign is as wide as a character, half of it
  blank), none between two Chinese words. A space stands only beside a Latin word or a figure ("从 Windows 导入", "5 分钟前").
  - A text that takes a whole sentence in, or is put behind one, needs the space in English and must not keep it:
    `"{0} Updating downloads it from GitHub, …"` is `"{0}更新将从 GitHub 下载…"`.
  - A place takes no space either when Chinese words can go there. A time is "刚刚" as well as "5 分钟前", so it is set off
    with a sign (`"modified {0}"` is `"修改时间：{0}"`), and an app's name stands in “ ”: "PowerShell" or "命令提示符".
    A group's name is the exception: the user's own words, set off by a space on either side (`"在 {0} 中搜索…"`).
  - A count of what something holds never puts "中" (in) before "共" (altogether): 中共 is the Chinese Communist Party. It
    stood in the footer of every group until 2026-12-25. A sign or another verb does it: "工作：5 项", "历史中有 5 条命令".
- **One full stop at the end.** A value can bring one ("5 дек.", "4:00 p. m."), and then `UiText` leaves the sentence's own
  out. Write the sentence with its stop, whatever goes in.
- **Hebrew asks in the plural** ("לחצו", "בחרו"), which addresses anyone. The singular ("הדבק") is for a button or a menu
  item, where it names the command, as Windows writes it.
- **A text that takes another one in** is read with that one in its place. `"{0} as {1} writes them …"` is filled with
  "Reads C:\…\history.jsonl", and the Chinese said its verb in both halves until 2026-12-25: "reads reads C:\…". The
  description names the text that goes in.

## Right-to-left languages in left-to-right windows

Hebrew's catalog says `"direction": "rtl"`. The windows keep their left-to-right layout in every language: the owner's
choice, confirmed 2026-11-09 ("Keep left-to-right"). The text carries its direction instead.

- **Why the text needs it:** a left-to-right paragraph lays its runs out from the left. A Hebrew sentence with an English
  name in the middle ("… ב-Claude Code …") would show its Hebrew stretches in the wrong order around the name, a
  sentence that starts with a number ("5 פריטים") would read "items 5", and its final period would land at its start.
- **What the app does:** when it loads a right-to-left catalog, `UiText` wraps each translation that holds right-to-left
  text in a right-to-left embedding (U+202B before it, U+202C after it, both invisible). Inside, the sentence is
  ordered right to left as a whole, with English names and numbers in their places, while it stays aligned left like
  everything else. Every route to a string gets the wrapped text: XAML's labels, `Translate`, `Format`, `Plural`,
  `TranslateFormatted`.
- **What a translator does: write the text plainly,** with no direction marks. `catalog.py check` refuses embedding,
  override and isolate characters in any catalog. The one exception is a template with no letter of its own, such as
  `"{0} ({1})"`: a leading right-to-left mark (U+200F, which `catalog.py` writes as `\u200f`) asks for the embedding,
  so the phrase and its parenthesis are ordered right to left as one line.
- **Values without right-to-left text stay as they are:** the list separator `", "` (embedded, it would reorder English
  items in a list), the date patterns, PowerShell's name with its host.
- **Lines the code joins from pieces** (a card's caption "Notepad · 5 min ago · 3 lines") go through
  `UiText.JoinLine(" · ", parts)`: a plain join, except in a right-to-left language, where the whole line is embedded so
  it reads from its first piece, at the right. A list that goes into a template (`"In {0}"`) needs nothing more: the
  template's own embedding orders it. Typed into the code (`$"{name} · {count}"`) such a line stands from left to right in
  every language. Two Hebrew pieces read right all the same, so nobody notices; an English group name beside a Hebrew
  count did not (the tip of a group's icon, until 2026-12-25).
- **Whole sentences one behind the other** ("BetterClipboard 0.2.15 is available. You have 0.2.14.") go through
  `UiText.JoinSentences(sentences)`. It gives the line its direction in the same way, and puts a space between two
  sentences except behind a full-width sign: typed into the code, that space is a hole in Chinese.
- **Footgun: code that looks at a translation's first or last character sees the marks.** `UpdateText.AsSentence`
  skips them and puts its period inside the embedding; anything like it must too. A group's default name is its icon's
  translated name, which comes embedded: the store drops direction controls from every group name (`ClipStore`), so a
  name never turns the direction of the text it is set into.
- **Footgun: a piece cut out of a translation takes one mark along.** Settings' search names what a card was found by
  ("Also found as: …"): a word of a keyword list, a stretch of a long text. The last word of a Hebrew list carried the
  closing mark into that note, which ended the note's own embedding, and every name after it stood on the wrong side.
  A piece that goes into another sentence goes through `UiText.Piece`, which leaves the marks behind.
- **A picture's size** ("1920 × 1080") goes through `UiText.PixelSize(width, height)`, and no catalog text holds a "×". Two
  numbers with a sign between them follow the direction of the line: until 2026-12-25 a Hebrew card called a picture 320
  wide and 200 high "200 × 320", while Explorer, which marks its sizes too, said "320 x 200". Times, dates and versions
  need nothing: their signs hold the numbers together.
- **A line that two elements share** ("Clipboard" and "› Work" in the panel's header, a folder and " · modified 14:02" in
  the picture viewer) needs care with the separator between them. WinUI runs a text in the direction of its first letter,
  so a separator typed in front of a Hebrew word turns with it, to the far end, and the two elements touch; until
  2026-12-25 a group with a Hebrew name did that in the English interface too. Make the separator an element of its own,
  or give the text the window's order: `TextReadingOrder="UseFlowDirection"`.
- **Signs at the end of a word** ("Notepad++", "C#", "Ctrl+") would change sides in a right-to-left line, so `UiText` keeps
  them with their word (a left-to-right mark behind them). One "+" with a letter right behind it is left alone, whatever
  the letter's script: it joins a key and a word ("Ctrl+לחיצה", "Win+אות") and stands between the two. Until 2026-12-25 it
  was kept with the key and landed on the key's far side: "+Ctrl" and the word ran together.
- **Two names with only a sign between them run together.** Latin letters and the signs between them go from left to right
  as if they were one name, also where the sign parts the sentence: in "מגיע עם WinUI 3; BetterClipboard עצמו …" the two
  names changed places, a comma at a line's end stood in front of its name, and of `"FUZZ" (Alt+F)` the first quotation
  mark stayed behind alone (until 2026-12-30, in eleven texts). Write a Hebrew word between the two halves ("…, אבל
  BetterClipboard …"), no invisible mark. A value counts as a name: in `"{0}" ({1})` it is a file and its size. A list of
  names ("Ctrl, Alt או Win") reads from left to right on purpose, on one line. The What's new window's stories wrap at any
  width and have none ("של Pwsh, של Cmd ושל Everything"). `HebrewStrings_HaveAWordBetweenTwoNames` finds the first kind,
  `Hebrew_HasAWordBetweenTwoNames` both.
- **Windows' own message box is the exception** (`NativeMessageBox`, the box of a start that failed; the app has no
  other). Windows orders each line it wraps there on its own, so the embedding holds for the first line only, and in the
  lines after it names, numbers and full stops change places. The box is therefore asked to read right to left
  (`rightToLeft: UiText.Current.IsRightToLeft`), and Windows mirrors it, as it does for a Hebrew program. Words from
  outside the catalogs in it (Windows' or SQLite's) get a left-to-right mark (U+200E) on both sides of every word
  (`HistorySafetyText.StartFailed`), or the full stop of an English sentence would stand in front of its last line.
- **What stays left to right:** the layout (the tab strip's order, icons, buttons), the user's own copies (a copy is
  shown as it is: one that starts with Latin letters reads left to right), and text a paragraph of several lines
  shows aligned left, so its lines start ragged.
- **Hebrew prefixes before a name:** a template that sets a name or a product after a prefix letter writes it with a
  hyphen (`ב-{0}`, `ל-{0}`), the usual form before a name that may be English or Hebrew.

## The language a window names

XAML has one more word on every text: the `Language` of the element that shows it. WinUI picks the font of Chinese
characters by it and by nothing else, and screen readers pick their voice by it. An element that names none gets Windows'
first language. A Chinese interface on an English Windows was therefore drawn in a Japanese font (Yu Gothic UI), with a
Traditional Chinese one (Microsoft JhengHei UI) for the characters that font lacks: some characters in the Japanese
shape, two kinds of strokes within one word. That was so until 2026-12-25, in every version.

- **Every window names its language once,** in its constructor: `AppController.ApplyTextLanguage(Root)`. The name comes
  from `UiLanguage.TextLanguage`: the interface's own language (`zh-CN`, `ru-RU`), with Windows' region when Windows
  speaks the same one (`es-MX`, `zh-TW`).
- **The copies are texts of the window too.** On a Chinese, Japanese or Korean Windows an interface in another language
  keeps Windows' name, or every copied text would lose the right font. The other way round nothing changed: Chinese
  copies under an English interface on an English Windows are drawn as they always were. WinUI's copy of DirectWrite
  looks at one language only, so a list of two ("en, then zh-CN") does not help.
- **Footgun: a popup, a dialog and a teaching tip do not inherit it.** WinUI hands the name on to what it opens itself:
  menus and their submenus, flyouts, tooltips, the list of a combo box. `new Popup` and `new ContentDialog` have no
  parent, so they name it themselves (`Language = Root.Language`). A teaching tip makes its popup by itself, one frame
  after it was told to open: the panel's tips open through `ClipboardFlyout.OpenTip`, which names it there.
- **How to see it:** UI Automation tells the name as an element's culture (`AutomationElement.Current.Culture`). By eye:
  直, 骨, 角 and 海 have another shape in a Japanese font.

## How a string is looked up

- **XAML** names the English text: `Text="{loc:Tr Text='Choose your language'}"`, or with an apostrophe in the text
  `Description="{loc:Tr Text=&quot;Windows' own clipboard history&quot;}"` — WinUI's XAML compiler takes no backslash
  escapes inside a markup extension's quoted value. A hash key is `{loc:Tr Key=T…}`
  (`App/Localization/TrExtension.cs`). Resolved once, when the window is built.
- **C#** names the English text: `UiText.Translate("Choose your language")`, or for a sentence with values
  `UiText.Format($"Add to {group.Name}")`. The sentence is translated before the values go in, so a group name, a path
  or a command is never translated.
- **Counts:** `UiText.Plural(n, $"{n:N0} item", $"{n:N0} items")`. English's own rule picks between the two forms in
  the code; another language's catalog gives the form its rules pick (Russian has four, Chinese one). Both forms must
  use the same values in the same order (the one form may leave some out: `$"opened once"`). Two counts in one sentence
  are two plurals: word the inner one first and pass it in as a value.
- **The language:** an explicit choice in the settings (`InterfaceLanguage`), else the offered catalog that fits Windows'
  display language: its own tag, a name in `alsoFor`, or the nearest parent culture with a catalog (`zh-SG` →
  `zh-Hans`, `en-GB` → `en`). Traditional Chinese (`zh-TW`, `zh-HK`) gets English, not Simplified Chinese.
- **While the settings cannot be read** (another program holds `settings.json` at a start) the choice comes from its
  copy, `interface-language.txt` beside it (`InterfaceLanguageCopy`): the tray icon and the notification of the wait, and
  the whole interface when the app goes on with the defaults. The app writes the copy at every start and change;
  `settings.json` decides whenever it can be read.
- **Fallback:** a string, or a plural form, a catalog lacks shows in English.
- **Whole phrases, not pieces.** A count is a plural string (`UiText.Plural(n, $"{n:N0} file", $"{n:N0} files")`), and a
  sentence that differs for one and for several is a plural string too. Never put a translated template around an
  English word passed in as a value: `$"{names} {isAre} released"` showed "is" inside Chinese text. Lists are joined
  with the catalog's `", "` (`UiText.Translate(", ")`, Chinese `、`) and `"{0} and {1}"`, never with a comma typed into
  the code: the group names of "Nothing in Work, Home or Ideas yet" were until 2026-12-25.
- **A value has its place in the text:** `UiText.Format($"Import failed: {reason}")`, never
  `UiText.Translate("Import failed: ") + reason`. A right-to-left language embeds the text alone, so a value glued on
  behind it stands at the text's far side ("Import failed: " and Windows' reason in Hebrew, until 2026-12-25), and no
  language can put it anywhere else.
- **A translator sees the place, not the value,** so `", the newest {0}."` reads like a count: the Chinese said
  "the newest 5 minutes ago items" until 2026-12-25. The description says what `{0}` is; read a translation with a real
  value in it.
- **Quotes around an inserted title.** A translated title can carry quote marks of its own (Russian «Ножницы» и
  Win+PrtScn), so a template that puts quotes around `{0}` nests them: the Delete stored dialog once read
  "Также выключить ««Ножницы» и Win+PrtScn»". Where a value may be such a title, use a colon instead
  ("Также выключить: {0}"); the description says when.
- **Text a component words in English for the log, shown translated.** Some reasons and statuses are made once, in
  English, by code that also logs them or prints them for the installer: why a shortcut cannot be used
  (`HotkeyGesture.ProblemTemplates`), a shortcut's state, why Everything was not trusted or how it and ShareX were found,
  why an update failed (`UpdateMessages`), why a Win+R command did not run, why the Microsoft Store edition could not
  uninstall another copy (`EditionUninstaller.DetailTemplates`), why a start failed for good
  (`HistorySafetyText.StartFailureTemplates`). The interface translates the finished
  English back through its template list: `UiText.TranslateFormatted(text, templates)` finds the template whose shape
  matches, translates it, and carries the matched parts over unchanged (a part is translated only when it is itself in
  the list, like "the release list"). Each list is the component's contract with the catalogs.
  - **Every update failure comes from `UpdateMessages`**, the Windows installer's too: a message typed into
    `new UpdateException(…)` showed in English in every language (eight of them until 2026-11-21), and
    `TranslationCoverageTests.UpdateFailures_AreWordedFromTheTemplates` now fails on one.
  - **An exception's message shown inside a sentence** ("Could not save the picture: {0}", "The history could not be
    copied: {0} …") is Windows' or .NET's own text, shown as it came, unless BetterClipboard worded it: those messages
    are constants in a template list of their class (`TempImageFiles.MessageTemplates`,
    `EditionDataMigrator.MessageTemplates`), and the sentence translates the message through it.
- **Names BetterClipboard makes up for a copy's source** ("Command Prompt", "Snipping Tool", "Screenshots folder") are
  stored in English, because the tabs filter by them, and translated where they are shown (`SourceNames.Display`).
- **Words BetterClipboard stores with a copy** (`ContentClassifier`'s previews: "Image · 1920 × 1080", "Formatted
  content", the "+3 more" under a file list's first five names, "(whitespace · 4 chars)") are stored in English: the
  search, `bclip` and older versions read them. They are translated where they are shown, by their shape
  (`PreviewText.Display`: the cards, their screen-reader names, and the examples of *Delete stored…*). A new preview
  the classifier words itself needs its shape there too, or it shows in English.
- **Sizes** (`ByteSizeText.Format`: Settings' history figures, *Delete stored…*, a picture's file details) take their
  units from the catalogs (`{0} B`, `{0:0.#} KB`, `{0:0.#} MB`, `{0:0.##} GB`), worded as the language's own File
  Explorer words them: Russian "байт", КБ, МБ, ГБ; Chinese 字节; Spanish "bytes"; Hebrew בתים. `bclip` keeps its
  own English units.
- **Dates** use the interface language's day and month names (`UiText.DateCulture`): an English Windows with the
  Chinese interface shows "周四 14:02", not "Thu 14:02". The two date patterns, `d MMM` and `d MMM yyyy`, are catalog
  entries: Chinese writes `M月d日` and `yyyy年M月d日`. The update dialog's release date uses the second one
  ("0.2.7 · 2026年10月1日").
- **WinUI's own text** (a text box's Cut, Copy and Paste) comes from WinUI's `.mui` files, which Windows picks by the
  process's preferred UI languages. The app sets them to the interface language at start, before any window is built
  (`ProcessLanguages`, plus the Windows App SDK's `PrimaryLanguageOverride`), so they follow it too.

**Footgun:** a key is the English text, so editing the English in the code makes a new key, and every translation of
the old text is lost. The tests fail until `en.json` follows (below); use `catalog.py rename`, which moves the string in
every catalog and XAML file and marks each translation for review, then change the C#.

## Plural rules

Each catalog's header carries its language's cardinal plural rules in CLDR's own syntax, copied from the
[CLDR plural rules chart](https://www.unicode.org/cldr/charts/latest/supplemental/language_plural_rules.html)
(Unicode CLDR data, Unicode License v3), samples included:

```json
"plurals": {
  "one": "i = 1 and v = 0 @integer 1",
  "other": "@integer 0, 2~16, 100, 1000, 10000, 100000, 1000000, … @decimal 0.0~1.5, …"
}
```

- Every category except `other` has a condition; `other` takes none (it is whatever no rule takes) but may carry its
  samples. A language with only `other` (Chinese, Japanese, Korean) writes `"plurals": { "other": "@integer …" }` or
  `{}`; the header must still have `plurals`.
- `UiText` evaluates the conditions for whole counts (`n` and `i` are the count, the decimal operands are 0).
- The tests check that every `@integer` sample lands in its category, which catches a rule copied wrong.

## Never translated

- **Logs.** The developer reads them. Never pass `UiText` output to `AppLog`; when a text is both logged and shown, build
  it twice (`LocalizationTests.NoLogLineIsBuiltFromTranslatedText` checks the sources).
- **`bclip`'s output.** Scripts and AI agents parse it. `bclip` pins English at its start, and the CLI's tables ask
  `RelativeTimeFormatter` for English (`localized: false`).
- **What the user copied, names they gave** (groups), file names, paths and commands, and identifiers.

## The catalog tool

```bash
python tools/localization/catalog.py add "Choose your language" --description "First-start picker: heading." zh-Hans="选择语言"
python tools/localization/catalog.py add-plural "{0:N0} item" "{0:N0} items" -d "Footer: how many items." zh-Hans#other="{0:N0} 项"
python tools/localization/catalog.py describe "Choose your language" "First-start picker: heading over the languages."
python tools/localization/catalog.py rename "Old English text" "New English text"
python tools/localization/catalog.py remove "English text"
python tools/localization/catalog.py missing zh-Hans
python tools/localization/catalog.py reviewed zh-Hans "Restart now"      # or --all
python tools/localization/catalog.py check
python tools/localization/catalog.py migrate
```

- `add` puts a string in `en.json` with its description (`--description` or `-d`; without one it warns, and `check`
  fails until `describe` gives one) and the translations named (`add --hash` keeps it under a hash key and prints it);
  `add-file strings.json` adds many from a JSON object `{"English": {"$description": "…", "zh-Hans": "中文"}}` (easier
  than quoting apostrophes and Chinese on a command line).
- `add-plural` puts English's one and other form in `en.json`, and any language's forms as `TAG#CATEGORY="…"`.
- `describe` sets or replaces a string's description (a plural string by its other form).
- `rename` changes a string's or a plural string's English everywhere (catalogs and XAML), keeping each translation and
  its description, and marking each translation for review. `remove` deletes a string no code uses any more (refused
  while XAML still names it), a plural string with every form any language gives it (Russian's `#few` and `#many`,
  Hebrew's `#two`; until 2026-11-09 it left those behind).
- `missing` is a translator's to-do list: the strings and forms a language lacks, each with its description, and its
  review marks.
- `check` reports broken entries (exit 1): keys that are not their text, forms a language does not have, values English
  does not pass, review marks of nothing, `en.json` rows without a description, embedding or isolate characters in any
  catalog, a `direction` other than `ltr` or `rtl`. Missing strings are counted, not errors.
- `migrate` turns hash keys into English-text keys in the catalogs and XAML. It is for merging work written with the
  hash keys of the first version; running it again changes nothing.

Files keep their layout: `$language`, then `$review`, then the keys in ordinal order, two-space indent, UTF-8, LF and a
final newline (what `json.dumps(indent=2, ensure_ascii=False)` writes), with two additions: a row's description follows
its comma as `// text`, and invisible format characters (a right-to-left mark) are written as `\uXXXX` escapes, so a
reviewer can see them.

**The tests keep the catalogs and the code in step** (`dotnet test --solution BetterClipboard.sln`):

- `LocalizationTests.CodeAndCatalogsAgree`: every XAML `Text=` and `Key=`, every literal handed to `UiText.Translate` /
  `Format`, and every `UiText.Plural` pair is in `en.json` as written, and every plain entry is still used.
- `TranslationCoverageTests.EveryTextTheCodeTranslatesHasAnEntry`: also every constant handed to `Translate` /
  `Format`. Before these tests, 213 texts showed in English in the Chinese interface without anything failing.
- `TranslationCoverageTests.NoSentenceIsShownPastTheCatalogs`: no property of the app's code takes a sentence that did not
  go through `UiText`, and no call that shows or speaks text does (a tooltip, a notification, a menu item). It sees a
  literal in place, not one that went through a variable.
- `TranslationCoverageTests.ListsAreJoinedWithTheLanguagesSeparator`: no list in the code that words the interface is
  joined with a comma typed there. The test above looks for words, and a separator has none.
- `TranslationCoverageTests.LinesOfPiecesTakeTheLanguagesDirection`: no line of the views is typed into the code as
  "{name} · {count}"; `UiText.JoinLine` puts it together.
- `TranslationCoverageTests.SentencesAreJoinedAsTheirLanguageWritesThem`: no two sentences are joined with a space typed
  into the code; `UiText.JoinSentences` puts them together.
- `TranslationCoverageTests.SizesAreWrittenInOnePlace`: no text of the catalogs and no line of the code types a "×"
  between two numbers; `UiText.PixelSize` writes a size. The log and the word the history stores are exempt.
- `TranslationCoverageTests.NoTextStopsWhereItsValueBelongs`: no text ends in ": ", with its value glued on behind it.
- `TranslationCoverageTests.EveryEntryIsStillUsed`, `CoreTemplateLists_HaveEntries` and `TranslationTemplateTests`
  (Windows): every entry is still used, every template list is in the catalogs, and every text those components make
  matches one of their templates.
- `LocalizationTests` and `PluralRulesTests`: every catalog well formed (keys, plural forms, placeholders), each
  language's plural rules and their samples, every `en.json` row described, and how many strings each language lacks
  (printed, never a failure).
- `RightToLeftTextTests`: every Hebrew string embedded exactly once (or one of the few without Hebrew), values kept
  inside the embedding, English fallbacks and the other languages untouched, `JoinLine`, `Piece`, a picture's size with
  its width at the left, a separator between two elements of a line, the "+" of a shortcut between its key and its word,
  the header's `direction`.
- `TranslationWordingTests`: the marks, spaces, full stops and forms of address of "How each language writes"; texts that
  take another one in, read together (each text with a time in it is found in the code, so a new one is checked by
  itself); one name for one thing; key hints that fit the bottom bar; and the translations that once said something else
  than the English. A new finding of that kind becomes a new row.
- `TextLanguageTests`: which language a window names for every interface language and Windows, that every window names it,
  that every popup and dialog made in code takes it over, and that no teaching tip opens past `OpenTip`.

## Adding a language

1. Create `{tag}.json` (the tag is what the settings store: `zh-Hant`, `pt-BR`, `ar`) with its `$language` header: own
   name, English name, flag code, `plurals` copied from CLDR's chart; `alsoFor` only for a bare name Windows uses that is
   not a parent of the tag; `"direction": "rtl"` for a language written right to left (Arabic, Persian, Urdu).
2. Translate strings: `catalog.py missing {tag}` lists them, each with its description. Keep every `{0}`-style
   placeholder that carries content; a translation may leave a value out, never add one. Give every plural string each
   form its rules name. Mind the room a description names (placeholders, buttons, tabs): the search box shows about
   290 pixels of text at the panel's default width and about 220 at its narrowest, and Russian ran past it before it
   was shortened (when it had about 220 at the default width). Five kinds of string need care:
   - `d MMM` and `d MMM yyyy` are .NET custom date patterns, not words: write the language's own order (`M月d日`).
   - The group icons' names (`Star`, `Work`, …) become a new group's default name: keep them distinct (a test checks).
   - The group icons' search words (`cafe, cup, drink, mug, espresso, tea, break`) are never shown: the icon picker's
     search splits them at ASCII commas, so keep `, ` between the entries in every language, Chinese included
     (`咖啡馆, 杯子`), and write what someone of that language types for the icon, not one word per English word (a list
     may be shorter).
   - A string that starts with a space continues a sentence; drop the space where the language writes none.
   - A language that inflects nouns (Russian) cannot always set a translated word into another template in the right
     case: word such a template so the inserted piece stands in its basic form ("в группах: 4", not "в 4 группах").
3. When no shipped language uses its flag yet, draw the flag in `tools/make_flags.py` (3:2, no `<use>`, `<text>` or CSS)
   and run it.
4. Translate the What's new window's news: one `Content/<version>.{tag}.json` for every version there (above). A text
   without a translation would show in English.
5. Run `dotnet test --solution BetterClipboard.sln`: `LocalizationTests` check the header, the flag, the plural rules
   and their samples, every key and every placeholder, and print how many strings each language lacks;
   `WhatsNewContentTests` name every untranslated text of the news.

Nothing else: once at most one string in ten is missing, the first-start picker and *Settings › App › Language* list
the new language by themselves. Until then it ships but is not offered, and the app's log says how many strings it
lacks.

## English on purpose

Some words stay English in every language:

- **Names:** BetterClipboard, Everything, ShareX, PowerShell, Claude Code, Codex, Win+R, Win+PrtScn, and the short tab
  names Pwsh, Cmd, Claude and Codex; the text viewer's names of formats (XML, JSON, Python, Diff, …), all but *Plain
  text* and the "(detected)" after one.
- **Keys and shortcuts** (`Ctrl+Shift+V`, `PageDown`, `Enter` in a menu), as Windows itself writes them, and the search
  box's `Aa`, `W`, `.*` and `FUZZ`.
- **Text from outside the app,** shown as it came: Windows' own error messages, .NET's reason for a regular expression
  that does not parse ("Not enough )'s."), the network stack's reason for a failed update, the installer's report
  (a PowerShell script's English), and a release's notes from GitHub.
- **What is stored:** a copy's text, the file names a file list's card shows (the "+3 more" under them is translated,
  above), group names, and the source names of other apps.

## Checking that nothing bypasses the catalogs

The tests check that every text handed to `UiText` or `{loc:Tr …}` has an entry in every catalog, and that no sentence is
assigned to a label past them. They cannot see the rest: a label typed into the XAML, a word built in code or passed
through a variable, a unit or a date .NET formats by itself. Such a text shows in English in every language, and only a
reader of that language notices. These checks find them; they ran twice before 0.2.12 (2026-11-16 and, after five days
of new features, 2026-11-21), once before 0.2.14 (2026-12-06, when nothing needed translating) and once for 0.2.16
(2026-12-23: the Files tab's empty state, English since October; the reason in the box of a failed start; the example of
an error report; a wait for `settings.json`, which spoke Windows' language; the box's lines out of order in Hebrew;
CLAUDE.md §2.37). On 2026-12-25 they ran again for 0.2.16 and 0.2.17 together. No text had bypassed the catalogs since,
and yet some eighty translations and more than a dozen places in the code were wrong, in ways that none of the first
four checks looks for. The last five come from that run:

- **A scan of the sources.** Every literal text attribute and element content in the XAML that is not a markup
  extension, and every C# string literal on its way to the screen that does not pass through `UiText`. Most findings
  are log lines, font and key names, or constants; each one is checked by hand. A second run only needs what is new:
  compare its rows with the last run's, file and text without line numbers. Read the exception messages too: a
  message BetterClipboard words itself reaches the screen wherever a sentence shows `{ex.Message}`, and the update
  dialog shows every update failure's message.
- **The catalogs' new strings.** A translation copied from the English counts as present, so list the strings added
  since the last check and compare each language's value with the English (none were copies on 2026-11-21; on
  2026-12-06 eleven values equaled the English, each the language's own word, such as Spanish *Terminal* and Russian
  *Wi-Fi*). Read them too, next to the older strings: one word for one thing in each language. On 2026-12-23 one
  notification called capture by another word in Chinese, and by the one for recording sound in Hebrew.
- **A pseudo-translated build.** Every value of one catalog (`es.json`) wrapped as `⟦English⟧`, the app packaged with
  it and run in a disposable Windows test desktop with that language chosen, and every window, menu, dialog and tab
  read through UI Automation, the tray icon, notifications and message boxes too. A visible text without the brackets
  bypassed the catalogs, unless it is a name, a key, a number, the user's own content, or WinUI's own text (which
  follows the language: "Elemento emergente"). Mark each value inside a template as well (`⟦Not run: ‹{0}›⟧`): an
  English reason inside a translated sentence shows only that way. Leave Windows in another language than the chosen
  one, or a text that follows Windows' looks right. Make the build in a scratch worktree: the pseudo catalog must never
  be committed.
- **The new windows, notifications and boxes in the real languages.** The pseudo build shows neither a text's direction
  nor its real length: look at each new one in Hebrew (the order of the words in every line, where the full stops stand)
  and in Russian or Spanish (cut labels).
- **Every text with its values in it.** A catalog shows a sentence with a hole. Fill each template with what the code
  really puts there (a time, a path, an English name, another text of the catalog) and read the finished line in every
  language, with each kind of value: "just now", "5 min ago", "Yesterday 14:02" and a date are four different sentences.
  That showed a time read as a number of items, a verb said twice, holes in Chinese lines, two full stops behind a
  Russian date, and a Spanish card that said a copy *of the installer* was in the folder.
- **What stands between the words.** The scans look for words, so they pass over a comma that joins a list, a " · "
  between two pieces, a space between two sentences, a value put behind a translation with `+`, a "×" between two numbers,
  a separator in front of an element's text, and a piece cut out of a text to stand in another one. Search the code for
  those seven; tests keep the first six now.
  Compare the marks of the catalogs too: which quotation marks a language uses, where it writes spaces, whether a
  sentence asks in one form throughout.
- **Old texts in new places.** One English text is one entry, so a new feature that words something as an older text does
  gets that text's translations. "Edited text" was the editor's box, the text *being* edited in every language, until an
  example card in Settings showed it for a text whose edit is done. List the texts that more than one place uses and read
  each translation in all of them; two meanings need two English texts.
- **The room of each label.** A picture shows a cut label only in its own language. Compare the length of every
  translation with the room of its place: "type to search" pushed the last key out of the panel's bottom bar in Russian
  and in Spanish, and stayed in English.
- **The font and the language of each window.** Pictures of a Chinese window need a reader who looks at the characters
  themselves. A walk through UI Automation that prints each element's culture finds the same without one: in every
  window, menu, tooltip, dialog and tip each element must name the interface's language. The picker's rows are the
  exception, each in its own.

## Known gaps

- Right-to-left layout is not built, by decision (2026-11-08, confirmed 2026-11-09): the windows keep their
  left-to-right layout, and right-to-left text is embedded so it reads in its own order (above). Its paragraphs are
  aligned left.
- Russian, Spanish and Hebrew were translated by Claude from the code and the descriptions (2026-11-09), with no
  native speaker's review yet; corrections are welcome.
- The footer's key hint is cut at its end where a long status shares its line (Russian in the Cmd tab: "Del скр…"),
  as it is in English at narrow widths.
