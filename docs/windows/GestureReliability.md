# Windows 手势与听写优化验收

2026-12-30 在 Windows 11 专业工作站版 26H2（10.0.26300.10253，x64）做隔离验收。使用 .NET Framework 4.8.10008、PowerShell 7.6.11、Node.js 24.24.0。以 `55db75a` 为开发基线，保留原来的直通模式、诊断、按键映射、扫描码和文件区域听写。

## 改动范围

- 对可接管目标，活跃时按 160 ms、空闲时按 220 ms 规划下一轮焦点检查。调度时扣除本轮耗时并预留下一轮查询时间。已排除目标空闲时仍可等待 800 ms，暂停且没有练习框时等待唤醒。窗口、布局、修订号与 300 ms 有效期继续生效，过期时放行，发送前独立复核。
- UI Automation 每轮批量获取七项元数据，仍单独检查只读和选区状态。鼠标回调不等待跨进程查询。按下等待 Raw Input 配对时，移动、其他操作和组字事件按原顺序处理。已开始的长按松开时直接走释放路径。
- 已确认设备身份时，拔出另一只鼠标不会撤销正在使用的手势。原设备断开或无法区分待配对的按松事件时，仍按中断处理。焦点检查过程中到达的新请求合并到下一轮。
- 空闲时跳过无手势的指针读取，稳定听写时跳过手势快照复查。桌面、焦点和输入源保护仍在运行。定期主题和手势软件检查避开待处理动作。设置页只在录制或试说时运行计时器。
- 临时听写按松开后 850 ms 与末次编辑后 650 ms 的较晚时间检查。保留组字复核、8 秒超时、失焦恢复和剪贴板冲突时手动复制。

## 初次隔离验收

首轮提交为 `75e5ad7ad19ac3963e27cc4b6e3469d6e517b566`。其后 `704e388` 统一了设备断开判断并合并焦点检查唤醒。

在独立目录解压 `git archive` 的受测提交后运行，所有命令首次退出码均为 0。未启动正式程序或 Observer，未结束已有实例，原工作区与桌面测试前后的剪贴板序列号未变。

| 命令 | 结果 |
| --- | --- |
| `node tools/icons.mjs --check` | 四项通过 |
| `node tools/check.mjs --release` | 共享约定、双端静态检查和历史发布包校验通过 |
| `.\apps\windows\build.ps1 -Test -DesktopTest -Isolated` | Vectors 36/36，extra 114 passed，failures 0 |
| `.\apps\windows\build.ps1 -Observer -Isolated` | 编译成功，单独编译时有 6 条 CS0649，来自 Diagnostics.cs 中未写入的统计字段 |
| `VoiceButton.Lab.exe --auto` | 离线控件 7/7 |
| `VoiceButton.Pipeline.exe --auto` | `PASS click=1/1 Enter=2 holds=2/2 paired=14 E0 38=1/1 / 可编辑焦点` |

最后两条在 `apps\windows\build\isolated\` 依次执行，分别核对退出码和同名 `.exe.txt`。主程序 `VoiceButton.exe` 为 153600 字节，本次构建 SHA-256 为 `e347e991cb9b64ecc63933d9490abb4c1ecda224cd26c42f3a8aa1b8596154cd`。没有更新发布目录。

## 整合提交的扩展复测

在上述隔离构建完成后，从导出的项目根执行以下命令。扩展结果保存在 `build\results.txt`，不覆盖 `apps\windows\build\isolated\results.txt` 中的基础用例结果。

```powershell
node tools/gesture-sweep.mjs
.\apps\windows\build\isolated\VoiceButton.Tests.exe .\build\GestureSweep.json .\build
```

第二轮使用整合提交 `ae03b960dea1dae36fa85280a6df16d728675891` 的全新源码导出。重新执行首轮 6 条命令和上述 2 条命令，均首次退出 0。共享基础场景 36/36，扩展场景 2341/2341（包含基础场景），两次均通过 120 项专项检查，失败 0。扩展报告与输入逐项比对，用例 ID 无遗漏或重复，按松和回车计数符合预期。新增 6 项涵盖设备断开和未知设备保护。

Lab 7/7。Pipeline 输出 `PASS click=1/1 Enter=2 holds=2/2 paired=14 E0 38=1/1 / 可编辑焦点`。Observer 单独编译仍有同样的 6 条 CS0649 警告。原工作区和桌面测试前后的剪贴板序列号未变。

本轮 `apps\windows\build\isolated\VoiceButton.exe` 为 154112 字节，SHA-256 为 `4da69ee9e251366aefba6a435212bf2978861b33176e8c23e60455a2c0254cf4`。两端生成的 `build/GestureSweep.json` 均为 276777 字节，SHA-256 为 `03f35d21911a64b342766e39f8682fba9470c46a373f6976a27ae8335477bc64`。

## 范围与回退

专项检查以 0、20、80、120 ms 四种固定查询耗时逐毫秒验证 800 个首按时点，并测试普通和直通模式下的同批移动、延迟配对与组字干扰。它们验证调度和事件顺序，实际鼠标漏触率、慢控件、手势软件共存、真实输入法、末字与剪贴板竞争仍需在离线练习框实测。验证完退出测试进程即可保留原安装。源码回退基线为 `55db75a`。
