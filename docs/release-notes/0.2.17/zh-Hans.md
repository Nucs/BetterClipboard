[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.17) / **简体中文**

<!-- source sha256:51f5ed3148916e374309b4f2fe40c2e1733362173882596d13132530cda3b9cf -->

BetterClipboard 0.2.17

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**一次使用多张卡片。** 按住 Ctrl 单击一张卡片，每张卡片旁边就会出现一个复选框：单击想要的卡片即可；按住 Shift 单击另一张，中间的卡片也会一起选中。框里的数字表示顺序，按 Enter 就会全部粘贴，例如把四张截图放进同一条聊天消息；在终端中则会粘贴它们的路径，全部写在一行里。也可以把它们一起拖到其他程序里，按 Ctrl+C 复制，或者一起固定、分组、删除。

**放到哪里都可以。** 从面板拖出的卡片，现在也能放到不接受拖放的地方：正在重命名的文件、“运行”对话框、文件资源管理器的地址栏、简单的文本框、传统控制台和远程桌面。指针旁会显示“粘贴到此处”，卡片的内容就会准确地粘贴在那里。拖动期间面板会让开；如果你改变主意，它会重新出现。

**按你的喜好排列卡片。** 在“设置 › 面板 › 卡片显示的内容”中，现在可以决定卡片的每个部分显示在哪里：来源应用、时间、你的标题和图标，可以显示在复制内容的上方或下方，可以仅在鼠标停在卡片上时显示，也可以完全不显示。选项旁边的示例会立即显示效果；“随机”会换上一种随机的外观，“撤销”则会退回上一步。

**为复制的内容留出更多空间。** 搜索框现在收在放大镜后：直接开始输入、按 Ctrl+F 或单击放大镜即可打开。在“设置 › 面板 › 搜索框”中可以让它始终显示；关闭“底栏”，则会隐藏显示按键提示的那一行。

**标题也可以放在内容下方。** 在“设置 › 面板 › 卡片标题”中选择一个位置，所有标题都会立即移到那里，但你单独设置过位置的标题除外。

**用图片介绍新增内容。** 每次更新后，会有一个窗口用会动的图片介绍新版本带来的内容，继续向下滚动就能看到之前的版本。它会在你稍作停顿时打开，不会占用你的键盘。BetterClipboard 图标的菜单随时可以打开它；在“设置 › 更新 › 新增内容”中，可以让它不再自动打开。

**修复：粘贴**
- 在图片的大预览刚要打开时单击图片，也会粘贴这张图片。
- 在文件资源管理器中开着文件夹时，粘贴到记事本和其他文本框里不会再偶尔失败。
- 单击卡片粘贴后立即按 Win+V，会打开面板，不会再在文本中留下一个“v”。
- 用右侧的 Shift 键按 Shift+Enter，也会粘贴为纯文本，与左侧的 Shift 键一样。

**修复：设置与主题**
- 在“设置”还在打开时按数字键，会转到对应的部分，不会再跳到页面末尾。
- BetterClipboard 的主题与 Windows 不同时，Microsoft Store 版的首次启动窗口也能看清。
- 希伯来语界面中，冒号、破折号或括号两侧的词不会再互换位置。

| 下载 | 说明 |
|---|---|
| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | 由 Microsoft 签名，并由商店保持更新 |
| [`install.ps1`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/install.ps1) | `irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 \| iex` |
| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/BetterClipboard-0.2.17-win-x64.zip) · [ARM64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/BetterClipboard-0.2.17-win-arm64.zip) | 便携版：完整的应用和 `bclip`，自带运行时；解压到任意位置后运行 `BetterClipboard.exe` |
| [x64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/BetterClipboard-0.2.17-win-x64.7z) · [ARM64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/BetterClipboard-0.2.17-win-arm64.7z) | 相同的文件，体积更小（7-Zip） |
| [`SHA256SUMS.txt`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/SHA256SUMS.txt) | 每个 zip 和 .7z 的 SHA-256；安装程序和更新按钮会校验它 |
| [Chocolatey 包](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/betterclipboard.0.2.17.nupkg) | 内含 .7z 压缩包；尚未发布到 Chocolatey 源 |

- 未经代码签名：用浏览器下载的 zip 可能触发 SmartScreen；PowerShell 安装程序、更新按钮和 Microsoft Store 版不受影响。请用 `SHA256SUMS.txt` 核对下载的文件。
