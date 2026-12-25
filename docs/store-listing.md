# Microsoft Store listing kit

What is in Partner Center for BetterClipboard, and where each answer comes from: every submission page, and the
listing texts in the five languages the package declares (Store policy 10.7 asks for a description in each).
[`microsoft-store.md`](microsoft-store.md) has the reasons and the steps around it.

**State (2026-12-07):** the app is published (Store ID `9PHL574X9BF9`, publisher "Nucs";
https://apps.microsoft.com/detail/9PHL574X9BF9), certified on 2026-11-15; 0.2.14 is in the Store since 2026-12-06.
On 2026-12-02 the owner reviewed the whole Store page and approved a rewrite: the short description, the
description, the features, the search terms, the copyright line and *Developed by* below (§3), and on the Properties
page the website and the keyboard (§1). On 2026-12-07 the owner chose ten headline frames drawn from 0.2.14 (§2) and
the 0.2.14 features in every language's texts, and all of it went into Partner Center the same day: the pictures, one
import of the texts and captions (§4), the Properties page, and **Submission 5, live in the Store since 08:39 UTC**
that day; read back, the live page matched this kit in all five languages (§4, "Checking the live page").
This file is the source: change a text here, check it, and import it (§4). The notes for certification (§1) need no
import: every release sends them, and the product's own notes page is kept the same text by hand.

Limits are Microsoft's, from its documentation (read 2026-11-12; sources at the end of `microsoft-store.md`) and
from Partner Center's own pages (2026-11-13): description up to 10,000 characters of plain text, without web
addresses; short description best under 270 characters; up to 20 product features of at most 200 characters each;
up to 7 search terms of at most 40 characters and 21 words in all; captions up to 200 characters; "What's new" up
to 1,500 characters and left empty for a first submission; the `runFullTrust` justification up to 500 characters;
at least one screenshot per language. The notes for certification: up to 2,000 characters, which Microsoft does not
document (developers who publish there report it); the checks count every line break as two
characters, in case it counts them that way.

**Search terms are judged by policy 10.1.3**: at most seven, relevant, and never another product's title unless you
publish it. Certification failed on that once (report of 2026-11-13, read 2026-11-15): "Win+V" counted as the title
of Windows' clipboard history, in every language. The descriptions and captions may name it; the search terms may
not.

The Russian, Spanish, Hebrew and Chinese texts were written by Claude with the words the app itself uses
(`src/BetterClipboard.Core/Localization`). A native speaker has not reviewed them.

## 1. Pages before the listing

### Pricing and availability

| Field | Answer |
|---|---|
| Markets | All worldwide markets, and any future market |
| Visibility | Public audience; available and discoverable in the Store |
| Schedule | Release as soon as possible; never stop acquisition |
| Base price | Currency *USD - United States*, retail price *0* (the free tier) |
| Free trial, sale pricing | None |

### Properties

| Field | Answer |
|---|---|
| Category | Utilities + tools, without a subcategory (its two, *Backup + manage* and *File managers*, do not fit). Kept by the owner on 2026-12-02, although 22 of the 32 clipboard apps in the Store's search list themselves under Productivity |
| Secondary category | Productivity |
| Does this product access, collect, or transmit personal information? | *Yes, my product uses personal information*. It stores what the user copies, on the user's PC only, and transmits nothing. Answering yes makes the privacy policy mandatory, which Store policy 10.5.1 asks of a desktop app anyway |
| Privacy policy URL | `https://github.com/Nucs/BetterClipboard#privacy` (kept on 2026-12-02 over the docs site's page) |
| Website | `https://nucs.github.io/BetterClipboard/`, the documentation site (approved 2026-12-02, set on 2026-12-07; until then the repository, `https://github.com/Nucs/BetterClipboard`) |
| Support contact info | `https://github.com/Nucs/BetterClipboard/issues` |
| Phone number, address | Empty |
| Display mode | Nothing checked |
| Product declarations | The defaults, except: uncheck *Windows can include this product's data in automatic backups to OneDrive*. The history is encrypted with a key bound to the PC and the Windows account, so a backup restored on another PC could not be opened. *This product incorporates generative AI features* stays unchecked: tick it in the submission that first ships such a feature |
| System requirements | *Minimum hardware*: **Keyboard**, nothing else (approved 2026-12-02, set on 2026-12-07; until then nothing checked). The page then says "Keyboard: Required". Microsoft's documentation: the Store may warn on a device without the required hardware, and people "won't be able to rate or review your app on those devices" |

### Age ratings

The IARC questionnaire, once per product. *App type*: **All Other App Types**. Then every question: **No**.

| Question | Answer |
|---|---|
| Ratings-relevant content (sex, violence, language) in the app package? | No |
| Do users interact or exchange content with other users? | No |
| Does the app feature or promote content that is not part of the download but can be accessed from it (streams, shops, generated AI content)? | No |
| Does it promote or sell age-restricted products or activities? | No |
| Does it share the user's precise location with other users? | No |
| Can users purchase digital goods? | No |
| Cash rewards, gift cards, play-to-earn, cryptocurrency rewards, NFTs? | No |
| Is it a web browser or search engine? | No |
| Is it primarily a news or educational product? | No |
| Ratings from a ratings board, or distribution on physical media? | No |

The ratings these answers give (the preview of 2026-11-13): ESRB Everyone, PEGI 3, USK Everyone, IARC 3+, Microsoft
Store 3+, all ages in Brazil, Russia and Chile. Saving them takes one tick that only the account's owner can give:
"I agree to the IARC Terms of Use and I am the age of majority in my jurisdiction". IARC is sent the publisher
display name and the account's email address.

A feature that changes an answer (content from the internet inside the app, text written by an AI model, anything
users share with each other) means the questionnaire is answered again in the submission that ships it.

### Packages

`BetterClipboard-<version>-store-x64.msix` and `BetterClipboard-<version>-store-arm64.msix`, as the release
pipeline builds them (the `store-packages` artifact of the *Release* run; by hand:
`tools/release/package-msix.ps1 -Version <version> -ForStore`). Device family: Windows 10/11 Desktop, which Partner
Center ticks by itself. From the second submission on the release pipeline uploads them (`microsoft-store.md` §7).

### Submission options

Publishing hold: publish as soon as it passes certification.

**Restricted capabilities: why runFullTrust** (at most 500 characters)

```text
BetterClipboard is a clipboard history manager, a classic desktop app (WinUI 3). It needs runFullTrust for Win32 APIs an AppContainer app cannot use: it listens for clipboard changes of every app (AddClipboardFormatListener), answers a global shortcut (RegisterHotKey; for Win+V a keyboard hook, only with the user's consent, only while it runs), pastes into the window the user came from (SendInput) and shows a tray icon. Its data stays on the device, encrypted. It sends nothing without consent.
```

### Additional testing information

*Supplemental info › Additional Testing Information*; the submission options page links to it. No credentials.

This block goes to two places, and both must say it, true for the version being released:

- **The page above**, which belongs to the product (`/products/9PHL574X9BF9/suppinfo/additionaltestinginfo`, headed
  "Notes for Certification", a text box of at most 6,000 characters). It lives outside every submission: the testers
  of every later submission read what it holds, saving it starts no submission, and only a person changes it. After
  any change of this block, paste it there before the next tag. It holds this block since 2026-12-22 (read back
  after a reload: 1,985 characters, SHA-256 6a62cfa7…18dc); from 2026-11-20 until then the 0.2.12 text, which said
  the app makes no network requests, and before that the v0.2.11 text, which said the history leaves with the app.
- **The submission's own field**, `notesForCertification`, which the Store's API sets: every release sends this
  block there by itself (`tools/release/submit-store.ps1`, since 2026-11-20). The API does not show the page: the
  published submission's field read empty while the page held 1,770 characters.

At most 2,000 characters with every line break counted as two (developers report that limit for the notes; the page
itself takes 6,000); `check-store-listing.py` and the script both refuse more.

**Notes for certification**

```text
BetterClipboard is a clipboard history manager, a full-trust desktop app. No account, no sign-in and no network connection are needed. Its only network request is an opt-in error report (an error's stack, never clipboard content) to https://reports.nucs.dev, sent only if the user agreed when asked.

How to test:
1. Start the app. It asks for the interface language, then shows a welcome window. Nothing is recorded and no keyboard shortcut is taken until "Start" is pressed there. It then asks about error reports; any answer works.
2. Copy some text in any app (for example Notepad), a few times.
3. Press Win+V. BetterClipboard's panel opens instead of Windows' own clipboard history. Type to search, arrows to move, Enter pastes the selected item into the app you came from, Esc closes the panel.
4. The app's icon in the notification area opens Settings and exits the app. After "Exit", Win+V opens Windows' own clipboard history again.

Consent and Windows settings (policy 10.2.8, 10.5.5): Win+V is answered only if "Open with Win+V" was left on in the welcome window, only through a low-level keyboard hook, only while the app runs. No Windows setting is changed. "Start with Windows" is the package's startup task, turned on only in the welcome window or Settings; Windows' Startup apps list overrules it.

Other copies of the same product: BetterClipboard is also on GitHub. All copies share one history folder, %LOCALAPPDATA%\BetterClipboard (made with cmd.exe if missing, or the package's folder if writes do not reach it). If another copy is installed for the same user, the Store edition offers at its first start to take its place; only after "Move to this edition" does it run that copy's uninstaller (its PowerShell script; a copy is inside this package), which keeps the history. Nothing is downloaded.

Uninstall: Windows removes the package and its folders. The history folder stays, as for every other kind of install; Settings > Data folder says so and opens it.
```

## 2. Screenshots and logos

- **Screenshots**: the ten headline frames in
  [`packaging/msix/Listing/Screenshots`](../packaging/msix/Listing/Screenshots) (PNG, 2560 × 1440), in the order of
  their file names: the panel, a fuzzy search (its search box shows the match case, whole word, regular expression and
  FUZZ toggles), a group shown in the groups column, a card with a title of its own, a long Markdown copy in the text
  viewer, the editor, a screenshot in the image viewer with its file, the Claude tab, Settings › Privacy, the welcome
  window. Each is the window of one scene, enlarged on the app icon's gradient under a headline and a line, so that
  the carousel reads without a click. The frames were approved on 2026-12-02 and drawn from 0.2.13; on 2026-12-07 the
  owner chose these ten ("set A"), drawn from 0.2.14: fuzzy search took the regular-expression search's place, and
  card titles and the editor were added. The Store takes PNG of 1366 × 768 or larger, at most 50 MB each, up to ten;
  at least one per language, four or more recommended. All five listings show the same ten uploads. **Uploaded on
  2026-12-07** in Submission 5 (§4, "Replacing the pictures"), live since 08:39 UTC that day. **Waiting since
  2026-12-22:** 09-settings and 10-welcome, retaken on 0.2.16 (09-settings once more on 2026-12-24, with Settings'
  side menu), and every language's Description bullet and fifth
  feature ("Nothing leaves … without your OK"), for an import of their own after 0.2.16 is published (the owner's
  "Release first, listing after"); the listing then live still says the app makes no network requests.
- **Headline frames**: the headline and the line of each picture are in the block below, in the pictures' order,
  each after the picture's file name. The headlines stay English in every listing. `tools/readme/store-frames.py
  draw` reads the block and draws the pictures from it.

**Screenshot frames**

```text
01-panel    | Win+V that never forgets            | Every copy, kept after a restart
02-fuzzy    | Find it however you spell it        | Typos, accents, abbreviations, even the wrong keyboard layout
03-groups   | Pin it. Group it.                   | Keep what you reuse one keystroke away
04-titles   | Name the copies you reuse           | A title of your own on any card
05-text     | Long texts, in full                 | Markdown drawn, code colored, JSON and XML formatted
06-editor   | Fix a copy before you paste it      | Save it in place, or as a new card
07-picture  | Screenshots keep their file         | Zoom in, copy the path, open the folder
08-prompts  | What you did in other apps          | Claude Code and Codex prompts, Win+R, PowerShell, screenshots
09-settings | Private by design                   | Encrypted on your PC. Nothing leaves it without your OK.
10-welcome  | Nothing is kept until you say Start | Win+V goes back to Windows when you close it
```

- **How they were made** (repeat it when the panel, Settings or the welcome change visibly; the plain screenshots
  were retaken on 0.2.11 on 2026-11-13, the frames' captures on 0.2.13 on 2026-12-02 and on 0.2.14 on 2026-12-07,
  all but the image viewer's, which had not changed; 09-settings and 10-welcome again on 0.2.16 on 2026-12-22, from
  the release branch's package, for Settings' *Error reports* card and the welcome's "without your OK", and 09-settings
  on 2026-12-24 for Settings' side menu: a window 2418 × 1219 with its frame, and the key 6 for *Privacy*): the
  released Store package, test-signed with a certificate made for the Store's own publisher (so it installs with the
  Store's identity), in a claude-desktops Windows desktop at 3840 × 2160, dark theme, never the owner's screen; at
  200 % for the panel,
  Settings and the welcome, which then enter their frames at about their own size, and at 300 % for the two viewers,
  which fill most of the screen and would otherwise be drawn too small. What they show is the demo data in
  [`tools/readme/demo-data.zip`](../tools/readme/demo-data.zip) (the owner's own history, screened by hand, and
  pictures of the owner's public repositories; its `ABOUT.md` names every source), loaded with
  [`tools/readme/seed-demo.cs`](../tools/readme/seed-demo.cs). `tools/readme/capture-screen.ps1` takes the screen and
  prints the windows' rectangles; [`tools/readme/store-frames.py`](../tools/readme/store-frames.py) `cut` keeps one
  window of it in [`packaging/msix/Listing/Captures`](../packaging/msix/Listing/Captures) (DWM's border band left
  out, the window's corner radius kept with it), `draw` draws the frames from those captures and the block above
  (the window enlarged, then rounded at its radius), and `check` says whether the pictures still match both.
  CLAUDE.md §3.5 has the steps.
- **1:1 app tile icon, 300 × 300**:
  [`packaging/msix/Listing/AppTileIcon.300x300.png`](../packaging/msix/Listing/AppTileIcon.300x300.png), drawn by
  `tools/make_store_assets.py` from the app icon's own drawing, like the package's logos. In every language's
  listing.
- Poster art, box art, hero art and trailers are for games and promotions: empty. *Developed by*: the English
  section's line in §3, for every language (approved 2026-12-02; empty until then). *Short title*, *Voice title* and
  *Additional license terms*: empty.

Captions: every language's section in §3 has a **Screenshot captions** block, one line per screenshot, in the order
of the pictures above (the first line belongs to the first screenshot).

## 3. Listing texts

### English (en-US)

**Product name:** BetterClipboard

**Short description**

```text
The Win+V clipboard history Windows should have shipped: every copy kept after a restart, found as you type, and encrypted on your PC.
```

**Description**

```text
BetterClipboard is a clipboard manager that takes over Win+V and never forgets. Everything you copy (text, pictures, files, links, colors) stays after a restart, and any of it is a few keystrokes away.

It works with the apps you already use: screenshots from ShareX, files you open in Everything and Notepad++, your PowerShell history, and the prompts you send to Claude Code and Codex, plus Windows' own Snipping Tool, Command Prompt and Win+R. Each gets a tab of its own, with its own switch.

Windows' own clipboard history keeps 25 items and empties at every restart. BetterClipboard keeps every copy, with no item limit, encrypted on your PC.

Find any copy
• Press Win+V, or any shortcut you choose: the panel opens next to your text cursor with your newest copy selected.
• Type to search. Match case, whole words and regular expressions are one click away.
• Fuzzy search finds a word however it is spelled: typos, accents, abbreviations, even the wrong keyboard layout.
• Press Enter to paste into the app you were in. A rename or an address bar you were typing in stays open.

Keep what you reuse
• Pin items and sort them into groups.
• Give a copy a title of your own, and edit it before you paste: in place, or as a new card.
• Pin the panel open to paste one item after another.
• Pictures open in a zoomable viewer, and screenshots keep their file. Long texts open in full, with Markdown drawn and code colored.

Works with
• ShareX, Snipping Tool and Win+PrtScn: every screenshot, the moment it is saved, with its file.
• Everything: the files and folders you open from its results.
• Notepad++: your unsaved new tabs, kept and updated, and the files you open.
• PowerShell, Command Prompt and Win+R: the commands you run.
• Claude Code and Codex: every prompt you send, kept for good.
• Windows' own clipboard history: what it still holds comes along at every start.
• Password managers: copies they mark as private are never kept.

Private by design
• Encrypted on your PC and bound to your Windows account. Nothing leaves your PC without your OK.
• Well-known password managers are ignored from the start, and Forget forever keeps a text out for good.
• Nothing is recorded until you press Start, and Win+V goes back to Windows the moment you close the app.
• The Store lists it as "Uses all system resources": a clipboard manager has to see every copy and answer Win+V, which only a full desktop app can do.

Also
• Copied text in a font of your choice.
• bclip, a command line for scripts and AI assistants. Off until you turn it on.
• In English, Simplified Chinese, Russian, Spanish and Hebrew.
• Free and open source (MIT license).
```

**Product features**

```text
Keeps every copy after a restart, with no item limit
Opens with Win+V next to your text cursor: type to search, Enter to paste
Works with ShareX, Everything, Notepad++, PowerShell, Claude Code and Codex
Keeps Snipping Tool and Win+PrtScn screenshots, and Command Prompt and Win+R commands
Encrypted on your PC; nothing leaves it without your OK
Pin items, sort them into groups, or keep the panel open to paste one after another
Give any copy a title of your own, and edit it before you paste
Search with match case, whole word and regular expressions
Fuzzy search: typos, accents, abbreviations and the wrong keyboard layout forgiven
Your rename or address bar stays open while you pick a copy
Pictures, long texts and code open in full, with zoom, Markdown and colors
Copied text in a font of your choice
Screenshots keep their file: paste it as a file or open its folder
Skips what password managers mark as private; Forget forever keeps a text out for good
bclip, a command line for scripts and AI assistants (off by default)
English, Simplified Chinese, Russian, Spanish and Hebrew
```

**Search terms:** clipboard, clipboard manager, clipboard history, copy paste, copy history, paste history, multiple clipboard

**Screenshot captions**

```text
Win+V opens your whole clipboard history, right where you type.
Fuzzy search finds a copy however you spell it: typos, accents, abbreviations, even the wrong keyboard layout.
Pin what you need again and sort it into groups.
Give any copy a title of your own: at the start or end of its first row, or on a line of its own.
Long copies open in full: Markdown drawn, code colored, XML and JSON formatted.
Edit a copy before you paste it, and save it in place or as a new card.
Screenshots keep their file: copy its path, open it, or view it at full size.
Tabs for what you did in other apps: Claude Code and Codex prompts, Win+R and PowerShell commands, screenshots.
You decide what is kept: ignored apps, limits, Forget forever.
Nothing is recorded until you say Start.
```

**Copyright and trademark info:** `© 2026 Eli Belash. Open source under the MIT license.`

**Developed by:** `Eli Belash`

### Simplified Chinese (zh-Hans)

**Short description**

```text
Windows 本该自带的 Win+V 剪贴板历史：你复制的每一项在重启后都会保留，输入即可找到，并加密保存在你的电脑上。
```

**Description**

```text
BetterClipboard 是一款接管 Win+V、从不遗忘的剪贴板管理器。你复制的一切（文本、图片、文件、链接、颜色）在重启后仍然保留，任何一项都只需敲几下键盘。

它能配合你已经在用的应用：ShareX 的截图、在 Everything 和 Notepad++ 中打开的文件、你的 PowerShell 历史、你发给 Claude Code 和 Codex 的提示词，还有 Windows 自带的截图工具、命令提示符和 Win+R。每一项都有自己的标签页和开关。

Windows 自带的剪贴板历史只保留 25 项，每次重启都会清空。BetterClipboard 保留每一次复制，没有数量上限，并加密保存在你的电脑上。

找到任何复制内容
• 按 Win+V 或你选择的任意快捷键：面板会在文本光标旁边打开，并选中最新复制的内容。
• 输入即可搜索。区分大小写、全字匹配和正则表达式，点一下即可开启。
• 模糊搜索不在乎拼写：拼写错误、重音符号、全角半角、缩写，甚至用错的键盘布局，都能找到。
• 按 Enter 粘贴到你刚才所在的应用。你正在输入的重命名框或地址栏会保持打开。

留住常用内容
• 固定条目，并把它们整理到分组中。
• 给复制内容加上你自己的标题；粘贴前还可以编辑，直接保存或另存为新卡片。
• 固定面板，让它保持打开，逐个粘贴多项内容。
• 图片在可缩放的查看器中打开，截图保留原文件。长文本可完整打开：Markdown 排版显示，代码着色。

配合这些应用
• ShareX、截图工具和 Win+PrtScn：每张截图一保存就收录，并保留原文件。
• Everything：你从它的搜索结果中打开的文件和文件夹。
• Notepad++：未保存的新标签页会被保留并随之更新，还有你打开的文件。
• PowerShell、命令提示符和 Win+R：你运行的命令。
• Claude Code 和 Codex：你发送的每条提示词，永久保留。
• Windows 自带的剪贴板历史：每次启动时，把它仍保存的内容一并带过来。
• 密码管理器：它们标记为私密的复制内容绝不会保存。

注重隐私
• 加密保存在你的电脑上，并与你的 Windows 账户绑定。未经你的同意，任何内容都不会离开你的电脑。
• 常见的密码管理器默认被忽略，“永久忘记”可以让某段内容永远不再被记录。
• 在你按下“开始”之前不会记录任何内容；关闭应用后，Win+V 立即回到 Windows 手中。
• 应用商店将它标为“使用全部系统资源”：剪贴板管理器必须看到每一次复制并响应 Win+V，只有完整的桌面应用才能做到。

此外
• 复制的文本可以使用你选择的字体。
• bclip：面向脚本和 AI 助手的命令行，默认关闭，由你决定是否开启。
• 界面语言：英语、简体中文、俄语、西班牙语和希伯来语。
• 免费、开源（MIT 许可证）。
```

**Product features**

```text
重启后保留每一次复制，没有数量上限
按 Win+V 在文本光标旁打开：输入即搜索，按 Enter 粘贴
配合 ShareX、Everything、Notepad++、PowerShell、Claude Code 和 Codex
保留截图工具和 Win+PrtScn 的截图，以及命令提示符和 Win+R 的命令
加密保存在你的电脑上；未经你的同意，任何内容都不会离开它
固定条目、整理到分组中，或让面板保持打开以逐个粘贴
给任何复制内容加上自己的标题，并在粘贴前编辑
支持区分大小写、全字匹配和正则表达式的搜索
模糊搜索：容忍拼写错误、重音符号、全角半角、缩写和用错的键盘布局
挑选复制内容时，你的重命名框或地址栏保持打开
图片、长文本和代码可完整打开，支持缩放、Markdown 排版和代码着色
复制的文本使用你选择的字体
截图保留原文件：可作为文件粘贴，或打开所在文件夹
跳过密码管理器标记为私密的内容；“永久忘记”让某段内容永不再被记录
bclip：面向脚本和 AI 助手的命令行（默认关闭）
英语、简体中文、俄语、西班牙语和希伯来语
```

**Search terms:** 剪贴板, 剪贴板管理器, 剪贴板历史, 复制粘贴, 复制历史, 粘贴历史, 多重剪贴板

**Screenshot captions**

```text
按 Win+V，就在你输入的位置打开完整的剪贴板历史。
模糊搜索，怎么拼都能找到：拼写错误、重音符号、缩写，甚至用错的键盘布局。
固定常用内容，并整理到分组中。
给任何复制内容起个标题：放在第一行的开头或末尾，或单独占一行。
长内容可完整打开：Markdown 排版显示，代码着色，XML 和 JSON 自动格式化。
粘贴前先编辑：直接保存，或另存为新卡片。
截图保留原文件：复制路径、打开文件，或以完整尺寸查看。
其他应用中的操作也有标签页：Claude Code 和 Codex 提示词、Win+R 和 PowerShell 命令、截图。
保留什么由你决定：忽略的应用、数量限制、永久忘记。
在你按下“开始”之前，不会记录任何内容。
```

### Russian (ru)

**Short description**

```text
Журнал буфера обмена по Win+V, каким он должен был быть в Windows: каждая копия остаётся после перезагрузки, находится по мере ввода и хранится в зашифрованном виде на вашем компьютере.
```

**Description**

```text
BetterClipboard — менеджер буфера обмена, который берёт на себя Win+V и ничего не забывает. Всё, что вы копируете (текст, изображения, файлы, ссылки, цвета), остаётся после перезагрузки, и любая копия — в нескольких нажатиях клавиш.

Он работает с приложениями, которыми вы уже пользуетесь: снимки экрана из ShareX, файлы, которые вы открываете в Everything и Notepad++, ваш журнал PowerShell и запросы, которые вы отправляете в Claude Code и Codex, а также встроенные в Windows «Ножницы», командная строка и Win+R. У каждого — своя вкладка и свой переключатель.

Собственный журнал буфера обмена Windows хранит 25 элементов и очищается при каждой перезагрузке. BetterClipboard хранит каждую копию, без ограничения на число элементов, в зашифрованном виде на вашем компьютере.

Любая копия под рукой
• Нажмите Win+V или любое выбранное вами сочетание клавиш: панель откроется рядом с текстовым курсором, а последняя копия уже будет выбрана.
• Начните печатать, чтобы искать. Учёт регистра, слово целиком и регулярные выражения включаются одним щелчком.
• Нечёткий поиск находит слово, как бы оно ни было написано: с опечатками, без диакритики, сокращённо и даже в другой раскладке клавиатуры.
• Нажмите Enter, чтобы вставить в приложение, в котором вы были. Поле переименования или адресная строка, в которых вы печатали, остаются открытыми.

То, что нужно снова
• Закрепляйте элементы и раскладывайте их по группам.
• Дайте копии собственный заголовок, а перед вставкой измените её и сохраните — в ту же карточку или как новую.
• Закрепите панель открытой, чтобы вставлять элементы один за другим.
• Изображения открываются в просмотрщике с масштабированием, а снимки экрана помнят свой файл. Длинные тексты открываются целиком: Markdown с оформлением, код с подсветкой.

Работает с
• ShareX, «Ножницы» и Win+PrtScn: каждый снимок экрана в момент сохранения, вместе с его файлом.
• Everything: файлы и папки, которые вы открываете из его результатов.
• Notepad++: ваши несохранённые новые вкладки, сохраняемые и обновляемые, и файлы, которые вы открываете.
• PowerShell, командная строка и Win+R: команды, которые вы выполняете.
• Claude Code и Codex: каждый запрос, который вы отправляете, сохраняется навсегда.
• Журнал буфера обмена Windows: то, что в нём ещё есть, переносится при каждом запуске.
• Менеджеры паролей: копии, которые они помечают как личные, никогда не сохраняются.

Конфиденциальность прежде всего
• Зашифровано на вашем компьютере и привязано к вашей учётной записи Windows. Без вашего согласия ничто не покидает ваш компьютер.
• Известные менеджеры паролей игнорируются с самого начала, а «Забыть навсегда» больше никогда не даст сохранить выбранный текст.
• Ничего не записывается, пока вы не нажмёте «Начать», а Win+V возвращается к Windows, как только вы закроете приложение.
• Магазин указывает «Использует все системные ресурсы»: менеджер буфера обмена должен видеть каждую копию и отвечать на Win+V, а это под силу только полноценному настольному приложению.

А ещё
• Скопированный текст — шрифтом, который вы выберете.
• bclip — командная строка для скриптов и ИИ-помощников. Выключена, пока вы её не включите.
• На английском, упрощённом китайском, русском, испанском и иврите.
• Бесплатно, с открытым исходным кодом (лицензия MIT).
```

**Product features**

```text
Сохраняет каждую копию после перезагрузки, без ограничения на число элементов
Открывается по Win+V рядом с текстовым курсором: печатайте для поиска, Enter вставляет
Работает с ShareX, Everything, Notepad++, PowerShell, Claude Code и Codex
Сохраняет снимки экрана «Ножниц» и Win+PrtScn, команды командной строки и Win+R
Зашифровано на вашем компьютере; без вашего согласия ничто его не покидает
Закрепляйте элементы, раскладывайте их по группам или оставьте панель открытой, чтобы вставлять один за другим
Собственный заголовок для любой копии и правка перед вставкой
Поиск с учётом регистра, по слову целиком и с регулярными выражениями
Нечёткий поиск прощает опечатки, диакритику, сокращения и чужую раскладку клавиатуры
Поле переименования или адресная строка остаются открытыми, пока вы выбираете копию
Изображения, длинные тексты и код открываются целиком: с масштабом, Markdown и подсветкой
Скопированный текст — шрифтом по вашему выбору
Снимки экрана помнят свой файл: вставьте его как файл или откройте его папку
Пропускает то, что менеджеры паролей помечают как личное; «Забыть навсегда» больше не даст сохранить текст
bclip — командная строка для скриптов и ИИ-помощников (по умолчанию выключена)
На английском, упрощённом китайском, русском, испанском и иврите
```

**Search terms:** буфер обмена, менеджер буфера обмена, журнал буфера обмена, история буфера обмена, копировать вставить, история копирования, мультибуфер

**Screenshot captions**

```text
Win+V открывает весь журнал буфера обмена прямо там, где вы печатаете.
Нечёткий поиск находит копию, как её ни напиши: опечатки, диакритика, сокращения, даже другая раскладка клавиатуры.
Закрепляйте нужное и раскладывайте по группам.
Дайте любой копии свой заголовок: в начале или в конце первой строки или отдельной строкой.
Длинные копии открываются целиком: Markdown с оформлением, код с подсветкой, XML и JSON отформатированы.
Измените копию перед вставкой и сохраните её в ту же карточку или как новую.
Снимки экрана помнят свой файл: скопируйте путь, откройте его или посмотрите в полном размере.
Вкладки для того, что вы делали в других приложениях: запросы Claude Code и Codex, команды Win+R и PowerShell, снимки экрана.
Вы решаете, что хранить: игнорируемые приложения, ограничения, «Забыть навсегда».
Ничего не записывается, пока вы не нажмёте «Начать».
```

### Spanish (es)

**Short description**

```text
El historial del portapapeles con Win+V que Windows debió traer: cada copia se conserva tras reiniciar, la encuentras mientras escribes y queda cifrada en tu PC.
```

**Description**

```text
BetterClipboard es un gestor de portapapeles que se encarga de Win+V y nunca olvida. Todo lo que copias (texto, imágenes, archivos, vínculos, colores) sigue ahí después de reiniciar, y cualquier copia está a unas pocas teclas.

Funciona con las aplicaciones que ya usas: capturas de ShareX, archivos que abres en Everything y Notepad++, tu historial de PowerShell y los prompts que envías a Claude Code y Codex, además de Recortes, el Símbolo del sistema y Win+R de Windows. Cada una tiene su propia pestaña, con su propio interruptor.

El historial del portapapeles de Windows guarda 25 elementos y se vacía en cada reinicio. BetterClipboard guarda cada copia, sin límite de elementos, cifrada en tu PC.

Encuentra cualquier copia
• Pulsa Win+V o el atajo que elijas: el panel se abre junto al cursor de texto, con tu copia más reciente seleccionada.
• Escribe para buscar. Mayúsculas y minúsculas, palabras completas y expresiones regulares están a un clic.
• La búsqueda aproximada encuentra una palabra la escribas como la escribas: con errores, sin acentos, abreviada o incluso con la distribución de teclado equivocada.
• Pulsa Enter para pegar en la aplicación en la que estabas. Si estabas cambiando un nombre o escribiendo en una barra de direcciones, no se cierra.

Ten a mano lo que reutilizas
• Ancla elementos y ordénalos en grupos.
• Ponle a una copia un título propio y edítala antes de pegarla: guárdala en su lugar o como una tarjeta nueva.
• Ancla el panel abierto para pegar un elemento tras otro.
• Las imágenes se abren en un visor con zoom, y las capturas conservan su archivo. Los textos largos se abren completos, con Markdown con formato y código en colores.

Funciona con
• ShareX, Recortes y Win+PrtScn: cada captura, en cuanto se guarda, con su archivo.
• Everything: los archivos y carpetas que abres desde sus resultados.
• Notepad++: tus pestañas nuevas sin guardar, conservadas y actualizadas, y los archivos que abres.
• PowerShell, Símbolo del sistema y Win+R: los comandos que ejecutas.
• Claude Code y Codex: cada prompt que envías, guardado para siempre.
• El historial del portapapeles de Windows: lo que aún conserva se incorpora en cada inicio.
• Gestores de contraseñas: las copias que marcan como privadas nunca se guardan.

Privado por diseño
• Cifrado en tu PC y ligado a tu cuenta de Windows. Nada sale de tu PC sin tu permiso.
• Los gestores de contraseñas conocidos se ignoran desde el principio, y Olvidar para siempre impide que un texto vuelva a guardarse.
• No se registra nada hasta que pulses Empezar, y Win+V vuelve a Windows en cuanto cierras la aplicación.
• Microsoft Store indica «Usa todos los recursos del sistema»: un gestor de portapapeles tiene que ver cada copia y responder a Win+V, algo que solo puede hacer una aplicación de escritorio completa.

Además
• El texto copiado, en la fuente que elijas.
• bclip, una línea de comandos para scripts y asistentes de IA. Desactivada hasta que la actives.
• En inglés, chino simplificado, ruso, español y hebreo.
• Gratis y de código abierto (licencia MIT).
```

**Product features**

```text
Conserva cada copia tras reiniciar, sin límite de elementos
Se abre con Win+V junto al cursor de texto: escribe para buscar y pulsa Enter para pegar
Funciona con ShareX, Everything, Notepad++, PowerShell, Claude Code y Codex
Guarda las capturas de Recortes y Win+PrtScn, y los comandos del Símbolo del sistema y Win+R
Cifrado en tu PC; nada sale de él sin tu permiso
Ancla elementos, ordénalos en grupos o deja el panel abierto para pegar uno tras otro
Ponle un título propio a cualquier copia y edítala antes de pegarla
Búsqueda con mayúsculas y minúsculas, palabras completas y expresiones regulares
Búsqueda aproximada: perdona errores, acentos, abreviaturas y la distribución de teclado equivocada
Tu cambio de nombre o tu barra de direcciones siguen abiertos mientras eliges una copia
Imágenes, textos largos y código se abren completos, con zoom, Markdown y colores
El texto copiado, en la fuente que elijas
Las capturas conservan su archivo: pégalo como archivo o abre su carpeta
Omite lo que los gestores de contraseñas marcan como privado; Olvidar para siempre impide que un texto vuelva a guardarse
bclip, una línea de comandos para scripts y asistentes de IA (desactivada de forma predeterminada)
En inglés, chino simplificado, ruso, español y hebreo
```

**Search terms:** portapapeles, gestor de portapapeles, historial del portapapeles, copiar y pegar, historial de copias, administrador de portapapeles, portapapeles múltiple

**Screenshot captions**

```text
Win+V abre todo tu historial del portapapeles, justo donde escribes.
La búsqueda aproximada encuentra una copia la escribas como la escribas: errores, acentos, abreviaturas, incluso otra distribución de teclado.
Ancla lo que vuelves a necesitar y ordénalo en grupos.
Ponle un título propio a cualquier copia: al principio o al final de su primera fila, o en una línea aparte.
Las copias largas se abren completas: Markdown con formato, código en colores, XML y JSON ordenados.
Edita una copia antes de pegarla y guárdala en su lugar o como una tarjeta nueva.
Las capturas conservan su archivo: copia su ruta, ábrelo o míralo a tamaño completo.
Pestañas para lo que haces en otras apps: prompts de Claude Code y Codex, comandos de Win+R y PowerShell, capturas.
Tú decides qué se guarda: aplicaciones ignoradas, límites, Olvidar para siempre.
No se registra nada hasta que pulses Empezar.
```

### Hebrew (he)

**Short description**

```text
היסטוריית הלוח של Win+V שהייתה צריכה להגיע עם Windows: כל העתקה נשמרת גם אחרי הפעלה מחדש, נמצאת תוך כדי הקלדה ומוצפנת במחשב שלכם.
```

**Description**

```text
BetterClipboard הוא מנהל לוח שמשתלט על Win+V ולא שוכח דבר. כל מה שמעתיקים (טקסט, תמונות, קבצים, קישורים, צבעים) נשאר גם אחרי הפעלה מחדש, וכל העתקה נמצאת במרחק כמה הקשות.

הוא עובד עם האפליקציות שכבר משמשות אתכם: צילומי מסך מ-ShareX, קבצים שאתם פותחים ב-Everything וב-Notepad++, היסטוריית ה-PowerShell שלכם וההנחיות שאתם שולחים ל-Claude Code ול-Codex, וגם כלי החיתוך, שורת הפקודה ו-Win+R של Windows. לכל אחד כרטיסייה משלו, עם מתג משלו.

היסטוריית הלוח של Windows שומרת 25 פריטים ומתרוקנת בכל הפעלה מחדש. BetterClipboard שומר כל העתקה, בלי מגבלת פריטים, מוצפנת במחשב שלכם.

מוצאים כל העתקה
• לוחצים על Win+V או על כל קיצור מקשים שתבחרו: החלונית נפתחת ליד סמן הטקסט, כשההעתקה האחרונה כבר מסומנת.
• מקלידים כדי לחפש. התאמת רישיות, מילה שלמה וביטויים רגולריים במרחק לחיצה.
• חיפוש מקורב מוצא מילה איך שלא תכתבו אותה: עם שגיאות הקלדה, בלי ניקוד, מקוצרת, ואפילו בפריסת מקלדת שגויה.
• לוחצים Enter כדי להדביק באפליקציה שבה הייתם. שינוי שם או שורת כתובת שבהם הקלדתם נשארים פתוחים.

שומרים את מה שחוזרים אליו
• מצמידים פריטים וממיינים אותם לקבוצות.
• נותנים להעתקה כותרת משלכם, ועורכים אותה לפני ההדבקה: שומרים במקום או ככרטיס חדש.
• מצמידים את החלונית כדי שתישאר פתוחה, ומדביקים פריט אחרי פריט.
• תמונות נפתחות במציג עם זום, וצילומי מסך זוכרים את הקובץ שלהם. טקסטים ארוכים נפתחים במלואם, עם Markdown מעוצב וקוד צבעוני.

עובד עם
• ShareX, כלי החיתוך ו-Win+PrtScn: כל צילום מסך, ברגע שהוא נשמר, עם הקובץ שלו.
• Everything: הקבצים והתיקיות שאתם פותחים מתוצאות החיפוש שלו.
• Notepad++: הכרטיסיות החדשות שלא נשמרו, שמורות ומתעדכנות, והקבצים שאתם פותחים.
• PowerShell, שורת הפקודה ו-Win+R: הפקודות שאתם מריצים.
• Claude Code ו-Codex: כל הנחיה שאתם שולחים, שמורה לתמיד.
• היסטוריית הלוח של Windows: מה שעוד שמור בה מצטרף בכל הפעלה.
• מנהלי סיסמאות: העתקות שהם מסמנים כפרטיות לעולם אינן נשמרות.

פרטיות מהיסוד
• מוצפן במחשב שלכם וקשור לחשבון ה-Windows שלכם. שום דבר לא יוצא מהמחשב שלכם בלי הסכמתכם.
• מנהלי סיסמאות מוכרים מוחרגים מראש, ו״שכח לצמיתות״ מונע מטקסט להישמר שוב.
• שום דבר לא נרשם עד שלוחצים על ״התחל״, ו-Win+V חוזר ל-Windows ברגע שסוגרים את האפליקציה.
• החנות מציגה ״משתמש בכל משאבי המערכת״: מנהל לוח חייב לראות כל העתקה ולענות ל-Win+V, ורק אפליקציית שולחן עבודה מלאה יכולה לעשות זאת.

ועוד
• הטקסט המועתק בגופן שתבחרו.
• bclip, שורת פקודה לסקריפטים ולעוזרי בינה מלאכותית. כבויה עד שתפעילו אותה.
• באנגלית, סינית מפושטת, רוסית, ספרדית ועברית.
• חינמי ובקוד פתוח (רישיון MIT).
```

**Product features**

```text
שומר כל העתקה גם אחרי הפעלה מחדש, בלי מגבלת פריטים
נפתח עם Win+V ליד סמן הטקסט: מקלידים כדי לחפש, Enter כדי להדביק
עובד עם ShareX, Everything, Notepad++, PowerShell, Claude Code ו-Codex
שומר צילומי מסך של כלי החיתוך ו-Win+PrtScn, ופקודות של שורת הפקודה ו-Win+R
מוצפן במחשב שלכם; שום דבר לא יוצא ממנו בלי הסכמתכם
הצמדת פריטים, מיון לקבוצות, או חלונית שנשארת פתוחה להדבקה של פריט אחרי פריט
כותרת משלכם לכל העתקה, ועריכה לפני ההדבקה
חיפוש עם התאמת רישיות, מילה שלמה וביטויים רגולריים
חיפוש מקורב שסולח על שגיאות הקלדה, ניקוד, קיצורים ופריסת מקלדת שגויה
שינוי השם או שורת הכתובת נשארים פתוחים בזמן שבוחרים העתקה
תמונות, טקסטים ארוכים וקוד נפתחים במלואם, עם זום, Markdown וצבעים
הטקסט המועתק בגופן שתבחרו
צילומי מסך זוכרים את הקובץ שלהם: מדביקים אותו כקובץ או פותחים את התיקייה שלו
מדלג על מה שמנהלי סיסמאות מסמנים כפרטי; ״שכח לצמיתות״ מונע מטקסט להישמר שוב
bclip: שורת פקודה לסקריפטים ולעוזרי בינה מלאכותית (כבויה כברירת מחדל)
באנגלית, סינית מפושטת, רוסית, ספרדית ועברית
```

**Search terms:** לוח, לוח העתקה, מנהל לוח, היסטוריית לוח, העתק הדבק, היסטוריית העתקות, היסטוריית הדבקות

**Screenshot captions**

```text
Win+V פותח את כל היסטוריית הלוח, בדיוק במקום שבו מקלידים.
חיפוש מקורב מוצא העתקה איך שלא תכתבו: שגיאות הקלדה, ניקוד, קיצורים, ואפילו פריסת מקלדת אחרת.
מצמידים את מה שצריך שוב וממיינים לקבוצות.
נותנים לכל העתקה כותרת משלכם: בתחילת השורה הראשונה או בסופה, או בשורה נפרדת.
העתקות ארוכות נפתחות במלואן: Markdown מעוצב, קוד צבעוני, XML ו-JSON מסודרים.
עורכים העתקה לפני ההדבקה ושומרים אותה במקום או ככרטיס חדש.
צילומי מסך זוכרים את הקובץ שלהם: מעתיקים את הנתיב, פותחים אותו או צופים בו בגודל מלא.
כרטיסיות למה שעשיתם באפליקציות אחרות: הנחיות ל-Claude Code ול-Codex, פקודות Win+R ו-PowerShell, צילומי מסך.
אתם מחליטים מה נשמר: אפליקציות מוחרגות, מגבלות, ״שכח לצמיתות״.
שום דבר לא נרשם עד שלוחצים על ״התחל״.
```

## 4. Keeping it true

A listing is a promise. When a release changes what the app does, change the listing in the same submission:
a new tab or kind of item goes into the description and the features; a new data source also goes into the README's
*Privacy* section, which is the privacy policy the listing points at. The Store edition makes no network request but
the opt-in error reports (README, *Privacy*); if that ever changes, the description's and the features' "Nothing
leaves your PC without your OK", the frame "Nothing leaves it without your OK" (§2) and the certification notes must
change first. The description names every app the Store edition
works with in its second paragraph, so that all of them show before "Read more": a new integration joins that
sentence, its tab's line under *Works with*, and the third feature when it is another maker's app.
The notes for certification reach the Store's API with the release itself and the product's notes page by hand
(§1); the listing texts only through an import, below.

After any edit of the texts, run `python tools/release/check-store-listing.py`: it checks every language's short
description, description, features, search terms and captions against the Store's limits (§3's fenced blocks and
**Search terms** lines are what it reads, so keep their layout).

**Getting the texts into Partner Center** takes one import instead of pasting some forty fields per language:

1. On the app's overview page in Partner Center, *Export listings* saves a `.csv` with one column per listing
   language and one row per field. That file is the template: its first three columns must stay as they are.
2. `python tools/release/make-store-listing-csv.py --template <exported.csv> --output <import.csv> --screenshots 10`
   fills it from this kit: descriptions, short descriptions, features, search terms, the copyright line, and each
   screenshot's caption. Everything else in the file stays as exported (pictures that are already uploaded appear
   there as web addresses and are kept).
3. *Import listings* › *Upload .csv* takes the result. Partner Center saves nothing unless the whole file is valid.
4. **Export again and check:** `python tools/release/make-store-listing-csv.py --check --template <new export.csv>
   --screenshots 10` compares what Partner Center now holds with this kit: every text, every caption under its
   picture, and every language's screenshots in the order of §2. It names what differs.
5. **Put the screenshots in order** in the languages the check names (below), then repeat step 4 until it says
   that the export is what the kit says.

**An import does not keep the order of the screenshots** (measured 2026-11-13, three imports, and 2026-12-07, a
fourth). After the import that added the captions, the English listing showed Settings first and the main panel
last. After the next one, the Spanish and the Hebrew listing had changed their order too, although the file had not
changed them, and the English one was still wrong although the file asked for the right order. The import of
2026-12-07 left four languages in order and the English one as the kit's 6, 7, 1, 8, 9, 2, 10, 3, 4, 5. A caption
always stayed with its picture. So:

- The script writes **each caption under its own picture**, wherever that picture is. It tells the pictures apart
  by the captions they already have; for pictures that have none yet it takes the order the languages agree on, or
  the language named by `--screenshots-in-order <language>`. It stops when it cannot tell, and when the languages
  do not show the same pictures.
- The order is put right **on the listing page of each language**: a screenshot dragged onto another one changes
  places with it, and the page saves that at once (no *Save*). Until the page is loaded again it shows *Add image
  caption* on the cards it moved; the captions are still there. Through the browser tools,
  [`tools/release/order-store-screenshots.js`](../tools/release/order-store-screenshots.js) does the dragging: run
  it on a freshly loaded listing page with that language's captions in the order of §3.

Pictures: upload the screenshots and the tile icon once, in the English listing, in the order of §2. The next export
names them by web address; `--copy-pictures-from en-us` puts those addresses into every other language's column, so
all five listings show the same pictures without five uploads.

**Replacing the pictures** (done 2026-11-13, the six first screenshots for eight, and 2026-12-07, those eight for
the ten frames of §2): delete the old screenshots on the English listing page (each card's delete icon), upload the
new ones there in order, and *Save*. The other languages keep their old pictures until an import changes them, and
`--copy-pictures-from` fills only languages that have none: so export, empty every `DesktopScreenshot` and
`DesktopScreenshotCaption` cell of the other languages in that export, and run step 2 with
`--copy-pictures-from en-us --screenshots-in-order en-us`. One import then gives every language the new pictures with
their captions; then steps 4 and 5 as usual (both imports shuffled the English order once more: on 2026-12-07 nine
exchanges put it right).

**What an export shows after an import** (2026-12-07): Partner Center keeps the copyright line and *Developed by* in
every language's own cell instead of the `default` column, and gives every other language's pictures addresses of
their own listing (the same uploads). The import file and the next export therefore differ in those cells (52 on
2026-12-07); `--check` reads both forms as the kit's.

**Checking the live page** (2026-12-07): once a submission is published, Microsoft's public product data shows what
the Store page draws, without signing in. The storefront's answer, one language per locale,
`https://storeedgefd.dsx.mp.microsoft.com/v9.0/products/9PHL574X9BF9?market=US&locale=<en-US|zh-CN|ru-RU|es-ES|he-IL>&deviceFamily=Windows.Desktop`,
holds the short description, the description, the features, the copyright line (`PublisherCopyrightInformation`),
*Developed by*, the website, the minimum hardware and the screenshots in the page's order. The display catalog,
`https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds=9PHL574X9BF9&market=US&languages=<one locale>`, says
when the submission went live (`LastModifiedDate`) and gives each screenshot's caption, size and place. Take a
screenshot's place from its `ImagePositionInfo` ("Desktop/N"), not from the array: on 2026-12-07 the array listed the
Russian 9th and 10th the other way round. Compare each text with §3, and the downloaded pictures with the frames of §2
(small grayscale copies, correlated after taking out the frames' common mean: the frames share the icon's gradient,
so their average colours cannot tell them apart). On 2026-12-07, 20 minutes after the submit, all of it matched in
every language.

**Right-to-left listings** (Hebrew): the scripts add a left-to-right mark (U+200E) after the signs that end a Latin
word, as the app does for its own Hebrew texts. Without it a right-to-left Store page shows "Notepad++" as
"++Notepad". Write the texts in §3 plainly; the kit itself must stay free of invisible characters, and the check in
step 4 fails when Partner Center's Hebrew texts lack their marks.
