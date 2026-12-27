# VoiceButton 1.1.0 · macOS

Swift / AppKit，macOS 13+、Apple 芯片。请从仓库根目录开发，遵循 [协作规则](../../AGENTS.md)。[使用说明](Usage.md) · [验证报告](../../docs/macos/README.md) · [1.1.0 下载](../../releases/macos/1.1.0/VoiceButton-macOS-1.1.0-arm64.zip)。归档仅有本地 ad hoc 签名，未经 Apple 公证。不要并行启动两份应用。

```sh
# 安装 Xcode 命令行工具后，在仓库根执行
bash apps/macos/test.sh    # 构建、签名、原生自检、20 个共享手势场景
node tools/icons.mjs --check
node tools/check.mjs
```

只构建和运行自检可用 `bash apps/macos/build.sh`。输出 `apps/macos/build/VoiceButton.app`，不会自动替换已安装应用。首次使用按系统提示开启辅助功能与输入监控。重新编译可能需要重新授权。测试仅在离线练习区进行，双击可能发送消息。

- `main.swift`：IOHID 输入、Quartz 中键保护、菜单、访达听写和自检。`Tests/GestureVectors.swift` 仅随 `-D VECTOR_TESTS` 编入独立测试程序，复用手势处理函数、模拟时钟和延迟复核，不向其他应用发键。
- `VoiceKeys.swift`、`VoiceDetect.swift`：快捷键、输入源路由、微信格式探测与录制。`VoiceSettings.swift`、`Permissions.swift`：设置、试说和权限状态。
- `IconArt.swift`、`MakeIcons.swift`：绘制菜单图形与应用图标。`VoiceButton-Icon.svg` 保留原稿，与 [产品图标](../../shared/design/VoiceButton.svg) 同步。改动界面时更新 [共享参数](../../shared/design/tokens.json) 和 [验收清单](../../docs/parity.md)。

发布使用新版本目录，按 [归档规则](../../releases/README.md) 用 ditto 封装并记录 SHA256SUMS。不要提交 build、签名材料或本机用户配置。
