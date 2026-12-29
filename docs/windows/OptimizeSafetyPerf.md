# Windows 端稳定性、体验与性能优化记录

分支：`win/optimize-safety-perf`（基于 `origin/main` `a99cdd9`）。仅修改 `apps/windows/` 与 `docs/windows/`，未改动 `apps/macos/`、`shared/`、`tools/` 与已发布归档。

## 优化内容

1. **设置窗口跨目标草稿保留**（`apps/windows/App/VoiceSettings.cs`）：下拉选择快捷键、录制完成、点击「采用建议」与「恢复原版右 Alt」时同步写入 `draft`（确保非 Follow 模式或 `Selected != 0`，且空占位项不覆盖已有配置），支持一次打开连续配置多目标，点「保存」一次性落盘，点「取消」整体丢弃。
2. **组合键完整显示、硬件扫描码补齐与登录项更新**（`Controller.cs`、`StatusArt.cs`、`Diagnostics.cs`、`Native.cs`、`Settings.cs`、`Program.cs`）：
   - 新增 `Controller.CurrentChord`、`Output.ActiveChord`、`N.ChordName`、`N.HeldAll` 与 `StatusArt.Tooltip`（63 字符安全截断），托盘提示与本机诊断完整显示组合键并按全成员键判定物理按下。
   - `N.Key()` 引入 `MapVirtualKey` 为非右侧修饰键、功能键及常规键补齐非零硬件扫描码，同时保留 `165/163/161` 与 `13` 原有 `byScan` 与扩展键行为。
   - `Settings.Load()` 仅在未提供有效 `route.direct` 时回退读取旧版 `key=`；`Settings.SetStart(bool, bool)` 与 `HasOtherStartPath()` 支持在托盘开启登录启动时弹窗确认覆盖不同路径的旧启动项。
3. **后台 UIA 轮询降耗与进程缓存**（`Focus.cs`、`Controller.cs`、`MouseSource.cs`）：
   - `ProcCache` 缓存进程 `Ordinary` 与进程名（30 秒 TTL、上限 64 项，高权限进程短路跳过 `Process.GetProcessById`）。
   - `Probe.Suspended` 在暂停/锁屏/休眠且未开启本地诊断练习框时挂起后台 UIA 轮询，恢复时立即唤醒。
   - 用户空闲超过 2500 ms 且无近期请求时自动降频至 800 ms，收到 `Request()`、焦点事件或鼠标移动/按下时即时唤醒恢复 160 ms 响应。
4. **动态深浅主题与 GDI 资源释放**（`Diagnostics.cs`、`TrayMenu.cs`、`StatusArt.cs`、`Controller.cs`、`Program.cs`、`Permissions.cs`）：
   - `Look.Refresh()` 支持运行期刷新深浅主题配色，监听 `SystemEvents.UserPreferenceChanged` 并在 `Quit()` 中取消订阅；菜单打开及新开窗口时同步刷新主题。
   - `TrayMenu.RoundPopup()` 替换 `Region` 前释放旧句柄；`Look.AppIcon()` 缓存进程级应用图标；`TrayMenu` 实现 `IDisposable` 复用字体、画笔与笔刷，并在重建与退出时释放。
