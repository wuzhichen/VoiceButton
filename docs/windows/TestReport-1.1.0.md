# VoiceButton Windows 1.1.0 · 验证与回退

2026-12-27，Windows 11 x64（Build 26300），.NET Framework 4.8.1（Release 534296）。基线 `b61a53b`，分支 `win/release-1.1.0`。源码与成品同次提交。只更新 Windows 版本信息与交付文档，未改手势、设置格式或 macOS。

## 交付文件

[VoiceButton.exe](../../releases/windows/1.1.0/VoiceButton.exe) 为未签名的 x64 正式构建，141312 字节。[SHA256SUMS](../../releases/windows/1.1.0/SHA256SUMS) 使用 UTF-8 无 BOM，摘要与文件名间为两个空格。

```text
0b3f08db9b580665c71e2b455193d9885cb69fa100ee7fc99f7f6c9775e64d3a  VoiceButton.exe
```

已核对归档与构建输出的 SHA-256、产品版本 1.1.0、程序集和文件版本 1.1.0.0、内嵌 amd64 清单版本 1.1.0.0。托盘与帮助标题引用同一个版本常量。

## 离线实测

已有实例占用原工作区的隔离输出路径。将当前工作树中受 Git 跟踪的 Windows 源码和共享资源复制到临时目录，在副本根目录执行以下命令，未启动正式程序或操作已有实例。

```powershell
.\apps\windows\build.ps1 -Test -DesktopTest -Isolated
.\apps\windows\build\isolated\VoiceButton.Lab.exe --auto | Out-Null
.\apps\windows\build\isolated\VoiceButton.Pipeline.exe --auto | Out-Null
```

- 自测输出 `Vectors: 20/20; extra: 81 passed; failures: 0`。
- DesktopTest 仅编译工具。随后依次运行 Lab 和 Pipeline，退出码均为 0。Lab 通过 7/7，覆盖可编辑、选区、只读、密码、普通按钮、本地中键和换行。
- Pipeline 输出 `PASS click=1/1 Enter=2 holds=2/2 paired=14 E0 38=1/1`，两次双击各换行一次。按键输出为模拟，消息仅发往自有练习框。
- 直接复制本次 `build\isolated\VoiceButton.exe` 归档。在仓库根运行 `node tools/icons.mjs --check` 与 `node tools/check.mjs` 均通过，含新旧 Windows 归档校验。

## 未测与回退

未实测正式 EXE 启停、托盘显示、缩放、实物鼠标、输入法与麦克风、第三方应用实际听写、剪贴板冲突、登录启动及版本回退。未构建 macOS，未做双端实机对照。

回退时先关闭已启用的登录启动，从托盘正常退出 1.1.0。在本机备份 `%LOCALAPPDATA%\VoiceButton\settings.ini`，旧版保存设置可能丢失新增路由。核对 [1.0.0 校验值](../../releases/windows/1.0.0/SHA256SUMS) 后运行[原版 EXE](../../releases/windows/1.0.0/VoiceButton.exe)，按需重新开启登录启动。
