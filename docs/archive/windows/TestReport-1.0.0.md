# VoiceButton Windows 1.0.0 · 本机验证记录

2026-12-27，新加坡时间。依据 Mac 0.1.1 交接包中 20 组手势数据及 22 项 Windows 清单。**自动化覆盖不能替代真实微信语音验收。**

## 环境、交付与结论

- Windows 11 26H2 x64，26300.10253。系统键盘布局 0804，现有扫描码重映射涉及左 Alt、左 Ctrl、左 Win，未涉及 E0 38。是否存在其他软件映射或 AltGr 联动待实物观察。
- 注册设备包含 HID 鼠标、触摸板及雷蛇、罗技相关条目；已安装 Razer Synapse 4.0.896、Logitech G HUB 2026.8.1050085。登记信息不等于实际使用的鼠标，没有修改驱动或映射。
- 微信输入法 3.0.5.10。已在本机设置页面确认「按住说话」勾选右 Alt，「快捷键全局生效」开启，按一下切换的模式未勾选。未修改配置。布局不等于活动输入源或微信已接受按键。
- .NET 10.0.16 仅运行时，无 SDK。实际使用系统 .NET Framework 4.8.1，C# 5、WinForms、x64 GUI、asInvoker。PE 机器码 8664，子系统 2，无签名。
- 可执行文件 VoiceButton.exe，便携包 VoiceButton-Windows-1.0.0-x64.zip，源码 VoiceButton-Source.zip，说明 Development.md。EXE SHA-256：F0385F61B8E8C9880809EDE350FD10C4C007DF5B86CBD873428A9BA4866D8F62。
- 右键托盘选择暂停或退出。若自行开过登录启动，移除前先关闭；退出后可删除应用，偏好保存在当前用户 LocalAppData 下的 VoiceButton 目录。本次未开启登录启动。

## 已执行的检查

1. 源码根目录执行 .\build.ps1 -Test -DesktopTest：交接 G01–G20 **20/20**，扩展检查 **35/35**，失败 0。原生点击数取本进程隐藏 EDIT 控件实际收到的消息；不向系统其他应用注入键。按住一小时是伪时钟推进，不是真人说了一小时。
2. 独立桌面程序 Lab：**7/7**。本地多行框、选区、只读、密码、普通按钮、成对中键且插入点不动、普通 Enter 只换一行。另一个进程可正确识别本测试窗的编辑框和只读框。布局 0804，普通完整性级别 0x2000。
3. 本地集成 Pipeline：正反顺序交错送入 8 条边沿，配对 8。真实本地窗口收到一次中键按松、一次 Enter（换行 CRLF）；模拟语音按松各一次。无系统语音或真实发送。
4. 原生只观察探针、启停切换、退出和重开均已实测。第二份应用启动时保持单实例，原窗口显示唤醒提示。临时沙盒直接创建的部分副本遇到 CLR “This application could not be started”；未改系统防护或权限。采用普通文件写入及独立 ZIP 读取器重验，交付 EXE 能打开，解包副本能唤醒原实例，内容逐字节一致。
5. 已修复：旧 File.Replace 在受限目录返回 0x80070005，改为同目录原子 MoveFileEx 后重测通过；TokenElevation 查询返回系统错误 24，按接口使用精确的 4 字节后，普通权限实机判定、跨进程可编辑验证均通过。

## 实物鼠标和语音

**核心实机链路通过。** 用户于 2026-12-27 在这台电脑的正式版本地多行框完成实测：物理右 Alt 和实际长按鼠标中键均可调起微信输入法，两次都成文、松开结束；快速双击只换一行。未向真实聊天或外部表单发送任何内容。没有在本报告中保存转写正文。

工具读数：设备 #1；中键低层 3 次按下 / 3 次松开，Raw Input 3 / 3，配对 6 个边沿，合成 0；最后一次短按两路均 89 ms。两路各记录滚动 1 次。右 Alt 共观测到 2 / 2，程序输出 1 / 1，最终已松开；程序普通 Enter 1，控件收到 1，控件收到中键 0 / 0，原生点击重放 0。仅此组动作能据此判定；没有把其他应用、35 秒长讲话或文件区剪贴板标为通过。

13:32 和 13:37 的同一运行实例均正常，超过 3 分钟。独立解压交付源码，重新执行 .\build.ps1 -Test -DesktopTest，20 + 35 项再次全部通过。

