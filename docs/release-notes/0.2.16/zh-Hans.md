[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.16) / **简体中文**

<!-- source sha256:629ea5b1e3f20d488bcba5d658d8ed7ae3a9f702b2c05e894c8460b3bbfd69e2 -->

BetterClipboard 0.2.16

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**选择卡片显示的内容。** 在“设置 › 面板 › 卡片显示的内容”中，可以隐藏卡片的任何部分：来源应用、时间、图标、你的标题，甚至文本或图片。取消勾选“第一行”，卡片就只显示你复制的内容。勾选时，示例卡片会立即显示效果。

**按要求关闭。** 现在，任务管理器的 *结束任务*、`taskkill` 和脚本都可以关闭 BetterClipboard，即使设置、面板或编辑器正开着也可以，Windows 也不再把它记录为停止响应的程序。你正在编辑的文本会保留到下次启动。

**错误报告，先征得你的同意。** BetterClipboard 会询问一次：在它崩溃或停止响应时，能否向开发者发送报告——内容是错误以及它在代码中发生的位置，绝不包含你的剪贴板内容。你可以附上一句话，说明当时在做什么。报告会成为 GitHub 上的公开 issue，你可以在“设置 › 隐私”中更改选择。

**修复**
- 在“设置”中，鼠标滚轮在“项目数量上限”上滚动一格，就可能删除大部分历史。现在，更改后的上限在你关闭“设置”时才生效，输入框下方会说明将删除多少个项目。
- 历史文件的一部分损坏时，BetterClipboard 会无法启动，或者虽然运行却不再保存新的复制内容。现在它会保存所有仍可读取的内容并告知你，损坏的文件也会保留。
- 启动时如果另一个程序正在使用 `settings.json`，BetterClipboard 会以默认设置运行，之后还会用默认设置覆盖你的设置。现在它最多等待 5 分钟，并且绝不会覆盖未能读取的设置。
- 使用 `-InstallDir` 安装到已有其他文件的文件夹时，那些文件会被删除。现在这样的文件夹会被拒绝，你放在 BetterClipboard 自己文件夹中的文件在更新和卸载后也会保留。
- 电脑睡眠时到达的 Microsoft Store 更新，可能会把 BetterClipboard 当作停止响应而结束。现在，在 Windows 11 24H2 及更高版本上，更新会在 BetterClipboard 运行期间等待，待键盘和鼠标闲置一分钟后，BetterClipboard 会重启到新版本。
- 你从 Notepad++ 标签页复制的文本，可能会在该标签页再次改动时从历史记录中消失，一个标签页的卡片也可能显示另一个标签页的文本。现在你的副本会保持原样，标签页的改动会成为一张新卡片。
- 在面板仍在打开时再次按下 Win+V，可能会让 BetterClipboard 在几秒钟后崩溃。现在它会继续运行。
- 当任务管理器或其他程序关闭“选择语言”窗口时，当时高亮的语言会被保存为你的选择。现在，BetterClipboard 会在下次启动时再次询问。
- 当 Microsoft Store 版的首次启动窗口正在从另一份副本迁移你的历史记录时，Windows 和其他程序无法关闭它。现在它会关闭，下次启动时会从原始历史记录重新开始迁移。
- 属于两个或更多分组的卡片，其分组图标之间会显示小方框。现在不再显示。
- 某个卡住的步骤可能会让 BetterClipboard 无法退出。现在每次退出都会在 15 秒内结束。
- *将 bclip 添加到 PATH* 可能会让 BetterClipboard 卡住几秒钟，打开链接、文件夹和文件也可能会拖慢面板。现在它们都在后台运行。

| 下载 | 说明 |
|---|---|
| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | 由 Microsoft 签名，并由商店保持更新 |
| [`install.ps1`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/install.ps1) | `irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 \| iex` |
| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-x64.zip) · [ARM64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-arm64.zip) | 便携版：完整的应用和 `bclip`，自带运行时；解压到任意位置后运行 `BetterClipboard.exe` |
| [x64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-x64.7z) · [ARM64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/BetterClipboard-0.2.16-win-arm64.7z) | 相同的文件，体积更小（7-Zip） |
| [`SHA256SUMS.txt`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/SHA256SUMS.txt) | 每个 zip 和 .7z 的 SHA-256；安装程序和更新按钮会校验它 |
| [Chocolatey 包](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.16/betterclipboard.0.2.16.nupkg) | 内含 .7z 压缩包；尚未发布到 Chocolatey 源 |

- 未经代码签名：用浏览器下载的 zip 可能触发 SmartScreen；PowerShell 安装程序、更新按钮和 Microsoft Store 版不受影响。请用 `SHA256SUMS.txt` 核对下载的文件。
