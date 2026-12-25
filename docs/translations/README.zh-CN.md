<div align="center">

# <img src="../../src/BetterClipboard.App/Assets/AppIcon.png" width="40" height="40" align="top" alt="BetterClipboard 图标"> BetterClipboard

[![CI](https://github.com/Nucs/BetterClipboard/actions/workflows/ci.yml/badge.svg)](https://github.com/Nucs/BetterClipboard/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/Nucs/BetterClipboard?sort=semver)](https://github.com/Nucs/BetterClipboard/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](../../LICENSE)
[![Docs](https://img.shields.io/badge/docs-nucs.github.io-6366F1)](https://nucs.github.io/BetterClipboard/)

[ENG](../../README.md) / **简体中文** / [Русский](README.ru.md) / [Español](README.es.md) / [עברית](README.he.md)

</div>

> 本文译自英文版 [README](../../README.md)。英文版可能先于译文更新；两者不一致时，以英文版为准。

<div align="center">

**Windows 本该自带的 Win+V 剪贴板历史。** 同样的快捷键，同样在光标旁弹出的面板——但它记住一切、重启后依然保留、搜索即时出结果，并且全部加密保存在你的电脑上。

[安装](#install) · [功能](#features) · [使用](#use) · [文档](https://nucs.github.io/BetterClipboard/) · [发布版本](https://github.com/Nucs/BetterClipboard/releases/latest)

</div>

<p align="center">
  <img src="../images/hero.gif" width="760" alt="用 Win+V 打开的 BetterClipboard 面板，逐渐变宽直到所有标签页都显示出来，然后再变窄。左侧是分组栏。顶部是标题栏按钮、带 Aa、W 和 .* 开关的搜索框，以及标签页：全部、已固定、文本、图片、链接、文件、ShareX、截图、Notepad++、运行、Pwsh、Cmd、Claude、Codex 和 Everything。卡片：两个已固定的项目、一张截图工具截图，以及在 Google Chrome 中复制的一段文本和一个链接。">
</p>

<a id="features"></a>
## 功能

- <a id="taking-over-winv"></a><a id="choosing-shortcuts"></a>**接管 <kbd>Win</kbd>+<kbd>V</kbd>。** 同样的快捷键会立即在你的文本光标旁打开面板。你可以添加更多快捷键（任意按键或组合键），也可以把 Win+V 留给 Windows，选择你自己的快捷键（[接管 Win+V](https://nucs.github.io/BetterClipboard/docs/taking-over-winv.html)，英文）。
- **记住一切，重启后也不丢。** 默认 10,000 个项目，每个最大 64 MB，都可以调整。Win+V 只保留 25 个、每个最大 4 MB 的项目，而且一重启，除了固定项目都会被清空。
- **各种复制内容**，每张卡片都标明应用和时间。再次复制同一内容时，它会移到最上方，而不是多出一个重复项（[标签页](#tabs)）：
  - **文本、链接和颜色**，以及富文本和 HTML。
  - <a id="text-previews"></a>**长文本**完整保留：把鼠标停在上面即可读完，或按 <kbd>F3</kbd> 打开查看器，它会渲染 Markdown 并为代码着色（[文本预览](https://nucs.github.io/BetterClipboard/docs/text-previews.html)，英文）。
  - <a id="pictures-and-their-files"></a>**图片**，可以原尺寸速览，也可以在可缩放的查看器中打开。截图会记住它的文件，可以作为文件粘贴，也可以打开它所在的文件夹（[图片及其文件](https://nucs.github.io/BetterClipboard/docs/pictures-and-their-files.html)，英文）。
  - 在资源管理器中复制的**文件**，以及以文本形式复制的**路径**。
  - **Windows 自己的历史**，包括它的固定项目，每次启动时导入。你在这里删除的内容不会被再次导入。
  - **其他应用的标签页**，每个都有自己的开关。BetterClipboard 只读取它们的来源，你没有安装的应用，其标签页会保持隐藏（[其他应用的标签页](#tabs-for-other-apps)）：
    - **ShareX** 和**截图：** 它们保存的每张截图，在保存的那一刻进入历史。
    - **Notepad++：** 它未保存的“新”标签页，随你编辑保持最新；以及你在其中打开的每个文件。
    - **运行：** 每条 <kbd>Win</kbd>+<kbd>R</kbd> 命令，即使 Windows 那份只有 26 条的列表已经忘了它。
    - **Pwsh** 和 **Cmd：** PowerShell 的完整历史，以及你在命令提示符窗口中输入的命令，窗口关闭后依然保留。
    - **Claude** 和 **Codex：** 你发送给 Claude Code 和 Codex 的每条提示词，永久保留。
    - **Everything：** 你从 [Everything](https://www.voidtools.com/) 中打开的文件，可以作为文件粘贴，也可以粘贴其路径。
- **即时搜索**，支持任何语言，并提供与 VS Code 相同的开关：区分大小写、全字匹配和正则表达式。Win+V 没有搜索。
- **为键盘而生。** <kbd>Enter</kbd> 粘贴到你原来所在的应用，<kbd>Shift</kbd>+<kbd>Enter</kbd> 粘贴为纯文本，方向键可以在项目、标签页和你的分组之间移动（[使用](#use)）。
- **逐个粘贴。** 固定面板后，它会一直保持打开：你单击的每个项目都会粘贴到你最后所在的应用（[使用](#use)）。
- **随你调整的面板。** 可以移动它、调整大小、让每段文本显示 1 到 40 行，重新排列或隐藏它的标签页和按钮；它会在你上次使用的标签页中打开（[标签页](#tabs)）。
- <a id="groups"></a>**固定和分组。** 固定你常用的内容，并用你自己选的图标把内容收进分组。固定和分组的项目不受任何上限影响（[分组](https://nucs.github.io/BetterClipboard/docs/groups.html)，英文）。
- <a id="how-it-works"></a>**占用内存少。** 每次用完后，它都会释放不再需要的内存，只为下一次 Win+V 留下所需的部分（[工作原理](https://nucs.github.io/BetterClipboard/docs/how-it-works.html)，英文）。
- **快速复制。** BetterClipboard 在剪贴板更改时读取内容。如果连续复制在应用读取前覆盖了内容，它会保留最后一条符合条件的内容，并统计被覆盖的更改（[工作原理](https://nucs.github.io/BetterClipboard/docs/how-it-works.html)，英文）。
- **注重隐私。** 没有遥测，也不需要账户；它唯一主动发出的请求是每天一次的更新检查，可以用开关关闭。历史以加密形式保存，应用标记为私密的复制和 46 款密码管理器都不会被记录，*永久忘记* 会让一条机密永远不再被记录（[隐私](#privacy)）。
- **命令行 `bclip`**，供脚本和 AI 代理使用：列出、搜索、grep 和读取你的历史，或等待你的下一次复制，支持 JSON 输出（[命令行](#command-line-for-scripts-and-ai-agents)）。
- **一行命令安装**，按用户安装，无需管理员权限，也可以为一台电脑的每位用户安装（[安装](#install)）。
- **经你同意才更新。** 有新版本发布时，更新按钮会亮起；在你同意之前，不会安装任何东西（[更新](#updates)）。
- **使用你的语言：** English、简体中文、Русский、Español 和 עברית，每个下载包都包含。首次启动时会询问使用哪种。
- **可搜索的设置**，拼写错误也能找到，从主题到面板的打开位置，什么都能搜（[使用](#use)）。

<table>
<tr>
<td width="33%" align="center"><img src="../images/gallery/regex-search.png" alt="面板正在用正则表达式搜索：.* 开关已打开，下面是匹配的项目。"><br><sub><b>搜索</b>，包括正则表达式</sub></td>
<td width="34%" align="center"><img src="../images/gallery/group-view.png" alt="面板只显示一个分组 NumSharp，左侧的分组栏已打开。"><br><sub>为常用内容建立<b>分组</b></sub></td>
<td width="33%" align="center"><img src="../images/gallery/claude-tab.png" alt="Claude 标签页：发送给 Claude Code 的提示词，最新的在前，标明所属项目和发送时间。"><br><sub>你发送给 Claude Code 和 Codex 的<b>提示词</b></sub></td>
</tr>
</table>
<table>
<tr>
<td width="50%" align="center"><img src="../images/gallery/text-viewer.png" alt="文本查看器显示一篇 Markdown 笔记：标题、列表和代码都以彩色绘制。"><br><sub><b>文本查看器：</b>渲染 Markdown，代码带颜色</sub></td>
<td width="50%" align="center"><img src="../images/gallery/image-viewer.png" alt="图片查看器显示一张放大的截图，上方是其文件的名称、格式、大小和所在文件夹。"><br><sub><b>图片查看器</b>，附带图片的文件</sub></td>
</tr>
</table>

<a id="install"></a>
## 安装

<a id="for-every-user-of-a-pc"></a>Windows 10（2004 或更新版本）或 11，x64 或 ARM64。

- **PowerShell**，无需管理员权限。它会接管 Win+V，因此资源管理器会重启一次：

  ```powershell
  irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
  ```

- **Microsoft Store**，由 Microsoft 签名，由 Store 负责更新：
  <a href="https://apps.microsoft.com/detail/9PHL574X9BF9"><img src="https://get.microsoft.com/images/zh-cn%20dark.svg" width="160" alt="从 Microsoft Store 下载" align="absmiddle"></a>
  或 `winget install 9PHL574X9BF9 --source msstore`
- **便携版**：把[最新发布版本](https://github.com/Nucs/BetterClipboard/releases/latest)中的 zip 解压到任意位置，然后运行 `BetterClipboard.exe`。

<details>
<summary><b>高级安装</b></summary>

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1))) -NoTakeOverWinV
```

| 选项 | 作用 |
|---|---|
| `-NoTakeOverWinV` | 把 Win+V 留给 Windows；BetterClipboard 用 `-Hotkey` 的快捷键打开，没有时用 <kbd>Win</kbd>+<kbd>Alt</kbd>+<kbd>V</kbd> |
| `-Hotkey A, B, …` | 你自己的快捷键，替换之前设置的快捷键（除非使用 `-NoTakeOverWinV`，否则 Win+V 仍排在第一位） |
| `-TakeOverWinV` | 更新时，如果快捷键中已没有 Win+V，就重新接管它（新安装的默认做法） |
| `-AllUsers` | 在以管理员身份运行的 PowerShell 中，为这台电脑的每位用户安装（与 `-Uninstall` 一起使用：卸载那个副本） |
| `-UIAccess` / `-NoUIAccess` | 安装到 Program Files，面板会在“开始”菜单和搜索的上方打开（需要管理员身份）/ 撤销这一点 |
| `-AddToPath` | 把 `bclip` 加入你的 PATH（在设置中打开 *命令行（bclip）* 后，它才会响应） |
| `-NoUpdateCheck` | 不进行每日更新检查（以后可以在 *设置 › 更新* 中打开） |
| `-NoErrorReports` | 不发送错误报告，也不询问（以后可以在 *设置 › 隐私* 中更改） |
| `-NoStartup` / `-NoShortcut` / `-NoLaunch` | 不随 Windows 启动 / 不创建“开始”菜单快捷方式 / 现在不启动它 |
| `-Version X.Y.Z` | 最新版本之外的某个发布版本 |
| `-Package <zip>` / `-PackageSha256 <hash>` | 从磁盘上的发布 zip 安装（离线）/ 这个 zip 必须具有的 SHA-256 |
| `-InstallDir <path>` | 其他文件夹（安装在别处的副本会移到这里） |
| `-Repository <owner/name>` | 从分支（fork）安装 |
| `-Uninstall` | 卸载它；它从资源管理器接管的 Win+V 和其他快捷键都会还给 Windows |
| `-RemoveData` / `-KeepWinVReleased` | 与 `-Uninstall` 一起使用：连同历史一起删除 / 不把 Win+V 还给资源管理器 |

`-Update`、`-ResultPath`、`-LogPath` 和 `-KeepProcessId` 供应用自己的更新按钮和 Microsoft Store 版使用。发布版本没有代码签名：如果 SmartScreen 阻止了下载的文件，请选择 *更多信息 › 仍要运行*。

</details>

Intune、RMM 工具、Chocolatey 以及其他所有安装方式：
[文档网站](https://nucs.github.io/BetterClipboard/docs/ways-to-install.html)（英文）。

<a id="microsoft-store-edition"></a>
### Microsoft Store 版

<a href="https://apps.microsoft.com/detail/9PHL574X9BF9"><img src="https://get.microsoft.com/images/zh-cn%20dark.svg" width="160" alt="从 Microsoft Store 下载"></a>

由 Microsoft 签名，由 Store 负责更新。它在记录任何内容之前先征求你的同意；运行时无需更改任何 Windows 设置就能响应 Win+V；并与其他所有安装方式共用你的历史。

<a id="updates"></a>
## 更新

**新版本只在你同意时才会到来。** 有新的发布版本时，面板中的更新按钮会亮起。*更新并重启* 会从 GitHub 下载它，用该版本的校验和进行核对，然后安装，你的历史保持不变。未经你单击，不会安装任何东西。

每天检查一次，只发送应用的版本号，可以在 *设置 › 更新* 中关闭。Store 版由 Store 负责更新。

<p align="center">
  <img src="../images/update.png" width="640" alt="更新对话框，在面板标题栏中高亮的更新按钮下方打开。它说明 BetterClipboard 0.2.5 已发布以及你当前的版本，下方有“更新并重启”和“稍后”按钮，以及“跳过此版本”链接。再往下是新增内容、在 GitHub 上查看的链接，以及包含一条命令、文字、一个链接和一个列表的更新说明。">
</p>

<a id="use"></a>
## 使用

按 <kbd>Win</kbd>+<kbd>V</kbd>：面板会在你的文本光标旁打开，停在你最新的复制内容上。输入即可搜索，<kbd>Enter</kbd> 粘贴到你原来所在的应用，<kbd>Esc</kbd> 关闭。标题栏中的固定按钮会让面板保持打开，以便逐个粘贴。

| 按键 | 操作 |
|---|---|
| <kbd>↑</kbd> <kbd>↓</kbd> · <kbd>←</kbd> <kbd>→</kbd> | 项目 · 标签页 |
| <kbd>Enter</kbd> · <kbd>Shift</kbd>+<kbd>Enter</kbd> | 粘贴 · 粘贴为纯文本 |
| <kbd>Ctrl</kbd>+<kbd>P</kbd> · <kbd>Del</kbd> | 固定 · 删除 |
| <kbd>F2</kbd> · <kbd>F3</kbd> | 编辑 · 查看全部内容 |
| <kbd>Ctrl</kbd>+<kbd>G</kbd> | 分组 |

<details>
<summary><b>全部按键</b></summary>

| 按键 | 操作 |
|---|---|
| *输入文字* | 搜索；<kbd>Alt</kbd>+<kbd>C</kbd> / <kbd>W</kbd> / <kbd>E</kbd> / <kbd>F</kbd> 切换区分大小写、全字匹配、正则表达式和 FUZZ |
| 在最上面的项目上按 <kbd>↑</kbd> | 进入分组栏 |
| <kbd>Ctrl</kbd>+<kbd>1</kbd>…<kbd>9</kbd> | 粘贴第 n 个项目 |
| <kbd>Ctrl</kbd>+<kbd>Enter</kbd> | 再次运行一条 Win+R 命令（<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Enter</kbd>：以管理员身份运行） |
| <kbd>Ctrl</kbd>+<kbd>T</kbd> | 给项目加标题 |
| <kbd>Menu</kbd> 或右键单击 | 项目的菜单；在标签页上则是标签页的菜单（移动、隐藏） |
| 拖动空白处 / 边缘 | 移动 / 调整面板大小 |
| 把鼠标停在图片或长文本上 | 速览全部内容 |

</details>

<details>
<summary><b>设置</b></summary>

从托盘图标打开；<kbd>Ctrl</kbd>+<kbd>F</kbd> 可以搜索设置，拼写错误也能找到。

- **快捷键：** 打开面板的按键（[选择快捷键](https://nucs.github.io/BetterClipboard/docs/choosing-shortcuts.html)，英文）。
- **面板：** 打开位置、将键盘留给你的应用、固定项目优先显示、*始终在“全部”中打开*、卡片标题、每张卡片的行数、悬停速览、标题栏按钮、主题和透明度。
- **粘贴** 和 **采集：** 选择后粘贴、暂停，以及记录哪些内容。
- **历史：** 保留多少项目、保留多久、最大多大，以及大小上限。
- **隐私：** 忽略的应用、*永久忘记的项目*、命令行、清空历史。
- **Windows 剪贴板**、**集成**、**应用**、**更新** 和 **第三方**。

</details>

<a id="tabs"></a>
### 标签页

| 标签页 | 列出的内容 | 何时显示 |
|---|---|---|
| 全部、已固定、文本、图片、链接 | 你的历史，以及其中的固定项目、文本、图片和链接 | 始终 |
| 文件 | 在资源管理器中复制的文件，以及纯粹由路径组成的文本 | 始终 |
| [ShareX](#sharex-screenshots)、[截图](#snipping-tool-and-winprtscn) | 它们保存的截图 | 有了第一张截图后 |
| [Notepad++](#notepad) | 它未保存的标签页，以及你在其中打开的文件 | 有了第一项后 |
| [运行](#winr-history) | 你的 Win+R 命令 | 你运行第一条命令后 |
| [Pwsh](#powershell-and-command-prompt) | PowerShell 自己的历史 | 它有历史时 |
| [Cmd](#powershell-and-command-prompt) | 你在命令提示符窗口中输入的内容 | 始终 |
| [Claude、Codex](#claude-code-and-codex-prompts) | 你发送给它们的提示词 | 它们有提示词时 |
| [Everything](#everything) | 你在 Everything 中打开的文件 | 安装了它时 |

右键单击标签页，可以移动它、隐藏它，或连同它的项目一起隐藏；*显示所有隐藏的标签页* 会把它们都恢复。面板会在你上次使用的标签页中打开，也可以设为始终在“全部”中打开（*设置 › 面板 › 始终在“全部”中打开*）。

<a id="tabs-for-other-apps"></a>
## 其他应用的标签页

1. 照常使用你的应用：ShareX、截图工具、Notepad++、Win+R、PowerShell、命令提示符、Claude Code、Codex、Everything。
2. 你用到的每个应用都会在面板中有一个标签页，里面是它保存、运行或发送的内容。
3. 不想要其中某一个？在 *设置 › 集成* 中关闭它的开关；*删除已存储的内容…* 会删除已保留的内容（应用自己的文件绝不会被改动）。

<p align="center">
  <img src="../images/prompts.png" width="417" alt="面板的 Claude 标签页：在 Acme 项目中发送给 Claude Code 的提示词，最新的在前，每条都标明发送时间；其中一条发送过 2 次。上方的标签页已滚动到“文件、截图、运行、Pwsh、Cmd、Claude 和 Codex”。">
</p>

<a id="sharex-screenshots"></a>
### ShareX 截图

安装了 [ShareX](https://getsharex.com) 时，它保存的每张截图都会在文件写入的那一刻进入你的历史。面板会多出一个 **ShareX** 标签页，其中包含这些截图以及你从 ShareX 复制的所有内容。像其他项目一样按 <kbd>Enter</kbd> 即可粘贴。

- **在哪里查找。** BetterClipboard 会读取 ShareX 自己的设置：
  - 个人文件夹：便携模式、`PersonalPath` 注册表值或 `PersonalPath.cfg`；
  - 截图文件夹：自定义路径及其备用路径；
  - 子文件夹规则：默认为 `%y-%mo`，以及各快捷键单独设置的文件夹。

  它只从这些规则可能生成的文件夹中导入，因此保存在附近的其他图片（例如同步的手机相册文件夹）不会混进来。ShareX 存放上传凭据的 `UploadersConfig.json` 永远不会被打开。
- **不读半成品，也不漏掉。** 只有在 ShareX 写完文件之后才会读取。BetterClipboard 没有运行时保存的截图，会在下次启动时补上，最多补最新的 100 张。第一次使用时只计算新截图；你已有的截图存档保持不动。
- **会跳过：**
  - 缩略图；
  - GIF 屏幕录制和视频；
  - *暂停采集* 开启期间的所有内容。

  把 `ShareX` 加入 *忽略的应用* 可以完全排除 ShareX，或关闭 *设置 › 集成 › ShareX 截图*。
- ShareX 只上传或只复制的截图不是文件。复制的内容仍会通过正常的剪贴板采集进入，并显示在同一个标签页中。既被复制又被保存的图片只保留一次。

<a id="snipping-tool-and-winprtscn"></a>
### 截图工具和 Win+PrtScn

Windows 会把你的截图保存在 *图片 › 屏幕截图* 中：截图工具的自动保存（<kbd>Win</kbd>+<kbd>Shift</kbd>+<kbd>S</kbd>、<kbd>PrtScn</kbd>）以及 <kbd>Win</kbd>+<kbd>PrtScn</kbd>。每张截图都会在 Windows 写完文件的那一刻进入你的历史，显示在 **截图** 标签页中。当你的历史中有它们保存的截图时，这个标签页才会显示；删除最后一张时，它也会消失。

- **一张图片一个项目。** 截图工具还会把每次截图复制到剪贴板。复制的内容和保存的文件会合并成一个项目。
- **不会漏掉。** BetterClipboard 没有运行时保存的截图，会在下次启动时补上，最多补最新的 100 张。第一次使用时，文件夹中已有的截图保持不动。
- **从不碍事。** BetterClipboard 读取文件时不会锁定它，因此 Windows 总能写完文件。
- **只要新截图。** 你之后复制或移动到该文件夹中的图片不会被导入。
- **截图工具自己的设置** 会显示在 *设置 › 集成* 中：它是否自动保存，以及是否保存到它自己的文件夹（BetterClipboard 不会监视那个文件夹）。

<a id="notepad"></a>
### Notepad++

[Notepad++](https://notepad-plus-plus.org/) 把未保存的“新”标签页的文本保存在备份文件中，而你关闭这样的标签页时，它就忘了这些文本。BetterClipboard 把它们保留在 **Notepad++** 标签页中，同时保留你在 Notepad++ 中打开的每个文件的完整路径，以及你在其中复制的所有内容。当你的历史中有来自 Notepad++ 的内容时，这个标签页才会显示。*设置 › 集成* 中有两个开关：*Notepad++ 未保存的标签页* 和 *在 Notepad++ 中打开的文件*。

- **未保存的标签页，保持最新。** 你停止在某个标签页中输入一分钟后，BetterClipboard 才从 Notepad++ 的备份中读取它（如果你一直在输入，最迟在它第一次改动后五分钟）。小的改动会在原位置更新该标签页的项目，卡片会标明编辑时间。一旦超过五分之一的文本消失（被删除或改写，按多次编辑累计），旧版本会作为单独的项目保留，新文本成为一个新项目。继续输入更多内容永远不会拆分标签页。卡片会显示标签页的名称（“new 3”），重命名后也是如此。
- **你打开的文件，如同复制了它的路径。** 在 Notepad++ 中打开一个文件，会把它的完整路径放入你的历史；之后再次打开它，会把这个项目从原来的日期移到最上方。BetterClipboard 会询问正在运行的 Notepad++ 打开了哪些文件。Notepad++ 启动时从上次会话恢复的文件不计入；启动它时附带的文件（在资源管理器中双击）计入。
- **第一次使用时，** 会导入 Notepad++ 当时记得的未保存标签页。之前打开过的文件不会导入。
- **从不碍事。** 读取它的文件时不会锁定，也从不更改 Notepad++ 的任何内容。BetterClipboard 只询问由其开发者签名的 Notepad++。*暂停采集*、*忽略的应用*（添加 `notepad++`）和大小限制同样适用。
- **删除某个标签页的项目** 会得到尊重：这段文本不会再回来，该标签页的下一次改动会成为一个新项目。
- **看不到的情况：** 文件仍在 Notepad++ 中打开时再次打开它（Notepad++ 只会切换到它的标签页）；Notepad++ 的 *设置 › 首选项 › 备份 › 启用会话快照和定期备份* 关闭时的未保存标签页（*设置 › 集成* 会说明）；以管理员身份运行、而 BetterClipboard 不是以管理员身份运行时的 Notepad++。

<a id="winr-history"></a>
### Win+R 历史

Windows 只记得你最近 26 条 Win+R 命令。BetterClipboard 会把你用 <kbd>Win</kbd>+<kbd>R</kbd> 运行的每条命令保存在 **运行** 标签页中，从 Windows 当前记得的那 26 条开始。标签页中有命令时才会显示：如果 Windows 一条也不记得，就从你运行的第一条命令开始显示。

- <kbd>Enter</kbd> 粘贴命令。<kbd>Ctrl</kbd>+<kbd>Enter</kbd> 会像“运行”对话框一样再次运行它；<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Enter</kbd> 以管理员身份运行。这两项也在项目菜单中。
- Windows 自己的列表永远不会被更改。
- Windows 只在命令成功运行时才记录它。当你再次运行最新的那条命令时，Windows 的列表不会变化，因此这次运行不会被看到（这条命令已经在标签页中了）。

<a id="powershell-and-command-prompt"></a>
### PowerShell 和命令提示符

- **Pwsh** 列出 [PowerShell](https://learn.microsoft.com/powershell/) 自己的历史文件：你在 PowerShell 7 或 Windows PowerShell 中输入的每条命令，最新的在前。搜索可以覆盖所有命令，包括 PowerShell 的上箭头已经不再加载的旧命令。
- **Cmd** 列出你在命令提示符窗口中输入的命令。命令提示符会在窗口关闭时忘掉它们，因此 BetterClipboard 每 30 秒读取一次你打开的窗口，并保留读到的内容。由其他程序启动的窗口（构建工具、AI 代理）会被跳过。在上次读取后 30 秒内关闭的窗口，会丢失此后输入的命令。

这两个标签页都不会塞满你的历史：只有当你粘贴、复制、固定或分组某条命令时，它才会成为历史项目。它仍只显示一次，位于命令之间它应在的位置：只有在你于最新一条命令之后用过它时，它才排在最上方。<kbd>Del</kbd> 会隐藏一条命令，直到你再次输入它；*永久忘记* 会永久排除它。PowerShell 的文件和命令提示符窗口永远不会被更改。

<a id="everything"></a>
### Everything

安装了 voidtools 的 [Everything](https://www.voidtools.com/) 时，**Everything** 标签页会列出你从 Everything 搜索结果中打开的文件和文件夹，最新的在前并标明打开次数，另外还有你在 Everything 中复制的所有内容。

- <kbd>Enter</kbd> 粘贴文件本身，就像资源管理器的 *复制* 一样。<kbd>Shift</kbd>+<kbd>Enter</kbd> 粘贴它的路径文字。
- 项目菜单中有 *打开*、*在资源管理器中显示* 和 *在 Everything 中显示*。你历史中任何位置的文件项目也都有 *在 Everything 中显示*。
- <kbd>Del</kbd> 会隐藏一个文件，直到你再次在 Everything 中打开它。Everything 中的任何内容都不会被更改。
- BetterClipboard 只与 voidtools 签名的 Everything 通信，并且只在标签页加载时才向它查询你打开过的文件。Everything 没有运行时，标签页会显示 Everything 保存在磁盘上的历史。
- Everything Lite 没有这方面的接口，因此不受支持。

<a id="claude-code-and-codex-prompts"></a>
### Claude Code 和 Codex 提示词

你发送给 [Claude Code](https://claude.com/product/claude-code) 或 [Codex](https://openai.com/codex/) 的每条提示词都会保存在 BetterClipboard 的加密数据库中，即使 Claude Code 自己的清理已经把旧提示词从它的历史中删除。

- **来源：** Claude Code 配置文件夹中的 `history.jsonl`（`%USERPROFILE%\.claude`，或 `CLAUDE_CONFIG_DIR`），以及 Codex 在 `%USERPROFILE%\.codex`（或 `CODEX_HOME`）中的会话文件和历史。
- **时机：** 首次启动时导入你以前发送的提示词。之后，每条新提示词都会在代理写入的那一刻进来；BetterClipboard 只读取新增的字节。
- **Claude 和 Codex 标签页** 每条提示词一张卡片，最新的在前，标明它的项目文件夹、你上次发送的时间和次数。<kbd>Enter</kbd> 粘贴它，<kbd>Ctrl</kbd>+<kbd>P</kbd> 把它保留到剪贴板历史中，<kbd>Del</kbd> 会删除它，直到你再次发送它。你粘贴或固定过的提示词只显示一次，按你使用它和上次发送它这两个时间中较晚的那个排列。
- **单独保存：** 提示词永远不会出现在 *全部* 中，也永远不计入历史的上限。
- **只有你的：** Codex 的子代理和 `codex exec` 运行会被排除。图片只计数，不保存。
- `bclip prompts` 可以在终端中列出和搜索它们。设置中该卡片上的 *删除已存储的内容…* 会删除已保留的内容（[删除来源留下的内容](#tabs-for-other-apps)）。

<a id="command-line-for-scripts-and-ai-agents"></a>
## 面向脚本和 AI 代理的命令行

`bclip` 让终端、脚本和 AI 编程代理（Claude Code、Codex、Copilot CLI……）可以使用你的历史：列出、搜索和 grep 它，按复制时的原样读取任意项目，把内容放回剪贴板，或等待你的下一次复制。它随应用一起提供，通过询问正在运行的 BetterClipboard 来工作——它自己从不打开加密的历史——并在需要时在后台启动 BetterClipboard。

> [!IMPORTANT]
> **它默认关闭。** 在 *设置 › 命令行（bclip）* 中打开它，然后单击 *将 bclip 添加到 PATH*（或使用 `-AddToPath` 安装）。它开启期间，任何以你的身份运行的程序都可以通过它读取你的剪贴板历史——这与你已经允许这些程序访问你的文件是同样程度的信任。其他 Windows 账户和网络都无法连接，每条命令只按名称记录到日志中，从不记录内容。

| 命令 | 作用 |
|---|---|
| `bclip list [-n 20] [-f FILTER] [-s 2h]` | 最近的项目：编号（`*` = 已固定）、类型、时间、来源应用、第一行。`FILTER` 可以是 `pinned`、`text`、`images`、`links` 或 `files`（包括复制的路径，类型为 `path`），也可以是标签页：`sharex`、`snipping`、`notepad++`、`run`、`pwsh`、`cmd`、`claude`、`codex`、`everything` |
| `bclip search <words…>` | 包含所有这些词的项目（子字符串匹配，任何语言） |
| `bclip grep [-i] <regex>` | 匹配的行，格式为 `id:line: text`，与 `grep -n` 相同 |
| `bclip get [ID \| -r N] [--format text\|html\|rtf\|files\|png] [-o FILE]` | 逐字节输出项目内容（默认：最新的项目）；图片需要 `-o file.png` |
| `bclip copy [ID] [--plain]` | 把项目放回剪贴板，就像在面板中选择它一样 |
| `bclip put <text>` 或 `… \| bclip put` | 把文字（或标准输入）复制到剪贴板和历史中 |
| `bclip pin [ID]` · `unpin [ID]` · `delete ID` | 永久保留一个项目、取消保留，或删除它 |
| `bclip forget ID` | 永久忘记：删除该项目，并且永不再记录其内容（只能在设置中撤销） |
| `bclip wait [-t 60]` | 等待你复制内容，然后输出它 |
| `bclip prompts [words…] [-a claude\|codex] [--all]` | 你归档的 Claude Code 和 Codex 提示词，最新的在前，每段文字一行（`--all`：每次发送一行）；提供的词用于搜索 |
| `bclip prompt ID [-o FILE]` | 一条归档的提示词，与你发送时完全一致 |
| `bclip status` | 版本、项目数量、归档的提示词、采集统计 |

使用 `pwsh`、`cmd`、`claude`、`codex` 和 `everything` 筛选器时，`bclip list` 显示你从这些标签页粘贴、复制或保留的内容。提示词本身在 `bclip prompts` 中。

任何命令加上 `--json` 都会输出结构化结果（编号、类型、时间、来源应用、格式、grep 匹配，以及图片的文件：路径、名称、格式、大小和日期）。退出代码：`0` 成功 · `1` 没有找到或超时 · `2` 用法错误 · `3` 无法连接 BetterClipboard 或命令行已关闭 · `4` 其他错误。`bclip help <command>` 会显示所有选项。`bclip` 的输出始终是英文，无论应用或 Windows 使用什么语言：脚本和代理依赖它。

```powershell
bclip get                                 # 我刚刚复制了什么？
bclip grep -i "exception|error" -s 1h     # 最近一小时复制的错误，格式为 id:line: text
bclip search invoice --json               # 给代理用的结构化结果
bclip get 42 -o shot.png                  # 一张图片，保存为代理可以打开的 PNG 文件
bclip wait -t 120                         # “复制堆栈跟踪，我来看”
git diff | bclip put                      # 把文字通过剪贴板交还给你
bclip list -f run -n 5                    # 最近五条 Win+R 命令
bclip prompts migration -a claude         # 我问过 Claude Code 哪些关于迁移的问题？
```

<a id="privacy"></a>
## 隐私

**你的剪贴板绝不会离开你的电脑。** BetterClipboard 没有遥测，也不需要账户，不会向任何人发送关于你、你的电脑或你的剪贴板的任何信息，你允许发送的错误报告除外。

- **它自己只发出一个请求：** 每天一次，它向 GitHub 查询本项目公开的版本列表（`https://api.github.com/repos/Nucs/BetterClipboard/releases`），请求中只注明应用的版本（[GitHub 的隐私声明](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)）。*设置 › 更新*，或使用 `-NoUpdateCheck` 安装，都可以关闭它。Microsoft Store 版不发出任何请求。
- **错误报告，只在你同意时发送：** 当 BetterClipboard 崩溃或停止响应时，它可以向开发者发送一份报告（发往运行在 Cloudflare 上的 `https://reports.nucs.dev`）：错误的类型、消息和它在代码中发生的位置，应用和 Windows 的版本，安装方式，本副本的一个随机编号，时间，以及你在其 *你当时在做什么？* 框中写下的内容（如果有）。在发送任何报告之前，它会先询问一次，并展示报告包含的内容；选择 *每次询问* 时，每份报告在发送前都会显示出来。报告会成为 GitHub 上的公开 issue；其中绝不会加入你的剪贴板内容，但错误消息中可能会出现文件或文件夹的名称。*设置 › 隐私* 可以更改这一选择，使用 `-NoErrorReports` 安装则会关闭错误报告。服务器会把报告保存 90 天，并记录你的网络地址所在的国家，但绝不记录地址本身（[Cloudflare 的隐私政策](https://www.cloudflare.com/privacypolicy/)）。
- **其他一切都由你单击触发：** *立即检查*、*更新并重启*、安装程序、你打开的链接。
- **静态加密：** 历史只对你的账户、在这台电脑上打开。
- **不会记录：** 标记为私密的复制、46 款密码管理器，以及你 *永久忘记* 的任何内容。
- **读取的来源，每个默认开启，并在设置中各有开关：** Windows 自己的剪贴板历史、你的截图文件夹、Notepad++、Win+R 列表、PowerShell 和命令提示符的历史、Everything，以及你发送给 Claude Code 和 Codex 的提示词。它们只会被读取，绝不会被更改。
- **命令行默认关闭：** *命令行（bclip）* 开启时，以你的身份运行的程序可以通过它读取历史。

除更新检查外，**除非用户或安装、操作本程序的人明确要求，本程序不会向其他联网系统传输任何信息。**

<a id="build-from-source"></a>
## 从源代码构建

需要 Windows 上的 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

```powershell
dotnet build BetterClipboard.sln
dotnet test --solution BetterClipboard.sln        # 剪贴板测试在私有窗口站中运行，
                                                  # 因此永远不会动到你真实的剪贴板
pwsh tools/release/package.ps1 -Version 0.1.0     # 与发布完全相同的 zip 和 .7z 包 + SHA256SUMS.txt
pwsh tools/release/package-msix.ps1 -Version 0.1.0 -Architectures x64 -NewTestCertificate
                                                  # Microsoft Store 安装包，为测试电脑签名
```

> [!TIP]
> 试验时请把 `BETTERCLIPBOARD_DATA_DIR` 设置为一个临时文件夹，以免弄乱你真实的历史。

要把你自己的构建作为已安装的应用来运行，请把它发布到本机的 dev-builds 文件夹（`%LOCALAPPDATA%\BetterClipboard\dev-builds`）；已安装应用的更新按钮随后就会提供它：

```powershell
pwsh tools/release/publish-dev.ps1             # 把 HEAD 的提交（从不包含未提交的更改）构建为 X.Y.Z-dev.N.g<sha>
pwsh tools/release/publish-dev.ps1 -Install    # 第一次使用时：立即安装它（已安装的 0.2.9 或更早版本无法
                                               # 读取该文件夹）；之后交给更新按钮
```

开发版本的更新按钮也总会提供 GitHub 上最新的发布版，作为回到正式版的途径。
发布版本由 [`.github/workflows/release.yml`](../../.github/workflows/release.yml) 从 `v*` 标签构建。
翻译就在构建之中，每种语言一个文件：[docs/localization.md](../localization.md) 说明了如何添加语言或修正某条文字。

<a id="license"></a>
## 许可证

[MIT](../../LICENSE)。第三方组件列在 [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md) 中，也列在应用的 *设置 › 第三方* 中，同时列出它协作的应用（Claude Code、Codex、Everything、PowerShell 和 ShareX），各附官方链接。BetterClipboard 与 Anthropic、Microsoft、OpenAI、voidtools 或 ShareX 团队均无关联。
