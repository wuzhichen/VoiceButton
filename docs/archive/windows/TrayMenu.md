# Windows 托盘右键菜单 · 2026-12-27

在共享检查分支 acd7ff7 基础上调整 WinForms 菜单。沿用 macOS 0.2.1 的菜单顺序与中文操作，顶部合并展示版本、运行状态、最近动作和当前方案。Windows 以右侧开关显示布尔选项，子菜单显示当前值。两项监听状态放入权限检查的悬停提示、辅助说明和详情窗口。高对比度使用原生绘制。未改 Mac 实现、语音手势、配置格式或发布包。

- 仓库根运行 `node tools/icons.mjs --check` 与 `node tools/check.mjs` 均通过。
- 原实例退出后运行 `.\apps\windows\build.ps1 -Test -DesktopTest`，输出 `Vectors: 20/20; extra: 58 passed; failures: 0`。开发成品位于 `apps/windows/build/VoiceButton.exe`。
- 本机 150% 离屏检查浅色、深色菜单和时间子菜单，模拟启用状态。验证菜单行宽、行高和勾选状态。未启动常驻程序，未实测托盘交互、跨屏缩放、高对比度或 Mac 对照。Lab 与 Pipeline 仅编译。
- 回退可撤销此菜单提交再构建，无需迁移设置。
## 圆角控件与资源管理器听写

Windows 按钮、下拉框、练习区和听写区共用圆角样式。菜单与子菜单请求系统圆角并裁剪外沿，保留高对比度原生样式。Mac 无代码变化。150% 离屏查看了设置、权限、诊断及模拟听写中状态，未实测系统菜单弹出、键盘导航或多屏切换。

资源管理器增加对文件视图内 Pane、Custom 等容器的识别。确认文件视图后使用稳定的非编辑目标标识，继续复核前台窗口、焦点、布局与权限。准备阶段允许最多 600 毫秒等待本地听写框聚焦，只有确认焦点、仍在按住且没有组字才模拟语音键。松手不补点击、不发 Enter。真实资源管理器中键和输入法仍待复测。

已有实例占用默认 EXE，执行 `.\apps\windows\build.ps1 -Test -DesktopTest -Isolated`，生成 `apps/windows/build/isolated/VoiceButton.exe`。输出 `Vectors: 20/20; extra: 63 passed; failures: 0`，包括 5 项资源管理器离线回归。两个共享检查通过。Observer 编译成功，独立观察器中未赋值的计数器产生 CS0649 警告。回退时退出隔离版并启动原路径版本。

## 顶部标题栏与窗口同色

设置、权限、诊断与临时听写按启动时的 Windows 应用主题使用中性灰，深色 #202020、浅色 #F3F3F3。Windows 11 使用 DWM 35 设置与客户区相同的标题栏颜色。系统不支持时保留原生标题栏，高对比度保留系统色。切换系统主题后重开应用生效。未修改 Mac 或品牌图标。

运行 `.\apps\windows\build.ps1 -Test -DesktopTest`，输出 `Vectors: 20/20; extra: 65 passed; failures: 0`。产物 `apps/windows/build/VoiceButton.exe`。150% 离屏核对本机深色和模拟浅色，四个窗口两种模式设置标题栏颜色均返回 0。DWM 读取该属性返回 E_INVALIDARG，离屏截图不代表原生标题栏的最终合成效果。没有实测桌面交互。旧工具第 71 行仍要求 1.0.0 色值，独立共享分支同步新旧配色检查。
