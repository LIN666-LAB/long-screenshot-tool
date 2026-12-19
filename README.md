# 长截图工具 · LongShotTool

一个面向 **Windows** 的原生长截图 / 滚动截图小工具：单文件 `.exe`、免安装、无第三方依赖（只用系统自带的 .NET Framework 4.x）。

支持 **区域截图**、**自动滚动长截图**、**手动滚轮长截图** 三种方式。手动模式针对真实网页/聊天窗口做了大量拼接鲁棒性优化，**可以连续快速滚动滚轮**：工具会接管选区内滚轮、排队后受控逐格补滚，避免跳帧和"滚动太快/未对齐"的报警。

![界面预览](assets/ui-preview.png)

## 功能特性

- **区域截图**：按下 `Ctrl+Alt+A`，左键拖框，`Enter`/双击/点确认完成；支持尺寸提示与放大镜。
- **自动滚动长截图**：`Ctrl+Alt+S` 框选内容区后，工具自动注入滚轮并逐屏拼接；可设置每轮滚轮格数与间隔。
- **手动滚轮长截图**：`Ctrl+Alt+M`，按下热键后可直接 **右键拖框选区域**，不松手在选区内持续滚动滚轮，松开右键结束；也可以框选完成后在区域内滚动。提供悬浮控制条实时显示已拼高度 / 段数，支持「完成」「跳过断层」与 `Esc` 取消。
- **连续快速滚轮也稳定**：手动录制时通过低级鼠标钩子截获选区内滚轮事件，不再让目标程序按手速瞬间滚走；工具按实测一格的像素位移自动合批（单批位移不超过半屏），注入滚轮 → 等画面停稳 → 对齐拼接 → 下一批。松开右键后会把队列里剩余的格数短暂补完再结束。
- **智能对齐拼接**：
  - 行级像素校验 + 多锚点稀疏条带投票，自动识别两帧间的精确位移；
  - 自动忽略右侧滚动条（最多 18px）与左侧固定边饰/虚线（最多 12px）；
  - 支持最多 3 段动态带豁免（悬停高亮、滚动条滑块、小而致密的悬浮按钮等），但大面积内容变化仍严格校验——**宁停勿错**；
  - 支持向上回滚：回调/浏览已拼区域不重复追加；超过顶部时自动前置拼接；
  - 出现不可信帧时不硬拼，静默追帧约 0.5s，仍失败才提示。
- **取景框不污染画面**：录制时选区外的取景框窗体把描边画在最外缘，不会把蓝色/橙色边框截进长图。
- **预览与保存**：完成后弹出预览窗口，可复制到剪贴板、另存为、打开所在文件夹；默认保存到 `桌面\截图` 目录，并可自定义。
- **DPI 感知**：适配 125% / 150% 等系统缩放；全局热键冲突时自动回退备用组合。

## 快捷键

| 功能 | 默认快捷键 | 备注 |
| --- | --- | --- |
| 区域截图 | `Ctrl+Alt+A` | 冲突时自动回退 `Ctrl+Shift+A` / `Alt+Shift+A` |
| 自动滚动长截图 | `Ctrl+Alt+S` | 冲突时自动回退 `Ctrl+Shift+S` / `Alt+Shift+S` |
| 手动滚轮长截图 | `Ctrl+Alt+M` | 冲突时自动回退 `Ctrl+Shift+M` / `Alt+Shift+M` |
| 结束手动长截图 | 松开鼠标右键 / `Esc` | 也可点击悬浮条「完成」 |
| 跳过断层 | 悬浮条「跳过断层」 | 强制把当前屏作为新段接上 |

## 下载与运行

