# Windows 1.1.0 · 构建与测试

使用 Windows 10/11 x64、.NET Framework 4.8+ 和 PowerShell。构建脚本调用系统编译器，无需下载 NuGet 包。在仓库根目录运行：

```powershell
.\apps\windows\build.ps1 -Test -DesktopTest -Isolated
```

`-Test` 运行共享手势场景和 Windows 专项检查。`-DesktopTest` 只编译 Lab 和 Pipeline，需在交互桌面依次运行它们做离线验收。见[开发版验证记录](GestureReliability.md)和 [1.1.0 发布记录](TestReport-1.1.0.md)。需要观察器时运行 `.\apps\windows\build.ps1 -Observer -Isolated`。

`-Isolated` 将输出放在 `apps\windows\build\isolated`。如果该目录已被运行中的程序占用，使用独立源码目录构建。不要强制结束现有实例。

## 中键回跳回归

测试程序直接向 `MouseSource` 的事件路由输入鼠标钩子和 Raw Input 记录。测试构造器只编入测试程序，不安装系统钩子，不移动真实鼠标。

- 按下、松开分别覆盖只有钩子、只有原始输入、钩子先到和原始输入先到，共 16 种组合。
- 固定一个通道先到，另一个延迟 0 到 120 毫秒，逐毫秒扫描。每组包含完整事件及分别缺失一条按下或松开的五种情况，按住时长为 20、55、120、500 毫秒。共 4840 种时序，分 10 组报告，每组应为 484/484。检查仅接管一次、按松配平、时长和长短按分类。
- 单独核对原始设备未知、另一只鼠标先松开、工具重放、切换保护、焦点重置及系统时间戳回绕。早到的松手未能配对时只在长按启动前短暂等待，已开始听写的匹配松手立即释放。已知原鼠标仍按住时，另一只鼠标松开不能中断它。
- 双击回车要求可确认的单一插入点和空组字状态。外部控件没有输入上下文或组字长度查询失败时，保留短按和语音，禁止回车。练习框额外接收自己的组字起止消息。

使用手势软件时，在本地练习框把插入点留在两段测试文字之间，把鼠标停在前文，分别观察按下、听写和松手三个时刻。短按、拖动和关闭保护后的直通单独核对。锁屏或无法取得离线窗口焦点时，单独记录桌面测试未完成。

## 本机诊断

正常退出旧实例后，从仓库根目录启动诊断：

```powershell
.\apps\windows\build\isolated\VoiceButton.exe --diagnose
```

只在本地离线练习框测试手势。按[验收模板](Acceptance.md)记录实测范围，交付时仅归档 [VoiceButton.exe 和校验值](../../releases/windows/1.1.0/)。

[使用说明](../../apps/windows/README.md) · [双端验收](../parity.md) · [历史开发记录](../archive/README.md)
