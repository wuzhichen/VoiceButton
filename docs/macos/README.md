# macOS 验证记录

## 2026-12-30 中键防回跳与双击复核

代码提交 `4ce8e5b` 和 `e8e6ea0`。此前保护开关为开，但识别到 BetterAndBetter 后 Quartz 过滤器数量为零。输入法提交、编辑器重排或应用不提供可靠的光标信息时，松手后再尝试恢复位置可能来不及。

现在手势工具运行时优先在 `cgAnnotatedSessionEventTap` 尾部处理，创建失败则尝试 `cgSessionEventTap`。按下先拦截，短按恢复，越界拖动放行，长按及松手后 100 毫秒的尾随按下不重放。停用保护、暂停或改用侧键会移除中键过滤。光标纠偏仍只读取字符数和范围。

双击批量查询缺项时只补查范围，接受单一且一致的插入点。只读控件即使把自身标为可编辑祖先，也必须能确认可写。状态未知、查询超时、信息冲突、多光标、选区、组字、密码与换焦均不发 Enter。

从 `e8e6ea0` 导出并运行 `bash apps/macos/test.sh --offline-lab`、`node tools/gesture-sweep.mjs` 和 `apps/macos/build/vector-tests --check build/GestureSweep.json`。12 组自检、36 个基础场景和包含基础场景的 2341 个扩展场景全部通过。正式与测试目标均通过 `-warnings-as-errors -typecheck`。三轮独立 AppKit 控件测试中，正常插入点各记录一次模拟回车按松，重复提交请求不会产生第二次回车。已选中、模拟组字、只读、密码和换焦路径均拦截。

另在临时 Electron 44.13.3 测试应用内核对普通与模拟组字两种状态。四个编辑框均未提供可确认的组字范围，两种状态下均拦截，另两个只读与密码框也均拦截。Sublime Text 4215 的独立安全模式离线文稿仅暴露窗口级焦点。未向真实应用投递按键，未读取外部正文。上述测试不能证明物理中键、手势驱动重放或真实输入法已经端到端通过。

构建产物为 `apps/macos/build/VoiceButton.app`。独立导出与工作区构建逐文件相同，主程序 SHA-256 为 `182c9b0e973de54bff69053b34a31dca8ff5198396e96ebe76046ea5e5dea9ea`。回退时正常退出应用并恢复更新前的整个应用包，保留原设置。应用签名改变后需重新核对辅助功能和输入监控。

原位安装并重新授权后，确认单实例运行，实际加载文件与受测构建一致。BetterAndBetter 保持运行，事件过滤器已在标注会话阶段启用。观察到语音快捷键按下后恢复空闲，设置与登录项保持不变。用户实机反馈松开中键后未再回跳。本次反馈仅覆盖回跳，未确认各编辑器的双击发送或其他手势工具。

## 2026-12-30 手势与听写优化开发版

受测整合提交为 `ae03b960dea1dae36fa85280a6df16d728675891`，Mac 实现为 `c699b15`。基线 `f19c30e` 单独保存了原工作区已有的中键过滤和手势兼容改动。macOS 27.3（26C62），arm64，Swift 6.4.4，以 Swift 5 语言模式面向 macOS 13.0 构建。保留现有菜单、映射、阈值和发布版本。

- 用运行应用列表观察后台手势工具的启停。只有匹配集合变化或主动复核时才调整过滤。按住期间保留原路由，松开和尾随点击保护结束后再切换。候选长按越界后即使返回原点也不触发。已经听写时移动不影响松键。
- 双击复核保留原鼠标、位置、焦点和按下序号。焦点通知、设备断开、越界或后续按下都能撤销过期请求。使用系统的 `AXTextInputMarkedRange`，兼容 `AXMarkedTextRange`。焦点通知不可用、选区或组字状态未知时跳过回车，长按语音独立工作。
- 光标保护的周期采样在串行后台队列执行，每次最多一个请求，松键不等查询。只读字符数和位置，纠偏前仍复核焦点与位置。访达临时听写按编辑事件重排定时器，保留组字、失焦和剪贴板保护。

从整合提交导出的干净目录运行以下命令。

