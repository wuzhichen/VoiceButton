# VoiceButton 1.1.0 · macOS

Swift / AppKit，macOS 13+、Apple 芯片。请从仓库根目录开发，遵循 [协作规则](../../AGENTS.md)。[使用说明](Usage.md) · [验证报告](../../docs/macos/README.md) · [1.1.0 下载](../../releases/macos/1.1.0/VoiceButton-macOS-1.1.0-arm64.zip)。归档仅有本地 ad hoc 签名，未经 Apple 公证。不要并行启动两份应用。

```sh
# 安装 Xcode 命令行工具后，在仓库根执行
bash apps/macos/test.sh    # 构建、签名、原生自检、64 个共享场景和 HID 延迟模拟
bash apps/macos/test.sh --offline-lab    # 另做 6 轮离线应用启停、跨进程控件和编辑通知验收
node tools/gesture-sweep.mjs
apps/macos/build/vector-tests --check build/GestureSweep.json
node tools/icons.mjs --check
node tools/check.mjs
```

只构建和运行自检可用 `bash apps/macos/build.sh`。输出 `apps/macos/build/VoiceButton.app`，不会自动替换已安装应用。首次使用按系统提示开启辅助功能与输入监控。重新编译可能需要重新授权。测试仅在离线练习区进行，双击可能发送消息。

- `main.swift` 处理 IOHID 输入、Quartz 中键保护、菜单、访达听写和自检。`AXMetadata.swift` 批量读取辅助功能元数据，监听焦点和当前编辑器的内容变化及组字开始通知。仅缺少组字范围时允许双击。明确组字、范围无效、查询超时或无法确认选区、焦点及设备时不发送回车。
- `Tests/GestureVectors.swift` 和 `Tests/OfflineLab.swift` 仅编入独立测试程序。前者使用虚拟时钟，后者只检查自己启动的离线测试控件。离线验收需要测试环境已有辅助功能权限，不会请求授权、投递按键或修改剪贴板。
- `VoiceKeys.swift`、`VoiceDetect.swift`：快捷键、输入源路由、微信格式探测与录制。`VoiceSettings.swift`、`Permissions.swift`：设置、试说和权限状态。
- `IconArt.swift`、`MakeIcons.swift`：绘制菜单图形与应用图标。`VoiceButton-Icon.svg` 保留原稿，与 [产品图标](../../shared/design/VoiceButton.svg) 同步。改动界面时更新 [共享参数](../../shared/design/tokens.json) 和 [验收清单](../../docs/parity.md)。

发布使用新版本目录，按 [归档规则](../../releases/README.md) 用 ditto 封装并记录 SHA256SUMS。不要提交 build、签名材料或本机用户配置。
