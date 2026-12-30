# Windows 1.1.1 · 验证与回退

[Windows x64 构建记录](https://github.com/wuzhichen/VoiceButton/actions/runs/52740626139)使用 GitHub 托管的 Windows Server 2022 和系统 .NET Framework 编译器。源码基于 5667034，程序只调整了版本号。使用 [构建与测试命令](Development.md) 编译并运行 64 个基本场景，再运行完整的 5661 个场景和 541 项专项检查，均通过。Lab 和 Pipeline 依次在隔离桌面的本地控件中通过。

[首次测试](https://github.com/wuzhichen/VoiceButton/actions/runs/52739913898)时，托管环境以管理员身份运行，Lab 显示完整性级别 0x3000。程序拒绝向高权限的跨进程编辑框发送回车，Pipeline 等待超时。随后使用普通用户运行原有测试，未更改程序或测试的权限判断。

[首次普通用户测试](https://github.com/wuzhichen/VoiceButton/actions/runs/52740361872)的 Lab 通过 8/9。第一个多行框未及时确认焦点，具体原因未确定。单独记录启动轮后，接下来连续两轮 Lab 和 Pipeline 均通过。复测未修改测试程序或延长焦点判断时限。

[VoiceButton.exe](../../releases/windows/1.1.1/VoiceButton.exe) 未签名，产品版本为 1.1.1，程序集、文件和内嵌 amd64 清单版本均为 1.1.1.0。已核对[归档校验值](../../releases/windows/1.1.1/SHA256SUMS)与编译输出一致。

本轮未在 Windows 10/11 用户桌面实测物理鼠标、第三方手势驱动、输入法选词和真实听写。需要回退时，从托盘正常退出程序，再从[上一版归档](../../releases/windows/1.1.0/)恢复 1.1.0，保留本地配置。