```sh
node tools/icons.mjs --check
node tools/check.mjs --release
bash apps/macos/test.sh --offline-lab
node tools/gesture-sweep.mjs
apps/macos/build/vector-tests --check build/GestureSweep.json
codesign --verify --deep --strict --verbose=2 apps/macos/build/VoiceButton.app
```

图标、版本、历史发布包和本地 ad hoc 签名通过。11 组原生自检、36/36 共享场景及 2341/2341 扩展模拟通过，扩展数包含原 36 项。正式和测试目标均通过 `-warnings-as-errors -typecheck`。3 轮独立 LSUIElement 测试均观察到启动和退出，真实 AppKit 控件的插入点、选区、模拟组字、只读框、空密码框与焦点通知撤销均通过。测试进程不激活前台，不发系统按键。

在独立测试进程的同一 AppKit 文本框上，预热后交替执行单项和批量读取。3 轮共 300 对，字符数、光标和选区一致。两次单项读取的中位数为 54 微秒，P95 为 102 微秒。批量读取的中位数为 37 微秒，P95 为 67 微秒。仅测就绪控件的两项元数据调用，不代表真实听写耗时、CPU 或松键延迟。

产物 `apps/macos/build/VoiceButton.app` 与工作区构建逐文件一致。包内主程序 SHA-256 为 `877971a2a663faad5886c4e39401f8ca315103e2588b1370c7e7a35f9a6a3e7d`。未替换原安装或发布归档，停止使用开发构建即可保持原安装，源码回退参照 `f19c30e`。未验证真实鼠标与手势工具共存、第三方输入法、麦克风、真实转写与剪贴板竞争。

## macOS 1.1.0（build 6）发行验证

基于 `21ff338`，菜单从应用包读取版本。`bash apps/macos/test.sh` 完成 Apple 芯片构建、签名、9 组原生自检和 20/20 个共享模拟手势场景。`node tools/icons.mjs --check`、`node tools/check.mjs` 均通过。

[发行包及 SHA-256](../../releases/macos/1.1.0/) 使用 `ditto -c -k --norsrc --keepParent` 封装。解包后核对版本 1.1.0、构建号 6、最低系统 13.0，`codesign --verify --strict` 通过，`diff -qr` 确认与受测应用一致。仅有本地 ad hoc 签名，未经公证。未替换已安装实例，未实测物理鼠标、权限重授、麦克风、真实输入法和跨平台截图。回退时先退出，再恢复 [0.2.1](../../releases/macos/0.2.1/)。

## macOS 0.2.1（build 5）接入验证 · 2026-12-27

来源：已安装版本对应的 0.2.1 源码，仓库接入前基线 `5d9c40d`。环境：macOS 27.3 (26C62)，arm64，Swift 6.4.4，Swift 5 语言模式，目标 macOS 13.0，Node 26.15.1。

- `bash apps/macos/test.sh`：Info.plist、ICNS 多尺寸解码、ad hoc 签名校验通过。9 组原生自检通过，覆盖权限四组合、按键与路由、探测、光标保护、访达、双击及长按释放。沙盒下有键盘布局及 XPC 服务警告，不能推断真实输入源检测通过。
- `PASS: 20 shared macOS gesture vectors (simulated)`：读取 [共享向量](../../shared/tests/GestureVectors.json)，验证声键按下/释放、Enter、指定的原生点击数及释放时间。G08 使用虚拟时钟模拟延迟；G17、G18 将第二事件源及注入事件作为非 HID 输入忽略，不能证明真实驱动过滤成功。
- `node tools/icons.mjs --check`、`node tools/check.mjs`：原 Windows 资源、共享向量、两平台静态检查和发行包 SHA-256 通过。不是双端图形实测。
- [归档](../../releases/macos/0.2.1/)：使用 `ditto -c -k --norsrc --keepParent` 封装原版构建，解包后 `codesign --verify --strict` 通过；可执行文件、ICNS 和 Info.plist 与已安装版和接入后构建逐字节一致。非 Developer ID，未经公证。

未实测：物理鼠标、真实权限变化、各输入法与麦克风、实际焦点/组字、登录项、跨平台截图及 Windows 编译。参见 [双端验收](../parity.md)。本次未更换用户安装的应用，开发构建可直接停用，原版归档独立保留。
