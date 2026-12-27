# VoiceButton · T3 Code 双端约定

在两个系统都以仓库根为工作区。先读 README.md、shared/behavior.json、shared/design/tokens.json 和 docs/parity.md，再看当前平台说明。Mac 首次导入请读 apps/macos/README.md。不要让两端各自创建仓库、独立交互规则或自行替另一端生成图标。

## 工作路径与分支

1. 检查 git status -sb、git remote -v、git fetch origin。工作区干净时 git switch main && git pull --ff-only。不要丢弃或覆盖已有工作，不强推，不在两台机器上同时写同一分支。
2. Windows 改 apps/windows、docs/windows、releases/windows，分支 win/<task>；Mac 对应 macos 目录，分支 mac/<task>。共享改动在 shared/<task> 先约定一个负责人，改 shared/、tools/、docs/parity.md 等，由另一端拉取复用。必要时用独立 worktree。切换机器前先提交并推送明确的任务分支，再在另一端 fetch、检出；不要拷贝 .git。避免把同一变更重复提交成两份。
3. 新功能同时记录 Windows 和 Mac 的影响。每个 PR 写清平台、验证命令、实测/未测及回退办法。两端使用同一交互、布局、中文文案、色值和图形；系统权限提示和键名允许平台化。差异必须列入 docs/parity.md，并跟踪至补齐。
4. 新版本使用新目录，不能覆盖已发布文件。可执行物按 releases/README.md 存放。严禁提交个人设置、录音/转写、屏幕上的真实聊天内容、凭据、证书、IDE 缓存及构建树。

## 验证

- 共用：仓库根执行 node tools/icons.mjs --check 和 node tools/check.mjs。工具只维护 Windows 现有图标与 SVG 对照稿。Mac 端带入已有图标，未经协调不得改动另一端资源。视觉改动须对照两端后再统一。
- Windows：在 Windows 本机运行 .\apps\windows\build.ps1 -Test -DesktopTest。必要时在离线练习框复测，结果记录到 docs/windows/。运行中已有实例须正常退出，不能强杀用户正在用的程序。
- macOS：在 Mac 本机构建现有 Swift 工程；接入后记录实际命令，运行本平台自测并消费 shared/tests/GestureVectors.json，验证图标、菜单、权限、鼠标事件及输入法。实际网络和硬件条件不满足时明确标注未测。
- 不自研语音识别；不读取外部输入正文，不保存转写。长按结束不补点击、不发 Enter；焦点、设备、权限、组字、密码、选区等条件不明确时不发 Enter。测试只用本地离线控件，不在聊天、邮件、终端或真实表单试发送。
- 汇报时给出实际 commit、测试输出、成品相对路径和待验证项。只完成一端时不能声称双端已经一致。