| ID | 实测动作 | 合格结果 | 结果与证据 |
|---|---|---|---|
| W01 | 在记事本手按物理目标键说话并松开 | 原生微信识别、停止、成文；记录实际键 | 通过（本地多行练习框替代记事本）：实物右 Alt 按住说话、松开结束并成文，用户确认。未另测记事本。 |
| W02 | 同一位置由程序模拟目标键 | 同样触发且松手结束，无 Alt 菜单或 Ctrl 残留 | 通过（同一练习框）：实物长按中键，扫描码模式触发微信输入法，松开成文。程序输出 1/1，右 Alt 最后为松开，随后普通 Enter 正常；未单独测 Alt 菜单型应用。 |
| W03 | 查看标准中键与原始输入诊断 | 一次动作只驱动一组边沿；滚动不触发 | 通过：同一匿名设备 #1，低层 3/3、原始 3/3，配对 6，合成 0；两路各记录滚动 1，未增加语音或回车。 |
| W04 | 浏览器普通链接中键单击 | 只开一个新标签，不说话也不按 Enter | 未测（浏览器）：G01 本地接收器实收一次，未用真实链接冒充实机结果。 |
| W05 | 记事本中键语音超过 35 秒，应用运行超过 3 分钟 | 无程序设定的中断；松手前不提前释放 | 未测（35 秒真人长语音）：同一发布实例 13:32 至 13:37 持续运行超过 3 分钟；G13 假时钟 3,600,000 ms 才释放。 |
| W06 | 在文稿“前文｜后文”竖线后定位，指针停在前文，长语音后松手，重复 3 次 | 尾字连续，后文未被挤乱、未跳文末 | 未测：仅验证本地控制插入点及不补点击，未做三次真实长语音。 |
| W07 | 同样动作在浏览器多行或富文本草稿复测 | 无尾字插回、无意外提交 | 未测：浏览器和富文本均待真人草稿回归。 |
| W08 | 手动改变光标、选择文字或切换窗口 | 不抢回旧光标、不在新窗口补 Enter | 未测（完整场景）：本机选区禁用和跨进程焦点分类已验；G07/G08 均未发 Enter。 |
| W09 | 在本地多行框双击、三击、慢速两次 | 快速双击只换一行；三击最多一次；慢速不回车 | 通过（真实快速双击）：用户确认只换一行；程序 Enter=1，练习框收到 Enter=1，中键按松 0/0，重放 0。三击和慢速两次仅有 G04、G05 自动覆盖。 |
| W10 | 只读区、模拟密码框、普通按钮、文件列表双击 | 不投递 Enter，不触发默认按钮 | 未测（完整场景）：Lab 的只读、模拟密码和普通按钮均禁止回车；文件列表待验。 |
| W11 | 两次短按间切换焦点、拖动、按修饰键、开始组字 | 不发 Enter | 未测（完整场景）：焦点、拖动、修饰键、模拟 IME 用例通过；跨进程 IME 组字待验。 |
| W12 | 双击中的第二下改为长按说话 | 只进行一次语音，不发 Enter | 未测（实物）：G06 仅语音键 1/1，回车 0。 |
| W13 | 资源管理器文件区、桌面分别长按 | 可在空白文稿粘贴完整转写；记录原生或临时窗路径 | 未测：文件区临时窗默认开，非文件区使用微信原生行为。未把分流代码当作微信可复制的证据。 |
| W14 | 资源管理器搜索框和临时测试文件重命名框 | 文字直接进入编辑处；撤销重命名，不改现有文件 | 未测：有可编辑焦点时不走文件区兜底。未改动用户文件。 |
| W15 | 临时窗空白、Esc、剪贴板变更、末字延迟 | 无误覆盖、无截断，必要时保留手动复制 | 未测（实机）：离线空白、延迟、稳定、组字与剪贴板序号冲突用例通过，未改写真实剪贴板。 |
| W16 | 长按时断开鼠标、暂停或退出 | 语音键已释放，无卡键和延迟点击 | 未测（实物）：G14/G15 模拟拔出 650 ms、暂停 820 ms 当下释放，退出路径在空闲时实测。 |
| W17 | 长按时锁屏、休眠、唤醒 | 安全释放，唤醒不续录 | 未测：没有主动锁屏或让用户电脑休眠；G16 睡眠前待定动作未补发。 |
| W18 | 左右键、滚轮、用户真实按住的 Alt 或 Ctrl | 正常，程序不释放用户按键 | 未测（完整组合）：真人滚动 1 次，未额外触发；实物右 Alt 单独按松正常。左右键及持续按住修饰键再按中键未完整实测，G20 通过。 |
| W19 | 修改阈值、触发键、双击和保护开关后重启 | 设置正确保存；暂停时原生鼠标正常 | 未测（完整实机流程）：暂停、恢复界面实测；临时目录四项设置及键、模式原子更新再读通过。 |
| W20 | 空目录解压、启动两次、再退出重开 | 单实例、托盘正常，无控制台依赖 | 通过（程序层）：独立 EXE 实开；干净目录解压的第二实例使原窗显示“已在运行，沿用本实例”，同一窗口句柄。开发中多次正常退出重开；未目视核对隐藏区图标数。 |
| W21 | 检查开机启动默认值及可逆开关 | 默认关；只有用户授权后才做开启实测并按要求恢复 | 未测（实际写入）：默认不写，仅用户点选可更改；未开启登录启动。 |
| W22 | 无权操作的高权限窗口、输入法未启用或焦点不可识别 | 不越权、不误发，状态或说明指出限制 | 未测（全部场景）：普通进程 0x2000 跨进程焦点判断已验证。未请求提升、未停用输入法，未知焦点按保守路径。 |

