# Windows 托盘右键菜单 · 2026-12-27

在共享检查分支 acd7ff7 基础上调整 WinForms 菜单。沿用 macOS 0.2.1 的菜单顺序与中文操作，顶部合并展示版本、运行状态、最近动作和当前方案。Windows 以右侧开关显示布尔选项，子菜单显示当前值。两项监听状态放入权限检查的悬停提示、辅助说明和详情窗口。高对比度使用原生绘制。未改 Mac 实现、语音手势、配置格式或发布包。

- 仓库根运行 `node tools/icons.mjs --check` 与 `node tools/check.mjs` 均通过。
- 原实例退出后运行 `.\apps\windows\build.ps1 -Test -DesktopTest`，输出 `Vectors: 20/20; extra: 58 passed; failures: 0`。开发成品位于 `apps/windows/build/VoiceButton.exe`。
- 本机 150% 离屏检查浅色、深色菜单和时间子菜单，模拟启用状态。验证菜单行宽、行高和勾选状态。未启动常驻程序，未实测托盘交互、跨屏缩放、高对比度或 Mac 对照。Lab 与 Pipeline 仅编译。
- 回退可撤销此菜单提交再构建，无需迁移设置。