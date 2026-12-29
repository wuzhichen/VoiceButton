# Windows 中键防回跳修复

> 下文保留该版本的历史实测结果。当前双击处理见[组字状态与双击复核](UnknownComposition.md)。

2026-12-30，开发版代码为 `2c91a2c`。回退基线为 `ae03b96`。保留原版本号及所有已发布文件。

## 触发条件

旧版运行时已开启中键保护，检测到 FastGestures 也会进入直通模式。原始输入驱动快捷键，应用仍可能收到中键按下和松开。模拟复现了物理按松、其他工具重放和仅收到原始输入三条路径。不能仅凭计数认定所有重放都来自同一个工具。

## 处理方式

- 开启保护且前台目标可接管时，先拦住中键按下和松开。手势工具仍能接收拖动。普通短按复核后恢复，长按不补点击、不补回车。保护持续到松手后 100 毫秒。焦点或设置改变时立即释放快捷键，已拦截的按下仍须配对处理松手。
- 同一次操作只启动一次。低层钩子和 Raw Input 可以先后到达，缺失的通道随后补报时不能启动第二次听写。已确认的另一只鼠标松开不结束当前听写，原鼠标松开、断开或失焦时释放。
- 利用[低层鼠标事件时间](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-msllhookstruct)和[消息入队时间](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getmessagetime)核对按住时长。送达时间仍用于事件排序和回车复核。两路到达相差较大时，只有明确仍在按住才按最早的时点启动。没有原始时间、缺失最早的按下或无法确认按住状态时，临界长按可能跳过听写。
- 组字查询只取长度。外部控件没有输入上下文或[查询返回负值](https://learn.microsoft.com/en-us/windows/win32/api/imm/nf-imm-immgetcompositionstringw)时，禁用双击回车，保留语音。外部工具的合成事件不得与已记录的短按拼成回车。原有权限、设备、焦点、选区和密码检查继续生效。

## 复测方法

在 Windows 本机将待测提交导出到独立目录，从目录根运行以下检查。

```powershell
node tools/icons.mjs --check
node tools/check.mjs --release
.\apps\windows\build.ps1 -Test -DesktopTest -Isolated
node tools/gesture-sweep.mjs
.\apps\windows\build\isolated\VoiceButton.Tests.exe .\build\GestureSweep.json .\build
```

程序位于 `apps/windows/build/isolated/VoiceButton.exe`。共享扩展场景包含基础场景，路由时序分组属于 Windows 专项检查。详细组合见[构建与测试](Development.md#中键回跳回归)。在可交互桌面分别运行同目录的 `VoiceButton.Lab.exe --auto` 和 `VoiceButton.Pipeline.exe --auto`，核对新生成的报告与退出码。测试不得向真实应用发送输入。

## 原机验收结果

Windows 11 专业工作站版 26H2，10.0.26300.10253，x64。独立源码导出使用 `2c91a2c29cd657668950f1e2684945a5d879515b`。

| 检查 | 结果 |
| --- | --- |
| 图标、共享约定、历史发布包和隔离构建 | 通过 |
| 共享手势、Windows 专项 | 基础 36/36，扩展 2341/2341，两轮专项各 210/210 |
| 专项中的鼠标路由 | 10 组 484/484，10 组 1331/1331 |
| 独立计数模拟 | 原有 29/29，按松交错 4840/4840，带原始事件时间的临界扫描 13310/13310 |
| 延迟注入与释放 | 40/40，35、55、120、250 毫秒的工具重放均未触发回车 |
| Lab 与 Pipeline | 早期版本未取得前台。最终版本两项均退出 0，Lab 7/7，Pipeline 点击 1/1、回车 2、听写 2/2、配对 14 |

独立模拟把系统输入和输出替换为计数，未向外部应用投递按键。带原始时间戳及按键状态时，200 毫秒长按在 35 和 36 毫秒延迟下均启动，170 毫秒短按不启动。另有两项对照脚本未满足脚本的全部预期。

- `Directed` 要求另一只鼠标的松手也结束当前听写。这一项与保持原设备听写的规则相反。后续原鼠标松手、断开或焦点变化时都立即释放。
- `ThresholdSweep` 删除原始时间，且部分情况还丢失最早的按下。12290/13310 符合预期，其余 1020 个临界长按未启动听写。没有错误启动、长按补点、重复点击、回车或卡键。保留这个降级限制，不能用延迟猜测用户已按够时长。

原位更新时，旧实例正常退出，退出码 0。单实例主程序与受测文件一致，版本 1.1.0.0，161280 字节，SHA-256 为 `897e08477e8e7eab5963c9c9b2c1d4ed891dd3ffacb0f02c553d7fda65aa5067`。FastGestures 仍在运行，`GestureInput=true`、`Protect=true`、`PassMode=false`。托盘、鼠标钩子、Raw Input 和焦点监听正常。设置、登录启动项和文件权限保持不变。更新前文件的独立备份、安装回执和验收结果均已校验。

尚未验证真实鼠标配合 FastGestures 时 T3 和 Sublime Text 的光标位置、实际输入法转写和其他驱动。后台运行状态和离线模拟不能代替这些实测。

## 回退

确认空闲后从托盘正常退出。恢复更新前完整备份的 EXE 到原安装位置，核对原文件哈希，重新启动并确认只有一个实例。无需重置配置、登录启动或手势工具。源码回退时保留用户已有更改。
