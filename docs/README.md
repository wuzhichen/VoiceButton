# VoiceButton 开发文档

当前版本：[1.1.0](../releases/1.1.0.md)。两端从 `main` 获取源码，在各自系统的仓库根目录构建。使用方式见 [macOS](../apps/macos/Usage.md) 和 [Windows](../apps/windows/README.md)。

## 构建与验证

| 平台 | 本机命令 | 验证与回退 |
| :--- | :--- | :--- |
| [macOS · Swift / AppKit](../apps/macos/README.md) | `bash apps/macos/test.sh` | [macOS 验证记录](macos/README.md) |
| [Windows · C# / WinForms / Win32](windows/Development.md) | `.\apps\windows\build.ps1 -Test -DesktopTest -Isolated` | [Windows 验证记录](windows/TestReport-1.1.0.md) |

两端均可使用 Node.js 18+ 运行以下检查，无需安装依赖：

```sh
node tools/icons.mjs --check
node tools/check.mjs
```

第一条检查历史图标，第二条核对双端界面参数、手势默认值和发行包校验值。两端打包后再运行 `node tools/check.mjs --release`，核对版本和下载链接。真实鼠标、输入法与界面仍需分别实测。

## 共享规范

- [交互参数](../shared/behavior.json) · [20 个手势场景](../shared/tests/GestureVectors.json) · [双端验收](parity.md)
- [图标原稿](../shared/design/VoiceButton.svg) · [布局与主题参数](../shared/design/tokens.json)
- [协作约定](../AGENTS.md) · [发行与归档](../releases/README.md) · [历史开发记录](archive/README.md)
