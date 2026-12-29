# macOS 验证记录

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