- 直接运行仓库里的 [`dist/长截图工具.exe`](dist/长截图工具.exe)（Release 中文件名为 `LongShotTool.exe`，同一文件），无需安装。
- 或到 [Releases](https://github.com/LIN666-LAB/long-screenshot-tool/releases/latest) 下载 `LongShotTool.exe`。
- 系统要求：Windows 10 / 11，系统自带 .NET Framework 4.x（Win10/11 默认包含）。
- 首次运行会创建配置与日志目录：`%APPDATA%\LongShotTool\`，保存目录、快捷键等配置在 `config.ini`。

## 手动滚轮长截图怎么用

1. 按 `Ctrl+Alt+M` 进入手动长截图模式，屏幕变暗出现框选遮罩。
2. **按住鼠标右键拖出选区，先不要松开右键**（手势 A）；或者用普通方式选好区域后进入录制。
3. 鼠标停在选区内，**正常滚动滚轮**（连续快速滚也支持）。工具会接管滚轮并逐格补滚拼接：
   - 选区外有一圈取景框，变橙色表示警告（通常很快自动恢复）；
   - 左上角悬浮条显示「已拼 xxx px · x 段」。
4. 滚到想要的位置后 **松开鼠标右键** 结束（队列里未补完的格数会短暂自动补完，最长约 5 秒）；也可以按 `Esc` 立即中止，或点悬浮条「完成」。
5. 弹出预览窗口，可直接复制或到保存目录查看 PNG。

> 提示：框选区域时尽量避开目标页面的固定侧栏、悬浮大按钮等与滚动无关的动态区域；工具已做常见豁免，但不同软件页面结构差异很大。

## 从源码构建

需要 Windows 自带的 .NET Framework 4.x `csc.exe`，**C# 5 语法**（`src` 中的代码不使用字符串插值、`out var`、`?.` 等新语法）。

双击 `build.bat`，或手动执行：

```bat
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /win32icon:icon.ico /out:"长截图工具.exe" /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\LongShot.cs src\Stitcher.cs src\Engine.cs
```

生成单文件 `长截图工具.exe`（约 85 KB）。

## 项目结构

```text
.
├─ src/
│  ├─ LongShot.cs    界面、托盘、热键、框选遮罩、取景框、悬浮条、手势 A
│  ├─ Stitcher.cs    长图模型、区域差异过滤、多锚点对齐匹配 / 前置拼接 / 定位
│  └─ Engine.cs      屏幕抓取、低级鼠标钩子、受控滚轮队列、手动/自动录制循环、稳定性检测
├─ tests/
│  ├─ StitchSim.cs   离线拼接仿真（场景 A–G：匀速/抖动/大步快滚/来回滚/悬停/向上滚/两段动态带）
│  ├─ FlowTest.cs    端到端测试：连续 8 格滚轮 + 提前松右键，验证拼接高度逐像素等式
│  ├─ HookTest.cs    低级钩子测试：滚轮拦截累计、注入事件放行、松右键结束语义
│  ├─ Replay.cs      真实现场帧回放验证工具
│  └─ TestFrame.cs   取景框装饰不进入捕获区的像素差分测试
├─ assets/           界面与图标预览
├─ dist/             预编译的 长截图工具.exe
├─ 重新编译.bat      一键重新编译
├─ icon.ico          应用图标
└─ README.md
```

## 实现要点

### 1. 拼接对齐（`Stitcher.cs`）

- 每帧保存行签名（多采样列）和原始 24 位像素，用于快速候选筛选 + 逐像素精确校验。
- **区域差异过滤 `RegionRows`**：忽略左右滚动条/边饰窄条；逐行统计变化像素，把连续变化行合并成"动态带"；只有满足以下条件之一的动态带才被豁免：
  - 横向宽变化带（大面积重绘，如滚动条滑块、横向切换区域），最多 3 段、每段不超过 35% 且总吸收不超过 50%；
  - 小而致密的控件块（如"回到底部"圆形悬浮按钮：宽 ≤ 160px、包围盒密度 ≥ 0.62）。
- **多锚点匹配 `Match`**：14 个稀疏条带在累积长图中搜索候选位移并投票，得到稳定偏移后再做全帧逐像素校验；边缘部分可裁掉少量噪点行/坏行（≤2%）。
- 重叠度不足（`overlap < 0.25 × 帧高`）时判定为不可信，宁停勿错；支持 `MatchPrepend` 向上滚前置拼接与 `Locate` 回滚检测。
- 小差异容错：`FrameDistance` 变化检测 + 逐像素 `RawEqual` 稳定判定，避免把平滑滚动动画中途帧当成静止帧。

### 2. 受控逐格滚动（`Engine.cs` + `LongShot.cs`）

传统思路"用户自己滚、工具尽量追"在高速连滚时无法避免平滑滚动动画中途帧和跳屏。本项目的做法：

1. 框选结束后立即安装 `WH_MOUSE_LL` 全局低级鼠标钩子；录制期间截获选区内真实 `WM_MOUSEWHEEL`，累加进队列（返回 1 吞掉，不让目标窗口直接滚走）。
2. 主循环每次从队列取 1 格（已知每格位移后自适应取 2–4 格合批，保证单批位移 ≤ 半屏），用 `mouse_event(MOUSEEVENTF_WHEEL)` 注入目标窗口；注入事件带 `LLMHF_INJECTED` 标志，不会被钩子重复拦截。
3. `CaptureSettled` 以 35ms 间隔逐像素连续比对，等画面停稳后抓帧，调用 `Append` 拼接；成功才继续下一批，失败先静默重试，不立即报警。
4. 松开右键时若队列未清空，短暂补完剩余格数（最长约 5 秒）再结束，保证滚过的内容都截进去。

### 3. 取景框与 HUD

- 取景框 `SelectionFrameForm` 使用 `TransparencyKey=Magenta`，窗体比选区向外扩 `UI.S(34)`，边框和四角提手画在窗体最外缘，完全位于捕获区域之外。
- 悬浮控制条 `ManualHud` 不抢焦点、不进入捕获区；实时轮询 `CaptureEngine.ManualRows/ManualFrames/ManualWarn` 更新显示与边框配色。

## 测试与验证

在项目根目录，用同样的 `csc.exe` 编译测试（示例）：

```bat
:: 拼接仿真（场景 A–G）
csc /nologo /target:exe /out:tests\stitchsim.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\Stitcher.cs src\Engine.cs tests\StitchSim.cs
tests\stitchsim.exe

:: 受控滚轮端到端（会打开一个临时测试窗口）
csc /nologo /target:exe /out:tests\flowtest.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\Stitcher.cs src\Engine.cs tests\FlowTest.cs
tests\flowtest.exe
```

验证要点（当前源码）：

- `stitchsim.exe`：场景 A 匀速 360、B 抖动 140~420、C 大步快滚宁停不追加、D 来回滚、E 悬停高亮+快滚、F 向上滚前置拼接、G 两段动态带 + 小步 120，全部 PASS 且逐像素 0 坏行。
- `flowtest.exe`：320ms 内连续注入 8 格滚轮、320ms 后提前松开右键，结果高度恰好等于 `首屏高度 + 8 × 单格位移`，无坏行、无警告。
- `hooktest.exe`：验证低级钩子累计滚轮 `-240`、逐格取出 `-1,-1`，注入事件不被重复入队，松开右键正确结束。

## 已知限制

- 仅支持 Windows（WinForms + P/Invoke）。
- 手动模式通过注入滚轮事件驱动目标窗口滚动，目标窗口需要处于前台/可接收鼠标滚轮；极小众的自绘控件如果不响应鼠标滚轮事件，仍可能无法滚动。
- 虚拟列表、`position: sticky` 大面积固定元素、滚动时连续重排/重绘的复杂网页可能触发"宁停勿错"的保护；可在悬浮条点击「跳过断层」强制续接（会在结果中标记为不完整），或按提示回滚一点。
- 若程序运行在受控文件夹访问（Controlled Folder Access）等安全策略下，保存目录不可写时会自动回退到其他可写目录并提示。

## License

[MIT](LICENSE)
