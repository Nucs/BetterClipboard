[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.16) / **简体中文**

<!-- source sha256:759355a80368b086b9cc319531ecec80a2f289063ebd5ad7f471369338071924 -->

BetterClipboard 0.2.16

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**按要求关闭。** 现在，任务管理器的 *结束任务*、`taskkill` 和脚本都可以关闭 BetterClipboard，即使设置、面板或编辑器正开着也可以，Windows 也不再把它记录为停止响应的程序。你正在编辑的文本会保留到下次启动。

**修复**
- 你从 Notepad++ 标签页复制的文本，可能会在该标签页再次改动时从历史记录中消失，一个标签页的卡片也可能显示另一个标签页的文本。现在你的副本会保持原样，标签页的改动会成为一张新卡片。
- 在面板仍在打开时再次按下 Win+V，可能会让 BetterClipboard 在几秒钟后崩溃。现在它会继续运行。
- 当任务管理器或其他程序关闭“选择语言”窗口时，当时高亮的语言会被保存为你的选择。现在，BetterClipboard 会在下次启动时再次询问。
- 当 Microsoft Store 版的首次启动窗口正在从另一份副本迁移你的历史记录时，Windows 和其他程序无法关闭它。现在它会关闭，下次启动时会从原始历史记录重新开始迁移。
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
