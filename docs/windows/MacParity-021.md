# Windows 对齐 macOS 0.2.1 · 2026-12-27

开发分支 `win/mac-parity-021`，基线 `47505f8a3a5d029d94b38ff5fa23d72270618ce7`。仅改 Windows。没有合并、发版、修改 Mac 或替换历史图标。Windows 版本号沿用原工程，开发产物不能当作已验证的 1.0.0 发行包。

## 实施与验证范围

- `93a6444` 兼容旧 INI，分开保存直接键、各布局键及固定工具键。临时听写显示前解析原窗口路由，按下前生成松开事件，部分成功只逆序释放成功的键，失败保留后续重试。
- `16c68ee` 窗口内录制、预设建议、试说、菜单、权限检查与临时听写。保留诊断、练习、重置、扫描码和剪贴板冲突时的手动复制。
- `ec21506` 应用 ICO 与独立托盘图形。Windows PowerShell 7 执行 `./apps/windows/Assets/MakeIcon.ps1`。两次生成的十尺寸 ICO 均为 SHA-256 `E3233FF8C8BA1456A5D822F655EFC5A28120E0751D8ECBB8E5AF3550C18051EC`。
- `ca93181` 焦点快照绑定输入布局，布局未知或变更、选区未知、监听不可用时禁止 Enter。中断时沿用原扫描码释放。试说上限 15 秒，常规听写无时长限制。

## 本机结果

Windows x64 build 26300，150% 缩放，源码提交 `ca93181720556854adb7ff4f8c3fce666134c726`。从仓库根运行。

```text
.\apps\windows\build.ps1 -Test -DesktopTest
Built VoiceButton.exe (123392 bytes)
Built VoiceButton.Tests.exe (138240 bytes)
Vectors: 20/20; extra: 56 passed; failures: 0
Built VoiceButton.Lab.exe (126976 bytes)
Built VoiceButton.Pipeline.exe (125440 bytes)
```

本机未发布产物 `apps/windows/build/VoiceButton.exe`，本次 SHA-256 `FBFC03356A6F0E128BDB59B6ECD5155247DC5569FC043F2FF620C8276182C9DE`。测试日志 `apps/windows/build/results.txt`。原构建目录带低完整性标记，首次替换测试 INI 返回 80070005。原目录保留于本机忽略路径 `apps/windows/bin/pre-parity-build`，新建正常构建目录后完整命令通过。未改个人配置或安全策略。

测试使用离线 EDIT、模拟发送器和独立临时 INI，覆盖旧设置、未配置路由、工具切换、录制左右键和重复键、取消、组合键部分成功回滚和重试、焦点及布局变化、选区、组字、剪贴板冲突、托盘黑白图形及应用图标加载。离屏检查空白设置、权限和听写窗口，客户区分别为 846×843、756×534、675×177。离屏图未绘出组合框文字，另查控件默认值为纯快捷键、所有输入源、右 Alt。未截取外部窗口。

## 共享负责人需要同步

`node tools/icons.mjs --check` 通过，历史 windows-1.0.0.svg、paused.svg、speaking.svg、VoiceButton.ico 均匹配。`node tools/check.mjs` 失败于第 39 行，提示 `Baseline drift: $shared\design\VoiceButton.ico`。未修改或绕过断言。建议保留旧资源独立回归，并增加下列新版目标。

- 构建脚本使用 `$root\Assets\VoiceButton.ico`，项目文件使用 `Assets\VoiceButton.ico`。ICO 生成器读取共享 tokens、SVG。
- 第 41–52 行仍检查旧菜单、听写文案及 500×170。改查 Program.cs 的新版顺序、Capture.cs 的 450×118 与 14,38,422,68，保留旧诊断 624×522 检查。增查 VoiceSettings.cs、Permissions.cs 及共享尺寸和中文文案。
- 第 58–61 行仍查 Program.cs 两个旧彩色徽标。改查 StatusArt.cs 黑白模板、四态、10 帧、95 ms 和系统减弱动态时首帧。
- 请在 docs/parity.md 标记 Windows 按 HKL 路由，无法区分共用布局的文本服务。右 Alt 对应右 Option。检测依据布局、卸载注册表中的显示名，微信和豆包建议只提供预设，未解析私有配置。权限面板区分监听注册与实际可用性。

## 待验与回退

已有实例保持运行。DesktopTest 只编译 Lab 和 Pipeline，本次未运行这两项桌面链路，也未启动开发版常驻程序。仍需正常退出已有实例后在本地离线练习框实测物理按松、真实输入法与切换、断开设备、休眠、快捷键冲突、实际临时听写和剪贴板冲突、托盘深浅色及减弱动态、100% / 150% 真机截图、重启与回退。Mac 未构建，未做双端实机对照。回退时正常退出开发版，使用原发布目录中的 1.0.0，旧版只识别原单键等字段，旧版保存会丢失新增路由，切回前保留本机配置副本。