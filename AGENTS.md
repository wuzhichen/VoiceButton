# VoiceButton · T3 Code 双端约定

在两个系统都以仓库根为工作区。先读 README.md、shared/behavior.json、shared/design/tokens.json 和 docs/parity.md，再看当前平台说明。双端以 macOS 0.2.1 的界面、菜单、图标和交互为产品基准。先看 apps/macos/README.md、VoiceSettings.swift、Permissions.swift、IconArt.swift 和 main.swift。shared/design/VoiceButton.svg 与 tokens.json 是共享参照；windows-1.0.0.* 仅作原版回归。保留 Windows 特有能力，未迁移的部分列入 docs/parity.md。不要让两端各自创建仓库、独立交互规则或自行替另一端生成图标。

## 工作路径与分支

1. 检查 git status -sb、git remote -v、git fetch origin。工作区干净时 git switch main && git pull --ff-only。不要丢弃或覆盖已有工作，不强推，不在两台机器上同时写同一分支。
2. Windows 改 apps/windows、docs/windows、releases/windows，分支 win/<task>；Mac 对应 macos 目录，分支 mac/<task>。共享改动在 shared/<task> 先约定一个负责人，改 shared/、tools/、docs/parity.md 等，由另一端拉取复用。必要时用独立 worktree。切换机器前先提交并推送明确的任务分支，再在另一端 fetch、检出；不要拷贝 .git。避免把同一变更重复提交成两份。
3. 新功能同时记录 Windows 和 Mac 的影响。每个 PR 写清平台、验证命令、实测/未测及回退办法。两端使用同一交互、布局、中文文案、色值和图形；系统权限提示和键名允许平台化。差异必须列入 docs/parity.md，并跟踪至补齐。
4. 新版本使用新目录，不能覆盖已发布文件。可执行物按 releases/README.md 存放。严禁提交个人设置、录音/转写、屏幕上的真实聊天内容、凭据、证书、IDE 缓存及构建树。

## 验证

- 共用：仓库根执行 node tools/icons.mjs --check 和 node tools/check.mjs。icons.mjs 仅维护旧 Windows 图标及对照稿；check.mjs 同时核对 Mac 基准和 Windows 现状。修改图标时同步 Mac SVG、IconArt.swift 与共享参照，不用旧版生成器覆盖新设计。
- Windows：在 Windows 本机运行 .\apps\windows\build.ps1 -Test -DesktopTest。必要时在离线练习框复测，结果记录到 docs/windows/。运行中已有实例须正常退出，不能强杀用户正在用的程序。
- macOS：在仓库根运行 bash apps/macos/test.sh 构建 Swift 工程并运行本平台自测及 shared/tests/GestureVectors.json，验证图标、菜单、权限、鼠标事件及输入法。实际网络和硬件条件不满足时明确标注未测。
- 不自研语音识别；不读取外部输入正文，不保存转写。长按结束不补点击、不发 Enter。双击时，明确正在组字，或焦点、设备、权限、密码、选区等条件不明确时不发 Enter。仅组字状态未知且其他检查全部通过时，允许双击发送一次 Enter。测试只用本地离线控件，不在聊天、邮件、终端或真实表单试发送。
- 汇报时给出实际 commit、测试输出、成品相对路径和待验证项。只完成一端时不能声称双端已经一致。
