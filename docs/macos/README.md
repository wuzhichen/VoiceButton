# macOS 1.1.0（build 6）发行验证

基于 `21ff338`，菜单从应用包读取版本。`bash apps/macos/test.sh` 完成 Apple 芯片构建、签名、9 组原生自检和 20/20 个共享模拟手势场景。`node tools/icons.mjs --check`、`node tools/check.mjs` 均通过。

[发行包及 SHA-256](../../releases/macos/1.1.0/) 使用 `ditto -c -k --norsrc --keepParent` 封装。解包后核对版本 1.1.0、构建号 6、最低系统 13.0，`codesign --verify --strict` 通过，`diff -qr` 确认与受测应用一致。仅有本地 ad hoc 签名，未经公证。未替换已安装实例，未实测物理鼠标、权限重授、麦克风、真实输入法和跨平台截图。回退时先退出，再恢复 [0.2.1](../../releases/macos/0.2.1/)。

## macOS 0.2.1（build 5）接入验证 · 2026-12-27

来源：已安装版本对应的 0.2.1 源码，仓库接入前基线 `5d9c40d`。环境：macOS 27.3 (26C62)，arm64，Swift 6.4.4，Swift 5 语言模式，目标 macOS 13.0，Node 26.15.1。

- `bash apps/macos/test.sh`：Info.plist、ICNS 多尺寸解码、ad hoc 签名校验通过。9 组原生自检通过，覆盖权限四组合、按键与路由、探测、光标保护、访达、双击及长按释放。沙盒下有键盘布局及 XPC 服务警告，不能推断真实输入源检测通过。
- `PASS: 20 shared macOS gesture vectors (simulated)`：读取 [共享向量](../../shared/tests/GestureVectors.json)，验证声键按下/释放、Enter、指定的原生点击数及释放时间。G08 使用虚拟时钟模拟延迟；G17、G18 将第二事件源及注入事件作为非 HID 输入忽略，不能证明真实驱动过滤成功。
- `node tools/icons.mjs --check`、`node tools/check.mjs`：原 Windows 资源、共享向量、两平台静态检查和发行包 SHA-256 通过。不是双端图形实测。
- [归档](../../releases/macos/0.2.1/)：使用 `ditto -c -k --norsrc --keepParent` 封装原版构建，解包后 `codesign --verify --strict` 通过；可执行文件、ICNS 和 Info.plist 与已安装版和接入后构建逐字节一致。非 Developer ID，未经公证。

未实测：物理鼠标、真实权限变化、各输入法与麦克风、实际焦点/组字、登录项、跨平台截图及 Windows 编译。参见 [双端验收](../parity.md)。本次未更换用户安装的应用，开发构建可直接停用，原版归档独立保留。
