<p align="center">
  <img src="https://github.com/wuzhichen/VoiceButton/raw/3e51b8f629d085cedffa81ce9bf763fb2471c77e/shared/design/VoiceButton.svg" width="104" height="104" alt="VoiceButton 鼠标与声波图标">
</p>
<h1 align="center">VoiceButton</h1>
<p align="center"><strong>让普通鼠标也有语音键。</strong></p>
<p align="center">通用鼠标语音输入控制器 · macOS / Windows</p>

VoiceButton 是一款辅助工具，把输入法或听写软件的「按住说话」快捷键绑定到鼠标中键或侧键。按住说话，松开结束，手不用移回键盘。

**听写时，VoiceButton 负责触发和释放快捷键，语音识别和转写由你使用的输入法或听写软件完成。**

## 下载与设置

| 平台 | 安装包 | 首次设置 |
| :--- | :--- | :--- |
| macOS 13+ · Apple 芯片 | [0.2.1 · ZIP](https://github.com/wuzhichen/VoiceButton/raw/3e51b8f629d085cedffa81ce9bf763fb2471c77e/releases/macos/0.2.1/VoiceButton-macOS-0.2.1-arm64.zip) | 开启辅助功能和输入监控，在菜单栏选择「语音工具与快捷键」，默认右 Option。[使用说明](https://github.com/wuzhichen/VoiceButton/blob/3e51b8f629d085cedffa81ce9bf763fb2471c77e/apps/macos/Usage.md) |
| Windows 10/11 · x64 | [1.0.0 · EXE](https://github.com/wuzhichen/VoiceButton/raw/main/releases/windows/1.0.0/VoiceButton.exe) | 在微信输入法里把「按住说话」设为右 Alt，右键托盘图标调整设置。[使用说明](apps/windows/README.md) |

Mac 版为本地签名，未经 Apple 公证。Windows 版需要 .NET Framework 4.8 或更高版本，未经商业代码签名。

## 三种操作

- **长按**：默认按住 180 毫秒开始听写，松开结束，不补点击或回车。
- **短按**：保留原来的鼠标点击。
- **双击**：在同一可编辑文本框内触发一次 Enter。聊天软件可能直接发送消息，建议先在本地练习框测试，也可在菜单中关闭。

**隐私**：VoiceButton 不录音、不上传输入内容。转写由你选择的输入法或听写软件完成，是否联网取决于该工具。

## 双端开发

macOS 使用 Swift / AppKit，Windows 使用 C# / WinForms 和 Win32。两端以 [Mac 0.2.1 的图标](https://github.com/wuzhichen/VoiceButton/blob/3e51b8f629d085cedffa81ce9bf763fb2471c77e/shared/design/VoiceButton.svg)、[界面参数](https://github.com/wuzhichen/VoiceButton/blob/3e51b8f629d085cedffa81ce9bf763fb2471c77e/shared/design/tokens.json) 和 [交互规范](shared/behavior.json) 为准。Windows 1.0.0 仍保留原版界面。

- [Mac 源码与构建](https://github.com/wuzhichen/VoiceButton/blob/3e51b8f629d085cedffa81ce9bf763fb2471c77e/apps/macos/README.md) · [Mac 验证记录](https://github.com/wuzhichen/VoiceButton/blob/3e51b8f629d085cedffa81ce9bf763fb2471c77e/docs/macos/README.md) · [双端验收清单](https://github.com/wuzhichen/VoiceButton/blob/3e51b8f629d085cedffa81ce9bf763fb2471c77e/docs/parity.md)
- [Windows 构建](docs/windows/Development.md) · [Windows 实机记录](docs/windows/TestReport-1.0.0.md) · [Windows 适配分支](https://github.com/wuzhichen/VoiceButton/tree/win/mac-parity-021)
- [20 个共享手势场景](shared/tests/GestureVectors.json) · [协作约定](https://github.com/wuzhichen/VoiceButton/blob/3e51b8f629d085cedffa81ce9bf763fb2471c77e/AGENTS.md)

<details>
<summary>在仓库根目录构建与检查</summary>

Mac 版请先检出 [包含 macOS 0.2.1 的代码](https://github.com/wuzhichen/VoiceButton/tree/3e51b8f629d085cedffa81ce9bf763fb2471c77e)。

~~~sh
bash apps/macos/test.sh
~~~

Windows 使用 PowerShell：

~~~powershell
.\apps\windows\build.ps1 -Test -DesktopTest
.\apps\windows\build\VoiceButton.exe --diagnose
~~~

两端均可使用 Node.js 18+ 检查资源和版本包，无需安装依赖：

~~~sh
node tools/icons.mjs --check
node tools/check.mjs
~~~

每台机器独立克隆，分别构建和实测，不同步 .git 或构建目录。
</details>

## 许可协议

**免费使用，允许修改和再分发，禁止广告及捆绑推广。**

个人和企业均可免费使用 VoiceButton。修改版可以免费发布，但须保留版权声明、提供对应源代码并沿用本协议。不得对软件本身收费或加入广告。定制开发和技术支持可以收费，其他商业化用途需另行授权。

详见 [LICENSE](LICENSE)。
