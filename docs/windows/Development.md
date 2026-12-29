# Windows 1.1.0 · 构建与测试

使用 Windows 10/11 x64、.NET Framework 4.8+ 和 PowerShell。构建脚本调用系统编译器，无需下载 NuGet 包。在仓库根目录运行：

```powershell
.\apps\windows\build.ps1 -Test -DesktopTest -Isolated
```

`-Test` 运行共享手势场景和 Windows 专项检查。`-DesktopTest` 只编译 Lab 和 Pipeline，需在交互桌面依次运行它们做离线验收。见[开发版验证记录](GestureReliability.md)和 [1.1.0 发布记录](TestReport-1.1.0.md)。需要观察器时运行 `.\apps\windows\build.ps1 -Observer -Isolated`。

`-Isolated` 将输出放在 `apps\windows\build\isolated`。如果该目录已被运行中的程序占用，使用独立源码目录构建。不要强制结束现有实例。

## 本机诊断

正常退出旧实例后，从仓库根目录启动诊断：

```powershell
.\apps\windows\build\isolated\VoiceButton.exe --diagnose
```

只在本地离线练习框测试手势。按[验收模板](Acceptance.md)记录实测范围，交付时仅归档 [VoiceButton.exe 和校验值](../../releases/windows/1.1.0/)。

[使用说明](../../apps/windows/README.md) · [双端验收](../parity.md) · [历史开发记录](../archive/README.md)
