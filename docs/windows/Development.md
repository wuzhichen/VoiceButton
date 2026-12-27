# VoiceButton Windows · 开发交接

## 1.1.0 · 当前构建

以 macOS 0.2.1 为产品基准。参见[使用说明](../../apps/windows/README.md)、[快捷键与界面迁移](MacParity-021.md)、[托盘菜单](TrayMenu.md)、[第三方应用路由](AppCapture.md)和[听写框恢复](CaptureLifetime.md)。

在仓库根执行 `.\apps\windows\build.ps1 -Test -DesktopTest -Isolated`。若已有实例使用 `build\isolated`，请改用独立源码目录。离线测试工具不归档，仅交付 [1.1.0 成品和校验值](../../releases/windows/1.1.0/)。构建结果、未测范围与回退见[验证记录](TestReport-1.1.0.md)。

## 以下为 1.0.0 历史交接记录

目标：Windows 11 x64。以 Mac 0.1.1 的操作习惯为基线，使用 Windows 原生桌面 API 重新实现。它只触发已配置的微信输入法，不获取音频、不做转写、不联网。运行与编译均不需要管理员权限、后台脚本、驱动安装或用户账号。

## 1. 构建与发布

本机为 Windows 11 26H2 x64（26300.10253），.NET Framework Release 534296，.NET 10.0.16 桌面运行时已装但没有 dotnet SDK。因此采用系统自带 .NET Framework 4.8.1 / C# 5 / WinForms，GUI 子系统、x64、asInvoker、uiAccess=false、PerMonitorV2。依赖 Windows 提供的 .NET Framework 4.8+ 和 UI Automation；不是捆绑整个 CLR 的自包含包，也不是 Native AOT。无需 .NET 10 SDK。未作 Authenticode 签名。

克隆整个仓库。PowerShell 在 apps/windows 目录运行（图标和测试向量从 ../../shared 加载）：

~~~powershell
.\build.ps1                       # 仅生成应用
.\build.ps1 -Test -DesktopTest    # 重建、执行离线测试、编译两个 GUI 验收程序
.\build.ps1 -Observer             # 可选：独立只观察探针
.\build\VoiceButton.exe --diagnose
~~~

脚本直接用 %WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe 和 WPF 目录下的 UIAutomationClient、UIAutomationTypes、WindowsBase。源文件 UTF-8，脚本指定 /codepage:65001。若组织策略不允许运行脚本，请按组织批准的流程构建；无需修改全局执行策略。备选：安装了 .NET Framework 4.8 开发包的 Visual Studio 可打开 VoiceButton.csproj。实测路径是 build.ps1。编译前请退出相同路径的运行副本；构建器会更新 build 目录。旧式编译器每次构建的时间戳与模块标识可能不同，复现以源码、版本、测试和功能为准。

发布只需 build\VoiceButton.exe 及中文说明。发布目录不得包含 Tests 二进制、用户配置、缓存、任何日志。先解压到普通用户目录，不要从压缩文件内直接运行。Windows 文件来源、企业策略或沙盒创建的文件可能影响 .NET 加载；不要求提权或修改安全策略。已提供直接验证过的独立 EXE。首次启动显示本地诊断，之后默认仅驻留托盘。再启动会唤起原实例。--diagnose 从只观察模式开始，同一文件改名为 VoiceButton.diagnose.exe 也可使用此模式。若已经运行，第二次启动仅请求显示已有窗口，不会改变其启停状态。

## 2. 文件与数据流

