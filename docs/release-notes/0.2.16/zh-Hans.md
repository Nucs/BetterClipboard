[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.16) / **简体中文**

<!-- source sha256:3a25993c3071cf0ce60a5b03229608d10a70b49d43aeaa722e7bbe8d99604f6c -->

BetterClipboard 0.2.16

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**选择卡片显示的内容。** 在“设置 › 面板 › 卡片显示的内容”中，可以隐藏卡片的任何部分：来源应用、时间、图标、你的标题，甚至文本或图片。取消勾选“第一行”，卡片就只显示你复制的内容。勾选时，示例卡片会立即显示效果。

**“设置”中的侧边菜单。** “设置”现在会在左侧列出所有分类，并在当前分类下列出其中的设置。点击标题，或按下标题旁的数字，即可前往。需要你留意的内容（例如有更新可用）会在菜单中标出；搜索时，菜单只保留匹配的设置，页面上匹配的文字也会全部突出显示。

**按要求关闭。** 现在，任务管理器的 *结束任务*、`taskkill` 和脚本都可以关闭 BetterClipboard，即使设置、面板或编辑器正开着也可以，Windows 也不再把它记录为停止响应的程序。你正在编辑的文本会保留到下次启动。

**错误报告，先征得你的同意。** BetterClipboard 会询问一次：在它崩溃或停止响应时，能否向开发者发送报告——内容是错误以及它在代码中发生的位置，绝不包含你的剪贴板内容。你可以附上一句话，说明当时在做什么。报告会成为 GitHub 上的公开 issue，你可以在“设置 › 隐私”中更改选择。

**连续复制更可靠。** 即使其他应用短暂占用剪贴板，BetterClipboard 现在也能在你快速连续复制时保留更多项目。不过，在 BetterClipboard 读取之前，新复制的内容仍可能覆盖上一次复制的内容。