## 边界与回退

录音、识别、语音时长及部分非编辑区是否能原生复制由微信决定。Windows 不保证跨进程提供准确 UIA/IME 元数据；高完整性、终端、敏感或未识别场景不强行接管。双击相当于普通 Enter，可能提交消息。断开、锁屏、切换目标等不能与输入发送形成系统级原子事务；强制终止时手动按松目标键。仅采用长按隔离与尾随过滤，不重写光标或正文。详情见 Development.md。

## 自动结果原文

~~~text
PASS  G01 link single   down/up/enter=0/0/0 clicks=1 release=-1
PASS  G02 hold   down/up/enter=1/1/0 clicks=0 release=2800
PASS  G03 double   down/up/enter=0/0/1 clicks=0 release=-1
PASS  G04 triple   down/up/enter=0/0/1 clicks=0 release=-1
PASS  G05 slow pair   down/up/enter=0/0/0 clicks=2 release=-1
PASS  G06 first tap then hold   down/up/enter=1/1/0 clicks=0 release=1750
PASS  G07 focus moved   down/up/enter=0/0/0 clicks=1 release=-1
PASS  G08 focus changed before delayed dispatch   down/up/enter=0/0/0 clicks=0 release=-1
PASS  G09 secure   down/up/enter=0/0/0 clicks=2 release=-1
PASS  G10 readonly   down/up/enter=0/0/0 clicks=2 release=-1
PASS  G11 movement   down/up/enter=0/0/0 clicks=1 release=-1
PASS  G12 different devices   down/up/enter=0/0/0 clicks=2 release=-1
PASS  G13 one hour no watchdog   down/up/enter=1/1/0 clicks=0 release=3600000
PASS  G14 detach   down/up/enter=1/1/0 clicks=0 release=650
PASS  G15 pause   down/up/enter=1/1/0 clicks=0 release=820
PASS  G16 sleep pending   down/up/enter=0/0/0 clicks=0 release=-1
PASS  G17 raw plus hook duplicate   down/up/enter=1/1/0 clicks=0 release=600
PASS  G18 own replay ignored   down/up/enter=0/0/0 clicks=0 release=-1
PASS  G19 double disabled   down/up/enter=0/0/0 clicks=2 release=-1
PASS  G20 modifier held   down/up/enter=0/0/0 clicks=0 release=-1
PASS  x64 INPUT / RAWINPUT / header / mouse hook layout
PASS  E0 38 one down + up
PASS  VK_RMENU fallback
PASS  Enter not numpad
PASS  mouse tag + side button
PASS  UIA expired / negative
PASS  ambiguous / conflicting readonly
PASS  terminal / credential excluded
PASS  clipboard delay
PASS  late text + stable
PASS  empty cancel
PASS  clipboard collision
PASS  marked composition
PASS  raw before hook
PASS  hook before raw
PASS  raw missing -> no identity
PASS  release does not wait
PASS  ambiguous devices
PASS  selection
PASS  ime
PASS  shift
PASS  expired
PASS  off target
PASS  unknown device
PASS  window switched
PASS  cancel after second up
PASS  drag out and back
PASS  repeat down
PASS  threshold 120
PASS  threshold 180
PASS  threshold 250
PASS  threshold 350
PASS  tail ghost blocked
PASS  settings replace + reload
PASS  invalid settings
Vectors: 20/20; extra: 35 passed; failures: 0
~~~