5. **Windows 鼠标手势软件兼容模式（FastGestures / WGestures / MouseInc / StrokesPlus）**（`Gesture.cs`、`Focus.cs`、`MouseSource.cs`、`Controller.cs`、`Program.cs`、`TrayMenu.cs`）：
   - **长按前拖拽防误触**：`Gesture.Tick()` 触发长按语音前增加 `!moved` 校验；在达到长按阈值（默认 180 ms）前若鼠标移动超出 DPI 容差（含画手势后回到原点的闭合轨迹），直接抑制本次语音触发；已经开始说话（`speaking == true`）后的光标移动不受影响。
   - **轻量进程检测器**：`GestureApps` 通过 `CreateToolhelp32Snapshot` 进程快照与 2000 ms 缓存识别运行中的 `FastGestures`、`WGestures`（含 `WGestures2`）、`MouseInc`、`StrokesPlus`（含 `StrokesPlus.net`），异常安全不抛错；`Controller` 在启动、`Pump()` 周期检查（约 2.5 s）及托盘菜单展开时刷新，使用中键（`Button == 3`）且检测到手势软件时自动切换直通模式，避免在活跃按住/听写期间中断状态。
   - **Raw Input 直通共存模式**：`MouseSource.Passthrough` 开启且 `RawOk` 可用时，`WH_MOUSE_LL` 对目标键与右键全部原样 `CallNextHookEx` 放行，同时在按住期间继续通过 `WM_MOUSEMOVE` 上报超容差移动以实时取消误触；物理按键按下/松开由 `WM_INPUT`（`RIDEV_INPUTSINK`）直接驱动并忽略 `device == 0` 的 `SendInput` 重放，解决与 FastGestures 启动顺序无关的双端冲突，且 `Capture` 临时听写期间即使 `Enabled == false` 也能正常收到物理松开。`Matcher.Next()` 对自带 `Device > 0` 的直通信号即时出队不等待 28 ms。
   - **防重复点击与状态提示**：`Controller.Click()` 对直通模式产生的点击跳过 `output.Pair` 重放，避免单次中键点击翻倍；托盘菜单在「中键听写时防光标回跳」下方以禁用弱化样式展示检测到的手势软件与直通提示（保留 `tokens.json` 菜单顺序），本机诊断 `Details()` 附注 `直通(<软件名>)`。

## 离线验证结果

在仓库根执行以下命令（均使用本地离线控件，未启动正式实例或操作用户现有进程）：

- `node tools/icons.mjs --check`：通过（`OK windows-1.0.0.svg / paused.svg / speaking.svg / VoiceButton.ico`）。
- `node tools/check.mjs`：通过（含 20 个共享用例、Windows/macOS 基线及既有发布包 SHA-256 校验）。
- `.\apps\windows\build.ps1 -Test -DesktopTest`：通过（`Vectors: 20/20; extra: 98 passed; failures: 0`，新增覆盖长按前拖拽/闭合拖拽抑制、开始听写后移动不中断、`GestureApps.Match/Detect`、直通 `Matcher` 即时出队及直通 `Click` 跳过重放，同步编译 `VoiceButton.exe`、`VoiceButton.Lab.exe`、`VoiceButton.Pipeline.exe`）。
- `.\apps\windows\build.ps1 -Observer`：通过（兼容 `Diagnostics` 单键构造重载）。
- `VoiceButton.Lab.exe --auto`：退出码 `0`，`结果：7 / 7`。
- `VoiceButton.Pipeline.exe --auto`：退出码 `0`，`PASS click=1/1 Enter=2 holds=2/2 paired=14 E0 38=1/1 / 可编辑焦点`。

## 待实机验证项

- 真实输入法（微信/豆包/搜狗等）对补齐扫描码的左修饰键、F 键与组合键的实际触发及松键行为。
- Windows 系统深浅主题实时切换及高对比度切换下托盘图标、右键菜单与新开窗口视觉核对。
- 多版本 EXE 路径切换时点击「登录时启动」的弹窗确认与注册表更新（可逆测试）。
- 长时间空闲后首次鼠标移入与中键触发延迟、暂停/锁屏/休眠期间 CPU 与句柄占用实测。
- **FastGestures 实机共存实测**（先启 FastGestures 后启 VoiceButton、以及先启 VoiceButton 后启 FastGestures 两种顺序）：验证右键手势、中键划线手势（含超过 180 ms 的慢速划线不误开麦）、中键原地长按说话、中键单次短按不重复触发、托盘菜单与诊断页 `直通(FastGestures)` 显示，以及退出 FastGestures 后自动恢复标准模式。
- 与 macOS `mac/optimize-safety-ux` 分支的双端合并对照。
