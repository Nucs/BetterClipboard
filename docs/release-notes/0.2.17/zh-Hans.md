[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.17) / **简体中文**

<!-- source sha256:0f0f8dfed76d1231960ec6510f6571805875f396043e2b6cae4eb3bc429a12b9 -->

BetterClipboard 0.2.17

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**按你的喜好排列卡片。** 在“设置 › 面板 › 卡片显示的内容”中，现在可以决定卡片的每个部分显示在哪里：来源应用、时间、你的标题和图标，可以显示在复制内容的上方或下方，可以仅在鼠标停在卡片上时显示，也可以完全不显示。选项旁边的示例会立即显示效果；“随机”会换上一种随机的外观，“撤销”则会退回上一步。

**为复制的内容留出更多空间。** 搜索框现在收在放大镜后：直接开始输入、按 Ctrl+F 或单击放大镜即可打开。在“设置 › 面板 › 搜索框”中可以让它始终显示；关闭“底栏”，则会隐藏显示按键提示的那一行。

**标题也可以放在内容下方。** 在“设置 › 面板 › 卡片标题”中选择一个位置，所有标题都会立即移到那里，但你单独设置过位置的标题除外。

| 下载 | 说明 |
|---|---|
| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | 由 Microsoft 签名，并由商店保持更新 |
| [`install.ps1`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/install.ps1) | `irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 \| iex` |
| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/BetterClipboard-0.2.17-win-x64.zip) · [ARM64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/BetterClipboard-0.2.17-win-arm64.zip) | 便携版：完整的应用和 `bclip`，自带运行时；解压到任意位置后运行 `BetterClipboard.exe` |
| [x64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/BetterClipboard-0.2.17-win-x64.7z) · [ARM64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/BetterClipboard-0.2.17-win-arm64.7z) | 相同的文件，体积更小（7-Zip） |
| [`SHA256SUMS.txt`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/SHA256SUMS.txt) | 每个 zip 和 .7z 的 SHA-256；安装程序和更新按钮会校验它 |
| [Chocolatey 包](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.17/betterclipboard.0.2.17.nupkg) | 内含 .7z 压缩包；尚未发布到 Chocolatey 源 |

- 未经代码签名：用浏览器下载的 zip 可能触发 SmartScreen；PowerShell 安装程序、更新按钮和 Microsoft Store 版不受影响。请用 `SHA256SUMS.txt` 核对下载的文件。
