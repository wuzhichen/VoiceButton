# Windows 第三方应用长按听写

本机只读检查了窗口类、进程归属和 UI Automation 控件类型，没有读取外部正文或剪贴板。

- Magpie 0.1.7782 的 WailsWebviewWindow 内嵌 Edge WebView2。编辑框和文档控件由 msedgewebview2 子进程提供，原来的同进程判断会拒绝它们。现在校验普通权限、键盘焦点、浏览器子窗口类、进程和顶层窗口归属。已观察到两类控件都匹配，错误进程号被拒绝。可写文档和输入框保留原位语音，非编辑文档等区域走临时听写。跨进程控件不触发双击回车。
- Pulse 1.0.64 在检查时只公开 PulseMainWindow 顶层窗口，无法从中识别更细的自绘区域。旧路径直接触发输入法，候选字出现并不代表文字已提交给本地控件。现在要求 pulse 进程、对应窗口类和主窗口焦点同时匹配。可识别的编辑框和子窗口排除在此规则之外。若自绘编辑器完全不暴露自身，仍可能按文件区处理。

两类临时听写均沿用「资源管理器空白区域听写并复制」开关、组字等待及剪贴板冲突保护。关闭开关可停用这些区域的面板。macOS 无改动。代码回退可在 Windows 分支 revert 本次提交。

## 验证

- 运行 `.\apps\windows\build.ps1 -Test -DesktopTest -Isolated`，20/20 共享向量和 81 项附加检查通过。
- 在 apps/windows/build/isolated 运行 `VoiceButton.Lab.exe --auto`，7/7 通过。运行 `VoiceButton.Pipeline.exe --auto`，PASS click=1/1 Enter=2 holds=2/2 paired=14 E0 38=1/1。
- `node tools/icons.mjs --check` 和 `node tools/check.mjs` 通过。
- 未在真实应用发送按键或进行麦克风听写。Magpie 当前前台焦点、Pulse 实际长按、微信语音最终上屏及自动复制仍需实机验证。未覆盖其他版本或 macOS 运行时。