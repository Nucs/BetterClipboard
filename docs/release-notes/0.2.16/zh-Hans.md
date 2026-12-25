[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.16) / **简体中文**

<!-- source sha256:b24e5f03218e84c55378200d23fe0ec4efc5d78b139205fd2d000476f32b3a85 -->

BetterClipboard 0.2.16

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**选择卡片显示的内容。** 在“设置 › 面板 › 卡片显示的内容”中，可以隐藏卡片的任何部分：来源应用、时间、图标、你的标题，甚至文本或图片。取消勾选“第一行”，卡片就只显示你复制的内容。勾选时，示例卡片会立即显示效果。

**“设置”中的侧边菜单。** “设置”现在会在左侧列出所有分类，并在当前分类下列出其中的设置。点击标题，或按下标题旁的数字，即可前往。需要你留意的内容（例如有更新可用）会在菜单中标出；搜索时，菜单只保留匹配的设置，页面上匹配的文字也会全部突出显示。

**按要求关闭。** 现在，任务管理器的 *结束任务*、`taskkill` 和脚本都可以关闭 BetterClipboard，即使设置、面板或编辑器正开着也可以，Windows 也不再把它记录为停止响应的程序。你正在编辑的文本会保留到下次启动。

**错误报告，先征得你的同意。** BetterClipboard 会询问一次：在它崩溃或停止响应时，能否向开发者发送报告——内容是错误以及它在代码中发生的位置，绝不包含你的剪贴板内容。你可以附上一句话，说明当时在做什么。报告会成为 GitHub 上的公开 issue，你可以在“设置 › 隐私”中更改选择。

**连续复制更可靠。** 即使其他应用短暂占用剪贴板，BetterClipboard 现在也能在你快速连续复制时保留更多项目。不过，在 BetterClipboard 读取之前，新复制的内容仍可能覆盖上一次复制的内容。

**修复：历史记录与设置**
- 鼠标滚轮在“设置”中的上限输入框上滚动一格，不会再删除大部分历史。更改后的上限在你关闭“设置”时才生效，输入框下方会说明将删除多少个项目。
- 历史文件损坏不会再让 BetterClipboard 停止工作：它会保存所有仍可读取的内容，并保留损坏的文件。
- 如果启动时其他应用锁定了 `settings.json`，采集会保持暂停，直到可以读取该文件，文件也不会再被覆盖。
- 即使 `settings.json` 被锁定或驱动器已满，在“设置”中所做的更改也会立即生效。
- 暂停采集期间复制的内容，在恢复采集后不会再进入历史记录。
- “永久忘记”现在也能找到含有表情符号的文本的其他副本。

**修复：Win+V 与输入**
- 在面板仍在打开时再次按下 Win+V，不会再让 BetterClipboard 崩溃。
- 刚启动或更新完毕时按 Win+V，不会再打开两个面板或显示空白面板。
- 松开 Windows 键后继续按住 V，不会再让下次按 Win+V 时没有反应。
- 按 Win+V 后立即输入，不会再漏掉第一个字母或粘贴错误的卡片。
- 按 Win+V 或 Ctrl+F 后立即输入，文字不会再出现在面板后面的应用中，Esc 键也始终有效。
- 关闭“将键盘留给你的应用”后，面板打开时总能获得键盘焦点。
- “设置”窗口打开时不会再被面板挡住。

**修复：复制、截图与标签页**
- 在其他应用中复制时，不会再因为 BetterClipboard 而卡住或失败。
- 历史变大后，复制不会再变慢。
- 驱动器写满过之后，或文件夹被删除、重命名或替换后，截图、提示词和 Notepad++ 标签页仍会继续出现。
- 即使截图文件被其他程序占用，或 BetterClipboard 在补取截图时退出，截图也不会再丢失。
- 两块 4K 屏幕的截图不会再被跳过。
- Claude Code 或 Codex 历史中的一行损坏，不会再挡住之后的提示词。
- 在 Pwsh、Cmd 和 Everything 标签页中快速删除的命令和文件，不会再重新出现。
- 你从 Notepad++ 标签页复制的文本，在该标签页改动后会保持原样，卡片也不会再显示另一个标签页的文本。
- 搜索一两个字母时，所有语言都不再区分大小写：*ö* 可以找到 *Öl*。
- 属于多个分组的卡片，其分组图标之间不会再显示小方框。

**修复：语言与主题**
- 中文不会再以日文字体显示，屏幕阅读器也会使用你所选语言的语音。
- 中文、希伯来语、俄语和西班牙语界面中读起来不对的文字已更正。
- 空的“文件”标签页中的提示会以你选择的语言显示。
- 从任务管理器关闭“选择语言”窗口，不会再被当作你的选择。
- 在 BetterClipboard 询问你的语言时按下 Win+V，面板不会再停留在 Windows 的语言。
- “选择语言”窗口的关闭按钮在任何主题下都看得见。
- 在深色主题下，“设置”中搜索到的文字清晰可读。

**修复：安装、更新与退出**
- `-InstallDir` 会拒绝已有其他文件的文件夹，不会再删除那些文件；你放在 BetterClipboard 自己文件夹中的文件也会保留。
- 可以直接安装到驱动器根目录下的文件夹（例如 `D:\BetterClipboard`），也可以安装到用任何文字命名的文件夹中。
- 更新失败后，BetterClipboard 会重新启动；只有 PowerShell 7 的电脑也可以更新。
- 便携版更新失败时，会将旧文件放回原处，不会再删除它们。
- 在 Windows 11 24H2 及更高版本上，Microsoft Store 更新会等到你离开电脑时才进行，不会再在电脑睡眠时结束 BetterClipboard。
- Microsoft Store 版的首次启动窗口在迁移你的历史记录时，Windows 和任务管理器也能将其关闭。
- BetterClipboard 总会在 15 秒内退出。
- “将 bclip 添加到 PATH”以及打开链接、文件夹和文件，不会再拖慢 BetterClipboard。
- 如果你打开 BetterClipboard 时它无法启动，它会说明原因。
- 退出 BetterClipboard 后，它的通知不会再留在屏幕上。
- `bclip` 的帮助和错误提示会列出所有历史记录筛选条件。

| 下载 | 说明 |
|---|---|
| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | 由 Microsoft 签名，并由商店保持更新 |
| [`install.ps1`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/install.ps1) | `irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 \| iex` |
| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-x64.zip) · [ARM64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-arm64.zip) | 便携版：完整的应用和 `bclip`，自带运行时；解压到任意位置后运行 `BetterClipboard.exe` |
| [x64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-x64.7z) · [ARM64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-arm64.7z) | 相同的文件，体积更小（7-Zip） |
| [`SHA256SUMS.txt`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/SHA256SUMS.txt) | 每个 zip 和 .7z 的 SHA-256；安装程序和更新按钮会校验它 |
| [Chocolatey 包](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/betterclipboard.0.2.16.nupkg) | 内含 .7z 压缩包；尚未发布到 Chocolatey 源 |

- 未经代码签名：用浏览器下载的 zip 可能触发 SmartScreen；PowerShell 安装程序、更新按钮和 Microsoft Store 版不受影响。请用 `SHA256SUMS.txt` 核对下载的文件。