**修复**
- 在“设置”中，鼠标滚轮在“项目数量上限”上滚动一格，就可能删除大部分历史。现在，更改后的上限在你关闭“设置”时才生效，输入框下方会说明将删除多少个项目。
- 历史文件的一部分损坏时，BetterClipboard 会无法启动，或者虽然运行却不再保存新的复制内容。现在它会保存所有仍可读取的内容并告知你，损坏的文件也会保留。
- 如果启动时其他应用锁定了 `settings.json`，BetterClipboard 会等待最多 5 分钟。如果文件仍被锁定，采集会保持暂停，直到 BetterClipboard 能读取你的设置，包括要忽略哪些应用。它不再覆盖无法读取的设置。
- 如果你在暂停采集期间复制了内容，恢复采集时可能会将其加入历史记录。现在这部分内容不会被收录。
- BetterClipboard 过早读取剪贴板，可能导致某些应用在复制时卡住或复制失败。现在 BetterClipboard 会等待这些应用完成复制。
- 使用 `-InstallDir` 安装到已有其他文件的文件夹时，那些文件会被删除。现在这样的文件夹会被拒绝，你放在 BetterClipboard 自己文件夹中的文件在更新和卸载后也会保留。
- 当其他程序占用 `settings.json` 或驱动器已满时，在“设置”中所做的更改（包括“暂停采集”）不起作用。现在更改会立即生效，并在可以保存时尽快保存。
- 当截图、提示词或 Notepad++ 标签页所在的文件夹被删除、重命名或替换后，新的内容不再出现，驱动器写满过之后，提示词和标签页也是如此；两块 4K 屏幕的截图会因过大而被跳过。现在这些都已修复。
- 如果另一个程序仍打开着截图文件、驱动器已满，或 BetterClipboard 在补取截图时退出，截图就会丢失。现在每张截图都会尽快出现，最迟在下次启动之后。
- Claude Code 或 Codex 历史中的一行损坏，会让之后的所有提示词都无法出现。现在不会了。
- 在 Pwsh、Cmd 和 Everything 标签页中连续删除多条命令或多个文件时，其中一些会重新出现。现在不会了。
- “永久忘记”可能会留下含有表情符号的文本的其他副本；搜索一两个字母时，英语以外的字母会区分大小写：*ö* 找不到 *Öl*。现在这些都已修复。
- 历史越大，每次复制耗时越长，限制了保留天数或条目数量时尤其明显。现在不会了。
- 直接安装到驱动器根目录下的文件夹（例如 `D:\BetterClipboard`）会失败；文件夹名称使用的文字与 Windows 的语言不同时（例如英文 Windows 上的希伯来文用户名）也会失败。现在两者都可以安装，更新失败后 BetterClipboard 会重新启动，只有 PowerShell 7 的电脑也可以更新。
- 便携版更新失败后，文件夹中可能混有两个版本的文件，旧文件却已不在。现在旧文件会放回原处，放不回的也会保留。
- 电脑睡眠时到达的 Microsoft Store 更新，可能会把 BetterClipboard 当作停止响应而结束。现在，在 Windows 11 24H2 及更高版本上，更新会在 BetterClipboard 运行期间等待，待键盘和鼠标闲置一分钟后，BetterClipboard 会重启到新版本。
- 你从 Notepad++ 标签页复制的文本，可能会在该标签页再次改动时从历史记录中消失，一个标签页的卡片也可能显示另一个标签页的文本。现在你的副本会保持原样，标签页的改动会成为一张新卡片。
- 在面板仍在打开时再次按下 Win+V，可能会让 BetterClipboard 在几秒钟后崩溃。现在它会继续运行。
- 刚启动或更新完毕时按 Win+V，可能会打开两个面板或显示空白面板。
- 如果先松开 Windows 键，继续按住 V 直到它开始重复输入，下次按 Win+V 时可能没有反应。
- 按 Win+V 后立即输入搜索词，可能会漏掉第一个字母，导致粘贴了错误的卡片。关闭“将键盘留给你的应用”时，面板也可能在打开后未能获得键盘焦点。
- 按 Win+V 或 Ctrl+F 后立即输入搜索词，文字可能会出现在面板后面的应用中。此时按 Esc 键也可能没有反应，直到再次按下并松开 Windows 键。
- 面板打开时进入“设置”，“设置”窗口可能会被面板挡住。现在会先关闭面板。
- 在深色主题下，“设置”中搜索到的文字以黑色显示在深蓝色背景上，难以看清。现在可以看清了。
- 当任务管理器或其他程序关闭“选择语言”窗口时，当时高亮的语言会被保存为你的选择。现在，BetterClipboard 会在下次启动时再次询问。
- 在 BetterClipboard 询问你的语言时按下 Win+V，面板会一直使用 Windows 的语言，直到下次启动。现在面板始终使用你选择的语言。
- 无论你选择了哪种语言，空的“文件”标签页中的提示都是英文。现在它会以你选择的语言显示。
- 当 BetterClipboard 使用的语言与 Windows 不同时，中文会以日文字体显示，屏幕阅读器也可能使用错误的语音。现在两者都会跟随你选择的语言。
- 中文、希伯来语、俄语和西班牙语界面中的一些文字读起来不对，例如“设置”中关于最新提示词的那一行。现在已更正。
- 当 Microsoft Store 版的首次启动窗口正在从另一份副本迁移你的历史记录时，Windows 和其他程序无法关闭它。现在它会关闭，下次启动时会从原始历史记录重新开始迁移。
- 属于两个或更多分组的卡片，其分组图标之间会显示小方框。现在不再显示。
- 当 BetterClipboard 设为深色而 Windows 为浅色（或相反）时，“选择语言”窗口的关闭按钮看不见。现在可以看见了。
- 某个卡住的步骤可能会让 BetterClipboard 无法退出。现在每次退出都会在 15 秒内结束。
- *将 bclip 添加到 PATH* 可能会让 BetterClipboard 卡住几秒钟，打开链接、文件夹和文件也可能会拖慢面板。现在它们都在后台运行。
- `bclip` 的帮助和错误提示现在会列出所有历史记录筛选条件，包括 `snipping` 和 `notepad++`。

| 下载 | 说明 |
|---|---|
| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | 由 Microsoft 签名，并由商店保持更新 |
| [`install.ps1`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/install.ps1) | `irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 \| iex` |
| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-x64.zip) · [ARM64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-arm64.zip) | 便携版：完整的应用和 `bclip`，自带运行时；解压到任意位置后运行 `BetterClipboard.exe` |
| [x64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-x64.7z) · [ARM64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-arm64.7z) | 相同的文件，体积更小（7-Zip） |
| [`SHA256SUMS.txt`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/SHA256SUMS.txt) | 每个 zip 和 .7z 的 SHA-256；安装程序和更新按钮会校验它 |
| [Chocolatey 包](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/betterclipboard.0.2.16.nupkg) | 内含 .7z 压缩包；尚未发布到 Chocolatey 源 |

- 未经代码签名：用浏览器下载的 zip 可能触发 SmartScreen；PowerShell 安装程序、更新按钮和 Microsoft Store 版不受影响。请用 `SHA256SUMS.txt` 核对下载的文件。
