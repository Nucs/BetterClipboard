[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.15) / **简体中文**

<!-- source sha256:46f42b7e877fd17831de19cea8b73a91122f2e7b966d5f73f30d0b6333d2ba47 -->

BetterClipboard 0.2.15

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**崩溃后自动恢复。** 如果 BetterClipboard 崩溃，或者一分钟没有响应，现在会有一个小助手在通知区域中重新启动它。如果当时面板是打开的，面板也会重新打开，但十分钟内最多一次。在十分钟内第五次出现这种情况时，小助手会停止尝试，用一条通知说明这一点，并留下一个可以启动 BetterClipboard 的图标。退出 BetterClipboard、更新它，或在任务管理器中 *结束任务*，都不会让它重新启动；*设置 › 应用 › 崩溃后重新启动* 可以关闭这个小助手。任务管理器会把小助手列为第二个 BetterClipboard 进程。

**标题优先。** 当你搜索的词出现在卡片的标题中时，面板现在只列出标题匹配的卡片，底部会显示按标题找到了多少张卡片。一旦没有标题匹配，按文本匹配的卡片就会重新出现。

**及时提醒更新。** 除 Microsoft Store 版外，BetterClipboard 现在会在更新按钮旁用一个提示建议你更新到新版本：新版本发布后你第一次打开面板时提醒一次，两天后再提醒一次，第七天再提醒一次，之后每周一次。提示中有 *更新并重启*、*新增内容*（直接在提示中展开发行说明）和 *跳过此版本*。提示显示时，输入和粘贴照常进行；关闭 *自动检查更新* 后，它永远不会出现。

**错误会指明行号。** 当 BetterClipboard 出现问题时，它的日志现在会写明问题出在其代码的哪个文件、哪一行，因此你报告的问题能更快地查明和修复。

**修复**
- BetterClipboard 在更新其面板或窗口时，如果出现意外错误，可能会不声不响地关闭。现在，这类错误会连同发生的位置一起写入它的日志，BetterClipboard 则会继续运行。
- 通过 Intune、RMM 工具或管理员为所有用户安装或更新 BetterClipboard 时，会为所有正在运行它的人关闭它，之后也不会再启动。现在它会在每个人自己的会话中为其重新启动。以 SYSTEM 或其他账户运行的 Chocolatey 升级也会这样做，从本版本之后的升级开始生效。
- 在 Microsoft Store 版的首次启动窗口（欢迎页面或“选择语言”窗口）打开时更新它，会让它一直关闭，直到你自己再次打开。从本版本之后的更新开始，该窗口会回到你离开的地方。

| 下载 | 说明 |
|---|---|
| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | 由 Microsoft 签名，并由商店保持更新 |
| [`install.ps1`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.15/install.ps1) | `irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 \| iex` |
| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.15/BetterClipboard-0.2.15-win-x64.zip) · [ARM64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.15/BetterClipboard-0.2.15-win-arm64.zip) | 便携版：完整的应用和 `bclip`，自带运行时；解压到任意位置后运行 `BetterClipboard.exe` |
| [x64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.15/BetterClipboard-0.2.15-win-x64.7z) · [ARM64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.15/BetterClipboard-0.2.15-win-arm64.7z) | 相同的文件，体积更小（7-Zip） |
| [`SHA256SUMS.txt`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.15/SHA256SUMS.txt) | 每个 zip 和 .7z 的 SHA-256；安装程序和更新按钮会校验它 |
| [Chocolatey 包](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.15/betterclipboard.0.2.15.nupkg) | 内含 .7z 压缩包；尚未发布到 Chocolatey 源 |

- 未经代码签名：用浏览器下载的 zip 可能触发 SmartScreen；PowerShell 安装程序、更新按钮和 Microsoft Store 版不受影响。请用 `SHA256SUMS.txt` 核对下载的文件。