- App/Program.cs：STA 主入口、Local 会话互斥量和唤醒事件、托盘图标、设置菜单、首次引导。左键打开练习框，右键菜单包含暂停、重置、重新检测、触发键及阈值、长按键、扫描码、双击、光标尾随保护、文件区兜底和登录启动。
- App/Native.cs：Win32 结构、窗口、桌面、鼠标、原始数据与 SendInput。采用 x64 INPUT 40 B、RAWINPUTHEADER 24 B、鼠标 RAWINPUT 48 B、MSLLHOOKSTRUCT 32 B，测试断言布局。应用独有的 dwExtraInfo 标记防止自己重放的鼠标事件再次进入识别。
- App/MouseSource.cs：独立 STA 窗口线程和 WH_MOUSE_LL。只接管指定的物理按钮，其他按键、修饰组合、滚动、第三方合成及本进程事件放行。回调不读磁盘、不等 UIA。使用 RegisterRawInputDevices 的 INPUTSINK 和 DEVNOTIFY，非独占。原始输入只提供设备身份、按松统计和移除信号，不产生第二份手势。按松按代次、方向、时间差（35 ms）关联，允许 Raw 先到。最多等 28 ms 的配对时间，长按结束直接处理。设备匿名编号仅存在于内存；身份不明不发双击回车。若驱动只产生 Raw、完全没有低层按松，不能可靠滤掉长按点击，不启用 Raw 单路注入，请改用可正常观察的侧键或检查驱动。诊断的合成数不等于实物动作数。
- App/Gesture.cs：纯状态机。输入为单调毫秒、位置、设备和目标快照；不读系统时间或窗口。Idle → Pending → Speaking → Idle。默认 180 ms（120/180/250/350）。按下时间戳为起点，不因等待匹配另加完整阈值。系统双击间隔限 250–500 ms，10 个逻辑像素，第二次释放 45 ms 后再次取焦点，450 ms 冷却。可编辑目标第一下短按暂存；普通链接短按尽快重放，指针移开或目标变更时丢弃。计时由消息泵驱动，不能保证毫秒级实时调度；没有讲话上限。
- App/Focus.cs：单一后台 MTA 检查普通桌面、进程令牌完整性和提升状态、前台窗口、焦点 HWND、进程、UIA RuntimeId、角色、密码/只读、选区、编辑边界。拒绝已知终端、凭据和高权限程序。只比较属性和范围端点，不读 Value、正文、所选文字或窗口标题。缓存从开始取样算 300 ms 有效，过期/阻塞不走回车路径。已知 IME 组合通过 WinEvent、IMM 长度与本地 WM_IME_* 标记拦截；部分跨进程 TSF 应用不暴露完整状态。窗口和焦点改变立即使代次过期。普通按钮、文件列表、选区、未知或指针在输入框外时不发送 Enter。浏览器和 Electron 的可访问性提供程序可能缺失或迟到。每次 UIA 重查后还检查代次、最后输入时间、焦点和修饰键；焦点核验与 SendInput 不是原子操作。
- App/Controller.cs：单线程归并信号、转写启动、确认按键所有权、45 ms 后再请求一次新 UIA 快照，超时即丢弃。暂停、切换、断连、锁屏、注销、睡眠、正常退出时取消未决动作，释放本工具成功按下的键，恢复不续录。只在离线 Pipeline 构建时定义 LOCAL_PIPELINE，重定向到本进程控件，正式构建不定义。
- App/Settings.cs：默认右 Alt 扩展扫描码 E0 38，释放增加 KEYUP；可切换 VK_RMENU，不同时发两条路径。备选右 Ctrl、右 Shift、F6–F12，仅在微信设置明确支持并手动证实后使用。非组合模式，不猜免提键序。按键前检测修饰键、目标键与桌面，检查 SendInput 成功数量并补救部分失败；不无条件释放其他按键。按住期间用实物操作相同修饰键、系统切换到安全桌面、程序崩溃均可能影响键状态，必要时手按并松开一次，或用托盘重置。
- 光标保护：Windows 版从源头过滤长按触发按钮，不在释放时补点击。开启保护还隔离中键释放后 100 ms 的尾随点击，关闭仅撤销额外防抖，不会让长按重新单击。不会发 End、点击旧光标、写回整段文字或强制恢复选区。没有证据证明 Windows 需要猜测式恢复；若微信或宿主自己移动插入点，不承诺自动纠正。实测请按 W06/W07 对照。
- App/Capture.cs：只在已识别的桌面或资源管理器文件区域使用可以接收 IME 的小窗，搜索和重命名优先走编辑框。先确认临时窗得到焦点再触发；松开先释放，至少 850 ms 且稳定 650 ms、无正在组字才复制。8 秒只限制松开后的收尾等待。空白不写，冲突或不确定保留供手动复制；Esc 或切走取消，只有自己仍在前台才尝试还焦。写入前预分配内存，在 OpenClipboard 锁内复核原序号；不回读旧剪贴板。Windows 的 EmptyClipboard 与 SetClipboardData 并非事务，极端的系统写入失败无法还原旧数据。其他非编辑位置交给微信原生处理，工具不擅自切换窗口。
- App/Diagnostics.cs：本地多行控件、两路计数、设备编号、时差、焦点结论、程序按松和实际换行计数。当前字符数只来自本地练习框。诊断不持久化输入；短暂键态是采样观察，不能认定语音成功。窗口关闭时清空本地练习框。

## 3. 设置与排障

%LOCALAPPDATA%\VoiceButton\settings.ini：hold、button、key、double、guard、shell、scan、welcome1。写同目录临时文件再 MoveFileEx(REPLACE_EXISTING | WRITE_THROUGH)。暂停仅在本次会话有效。登录启动默认关闭，只通过用户主动点击修改 HKCU\Software\Microsoft\Windows\CurrentVersion\Run 的 VoiceButton 值；若同名指向别处拒绝覆盖。移动应用前先关闭登录启动，退出，再移动。卸载同理，删除程序和可选偏好即可。没有服务、录音缓存、云端密钥、驱动或全局映射改动。

先手按实物右 Alt，再验证中键，最后核对练习框实际成文和停止状态。只有原始事件时不强行转发；低层按松正常而无设备配对时不要假定双击可用；两路正常而程序按松为 0 时检查焦点、权限和阈值。程序按松都有而无转写，先用实物键对照，再将右侧修饰键改为虚拟键模式测试，勿同时开启其他映射工具。若系统静默移除钩子，托盘重新检测。不要在真实聊天、控制台、表单、邮件中试双击。

## 4. 回归工具

- shared/tests/GestureVectors.json 与 docs/windows/Acceptance.md 按原交接材料保留。Tests/Tests.cs 读取原始场景，每例独立，按伪时钟推进。鼠标重放断言来自本进程隐藏 Win32 Edit 的实际消息接收数，语音只计数，不在外部窗口注入按键。
- VoiceButton.Observer.exe 为独立被动探针，不拦截也不注入。请先退出正式版。VoiceButton.Lab.exe 在自己的本地控件上循环验证 UIA 和消息，运行时保持窗口前台。VoiceButton.Pipeline.exe 用自己的练习框和模拟的边沿、设备及语音输出走完整控制器，输出限定为练习框的本地窗口消息。不要同时运行多个测试程序。两个 GUI 测试约数秒后查看窗口结果并退出。它们不能证明真实硬件、微信或浏览器通过。
- 自动数据和逐项验收见 [TestReport-1.0.0.md](TestReport-1.0.0.md)。未通过的实机项不因模拟返回 1 或日志里出现 Enter 而改判。
