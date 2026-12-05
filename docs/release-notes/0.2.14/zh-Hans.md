[ENG](https://github.com/Nucs/BetterClipboard/releases/tag/v0.2.14) / **简体中文**

<!-- source sha256:0b818d83de5ae86a6666ae023dfa94ccd61ac03b4635c84c8567725774f30b7f -->

BetterClipboard 0.2.14

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**编辑卡片。** 按 `F2`，或在卡片菜单或文本查看器中选择 *编辑*，即可在编辑器中打开卡片的文本。
- *保存*（`Ctrl+S`）会在原处修改卡片：它在列表中的位置、固定状态和所属分组都保持不变。*另存为副本*（`Ctrl+Shift+S`）会保留原卡片不变，并把编辑后的文本添加为一张新卡片。
- 可以编辑文本、链接、颜色、路径、文件列表和带格式的文本；带格式的文本会保存为纯文本。
- 由其他应用保持更新或列出的项目，例如 Notepad++ 中未保存的标签页、Win+R 命令或 Claude 标签页中的提示词，会保存为一张新卡片，原项目保持该应用中的样子。
- `Esc` 会把你的修改保留为草稿，并在卡片上标出；按 `F2` 即可找回，重启后也可以。如果在你编辑时卡片发生了变化，BetterClipboard 会询问是否加载它的新文本。

**为卡片加标题。** 在卡片菜单中选择 *标题…*，或按 `Ctrl+T`，即可为卡片起一个你自己的标题。
- 标题以粗体显示在卡片第一行的开头或末尾，或者单独显示在其下方的一行中，可以与复制来源的应用并列，也可以取代它。对话框会在你输入时预览卡片的样子。
- 搜索也会按标题找到卡片。
- *设置 › 面板 › 卡片标题* 用于设置新标题的位置、标题是否使用粗体，以及新标题是否取代应用的名称。

**始终在“全部”中打开。** 新设置 *设置 › 面板 › 始终在“全部”中打开* 默认关闭；打开后，面板每次关闭时都会回到 *全部* 标签页，因此 `Win+V` 总是在那里打开。固定的面板会保持它的标签页，直到你关闭它。

**搜索框中的光标。** 当面板把键盘留给你正在输入的应用时（这是默认行为），它的搜索框现在会在你输入的位置显示一个闪烁的光标。`Ctrl+A` 会选中整个搜索内容，下一个字母会替换它；搜索为空时，`Ctrl+A` 会传给你的应用，由它选中自己的文本。

**停顿后再搜索。** 面板和设置中的搜索现在会在你停止输入 0.4 秒后才运行，因此你输入时列表保持不动；每按一个键都会重新开始等待。`Enter` 和方向键无需等待：`Enter` 会粘贴与你输入内容最匹配的项目，等待期间按下的方向键会在结果显示后生效。`Esc` 和搜索框的 `×` 会立即清除搜索。

**模糊搜索。** 面板搜索框末尾新增的 *FUZZ* 开关（`Alt+F`）能找到拼写不同的词。
- 重音、大小写和拼写错误都不影响：`cafe` 能找到“café”，`colour` 能找到“color”，`invoce` 能找到“invoice”。
- 缩写和读音也算数：`clpbrd` 能找到“clipboard”，`gubi` 能找到 `GetUserById`，`kathryn` 能找到“Catherine”。
- 用错了键盘布局输入的搜索也能找到你想要的内容：如果你还装有俄语布局，`ghbdtn` 能找到“привет”。
- 最佳匹配在前，长度与你输入的内容越接近，匹配就越好：搜索 `test` 时，“test”排在“test suite”、“testing”和“contest”之前。再单击一次，会出现一个小小的 ↑，同时考虑每个项目有多新，因此今天复制的相近匹配会排在上个月的完全匹配之前。
- 它在 Pwsh、Cmd、Claude 和 Codex 标签页中同样可用，并会一直保持打开，直到你关闭它。

**悬停速览。** 现在，只有把鼠标停在图片本身上才会打开它的速览，停在图片周围的灰色区域则不会。长文本的速览现在默认关闭。*设置 › 面板 › 悬停速览* 可以分别打开或关闭这两种速览，并分别设置鼠标需要先停留多久（0.1 到 5 秒：图片为 0.45 秒，长文本为 2 秒），还可以要求同时按住 `Shift`：这时只有在按住 `Shift` 时，或者在鼠标仍停在原处时按下 `Shift`，才会打开速览。

**自选字体。** *设置 › 面板 › 文本字体* 用于设置复制的文本所用的字体：卡片、文本查看器、悬停速览和编辑器。默认字体 Cascadia Mono（Windows 中没有它时为 Consolas）和面板自身的字体 Segoe UI 排在最前，后面是 Windows 中安装的所有字体，每个名称都以它自己的字体显示。*按位置设置字体* 可以为其中某处单独设置字体。BetterClipboard 运行时安装或删除的字体会立即出现在列表中，或从列表中消失；运行期间新安装的字体要在 BetterClipboard 重启后才会使用，列表下方的 *立即重启* 可以替你完成。

**192 个分组图标，并可搜索。** 分组栏底部的 *+* 现在提供分成八类的 192 个图标，以及一个搜索框。输入 `杯子`、`垃圾桶` 或 `wifi`，相符的图标会立即显示，拼写错误也没关系。`Enter` 选择第一个图标，方向键在图标之间移动，`Esc` 清除搜索。*更改图标…* 打开的是同一个选择器。

**请求评分。** 粘贴 100 次并使用两周后，Microsoft Store 版会在面板顶部的横幅中询问你是否愿意在商店中为 BetterClipboard 评分。*去评分* 会打开 Windows 自带的评分对话框，*下次再说* 会在再粘贴 100 次后再次询问，*不了，谢谢* 则不会再问。

**修复**
- 面板可能会自行切换到另一个标签页，例如在 *全部* 中取消固定某个项目时。现在，既不是你也不是面板做出的标签页切换会被撤销。
- 启动后第一次单击面板（单击其标题、某个标签页或某个按钮）时，列表会向上滚动到你的固定项目。现在列表会停留在打开时的位置。
- Microsoft Store 版在运行时被更新或卸载时，会忽略 Windows 的关闭请求：Windows 约 30 秒后将其结束，并把这记为一次挂起。现在它会立即关闭，更新后 Windows 会重新启动新版本。
- 当面板把键盘留给你正在输入的应用时，它的搜索可能会用错键盘布局：在 Windows 11 的记事本中用 `Win+Space` 切换到另一种布局后，搜索输入的仍是原来那种布局的字母。现在它会使用你切换到的布局。

| 下载 | 说明 |
|---|---|
| [Microsoft Store](https://apps.microsoft.com/detail/9PHL574X9BF9) | 由 Microsoft 签名，并由商店保持更新 |
| [`install.ps1`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/install.ps1) | `irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 \| iex` |
| [x64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/BetterClipboard-0.2.14-win-x64.zip) · [ARM64 zip](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/BetterClipboard-0.2.14-win-arm64.zip) | 便携版：完整的应用和 `bclip`，自带运行时；解压到任意位置后运行 `BetterClipboard.exe` |
| [x64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/BetterClipboard-0.2.14-win-x64.7z) · [ARM64 .7z](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/BetterClipboard-0.2.14-win-arm64.7z) | 相同的文件，体积更小（7-Zip） |
| [`SHA256SUMS.txt`](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/SHA256SUMS.txt) | 每个 zip 和 .7z 的 SHA-256；安装程序和更新按钮会校验它 |
| [Chocolatey 包](https://github.com/Nucs/BetterClipboard/releases/download/v0.2.14/betterclipboard.0.2.14.nupkg) | 内含 .7z 压缩包；尚未发布到 Chocolatey 源 |

- 未经代码签名：用浏览器下载的 zip 可能触发 SmartScreen；PowerShell 安装程序、更新按钮和 Microsoft Store 版不受影响。请用 `SHA256SUMS.txt` 核对下载的文件。
