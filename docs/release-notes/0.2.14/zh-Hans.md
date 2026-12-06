[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.14) / **简体中文**

<!-- source sha256:e9fc1c817e7b6adbd85a551ae620c26b1116efbc2a97643a9f9b2a788fc7e26e -->

BetterClipboard 0.2.14

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**编辑卡片。** `F2` 会在编辑器中打开卡片的文本。*保存*（`Ctrl+S`）会在原处修改卡片，*另存为副本*（`Ctrl+Shift+S`）会添加一张新卡片，`Esc` 则会把草稿留到以后，重启后也不会丢失。

**模糊搜索。** 搜索框末尾的 *FUZZ*（`Alt+F`）能找到拼写不同的词：重音、拼写错误、缩写、读音以及用错的键盘布局都算数（`invoce`、`clpbrd`，以及能找到“привет”的 `ghbdtn`），最佳匹配排在最前。

**卡片标题。** `Ctrl+T` 可以为卡片起一个你自己的标题，以粗体显示在第一行的开头或末尾，或者单独占一行。搜索也能按标题找到它。

**自选字体。** *设置 › 面板 › 文本字体* 用于设置复制的文本在卡片、查看器、速览和编辑器中所用的字体，可以统一设置，也可以分别设置。

**192 个分组图标。** 分组栏的 *+* 提供分成八类的 192 个图标，并带有搜索框（`杯子`、`垃圾桶`、`wifi`）。

**搜索等你停顿。** 搜索现在会在你停止输入 0.4 秒后才运行，因此你输入时列表保持不动。`Enter` 和方向键无需等待。

**搜索框中的光标。** 当你的应用保留键盘时，搜索框现在会显示一个闪烁的光标，`Ctrl+A` 会选中整个搜索内容。

**按你的方式悬停速览。** 图片的速览只在图片本身上打开，长文本的速览默认关闭；*设置 › 面板 › 悬停速览* 可以分别设置每种速览、它的延迟以及是否需要按住 `Shift`。

**始终在“全部”中打开。** 新增的设置（默认关闭）会让面板每次都在 *全部* 标签页中打开。

**请求评分。** 粘贴 100 次并使用两周后，Microsoft Store 版会通过横幅询问你是否愿意为它评分。

**修复**
- 面板可能会自行切换到另一个标签页，例如在 *全部* 中取消固定某个项目时。现在它会停留在原来的标签页。
- 启动后第一次单击面板时，列表会向上滚动到你的固定项目。现在列表会保持不动。
- Microsoft Store 版会忽略 Windows 为更新或卸载发出的关闭请求，Windows 在 30 秒后将其作为挂起结束。现在它会立即关闭。
- 在 Windows 11 的记事本上，搜索仍会使用按 `Win+Space` 之前的键盘布局输入。现在它会使用你切换到的布局。
- 当 BetterClipboard 询问你想使用哪种语言时，如果 Windows 将其关闭，突出显示的语言会被保存为你的答案。现在它会在下次启动时再次询问。

| 下载 | 说明 |
|---|---|
| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | 由 Microsoft 签名，并由商店保持更新 |
| [`install.ps1`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/install.ps1) | `irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 \| iex` |
| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/BetterClipboard-0.2.14-win-x64.zip) · [ARM64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/BetterClipboard-0.2.14-win-arm64.zip) | 便携版：完整的应用和 `bclip`，自带运行时；解压到任意位置后运行 `BetterClipboard.exe` |
| [x64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/BetterClipboard-0.2.14-win-x64.7z) · [ARM64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/BetterClipboard-0.2.14-win-arm64.7z) | 相同的文件，体积更小（7-Zip） |
| [`SHA256SUMS.txt`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/SHA256SUMS.txt) | 每个 zip 和 .7z 的 SHA-256；安装程序和更新按钮会校验它 |
| [Chocolatey 包](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/betterclipboard.0.2.14.nupkg) | 内含 .7z 压缩包；尚未发布到 Chocolatey 源 |

- 未经代码签名：用浏览器下载的 zip 可能触发 SmartScreen；PowerShell 安装程序、更新按钮和 Microsoft Store 版不受影响。请用 `SHA256SUMS.txt` 核对下载的文件。
