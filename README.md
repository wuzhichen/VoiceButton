<img src="shared/design/VoiceButton.svg" width="68" alt="VoiceButton">

# VoiceButton

按住鼠标滚轮说话，松开成文。短按保留原生点击，同一编辑框内双击触发一次普通 Enter。转写由外部输入法或语音工具负责。VoiceButton 不录音、不上传输入内容。

**一个产品、两套原生实现。** 在两台机器的 T3 Code 中都打开仓库根目录。已导入 Windows 1.0.0 和 macOS 0.2.1。**后续两端界面、交互、文案及图标以 Mac 0.2.1 为准**。Windows 当前仍保留原版，迁移清单见 [双端验收](docs/parity.md)。

## 运行与开发

- **Windows x64**：[下载可运行 EXE](releases/windows/1.0.0/VoiceButton.exe) · [使用说明](apps/windows/README.md) · [开发说明](docs/windows/Development.md) · [实机记录](docs/windows/TestReport-1.0.0.md)。依赖 Windows 上的 .NET Framework 4.8+，无需管理员权限。托盘右键设置或退出。双击可能提交消息，只在本地练习框测试。
- **macOS**：[Apple 芯片 0.2.1](releases/macos/0.2.1/VoiceButton-macOS-0.2.1-arm64.zip) · [构建与使用](apps/macos/README.md) · [验证记录](docs/macos/README.md)。macOS 13+，本地 ad hoc 签名，未经公证。
- **两端共用**：[行为参数](shared/behavior.json) · [20 组手势测试](shared/tests/GestureVectors.json) · [视觉源数据](shared/design/tokens.json) · [一致性验收](docs/parity.md) · [Agent 规则](AGENTS.md)。

~~~powershell
# 在 Windows 仓库根目录编译并运行 20 个共享场景和 35 个额外检查
.\apps\windows\build.ps1 -Test -DesktopTest
# 首次查看诊断；不会安装服务
.\apps\windows\build\VoiceButton.exe --diagnose
~~~

~~~sh
# 仅 Mac：编译、自检并运行共享手势用例
bash apps/macos/test.sh

# 双端，Node.js 18+，无需 npm install；普通 Windows 编译不依赖 Node
node tools/icons.mjs --check
node tools/check.mjs
~~~

## 目录

~~~text
apps/windows/       WinForms、Win32、项目、测试和构建脚本
apps/macos/         Swift / AppKit、图标、测试和构建脚本
shared/design/      Mac 基准 SVG、统一视觉参数、Windows 1.0.0 原始资源
shared/tests/       平台无关的输入场景与预期
shared/behavior.json 统一阈值、保护策略和系统键映射
docs/               一致性验收、两端开发与测试记录
releases/           按平台和版本归档可运行成品及校验和
tools/              无第三方依赖的图标生成与一致性检查
~~~

## 两机协作

每台机器独立克隆，不同步 .git 或构建目录。先同步 main，再分别开 win/、mac/、shared/ 任务分支。跨端改动保持体验和视觉一致，以 Mac 版作为设计参照。发版前在各自系统上构建、实测并记录，不能以另一端的通过结果代替。详见 [AGENTS.md](AGENTS.md)。
