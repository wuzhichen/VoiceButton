<p align="center">
  <img src="shared/design/VoiceButton.svg" width="104" height="104" alt="VoiceButton 鼠标与声波图标">
</p>
<h1 align="center">VoiceButton</h1>
<p align="center"><strong>让普通鼠标也有语音键。</strong></p>
<p align="center">macOS · Windows · 免费无广告</p>

把输入法或听写软件的「按住说话」快捷键绑定到鼠标中键或侧键。按住说话，松开结束。

## 下载

| 平台 | 下载 | 首次设置 |
| :--- | :--- | :--- |
| macOS 13+ · Apple 芯片 | [1.1.1 · ZIP](https://github.com/wuzhichen/VoiceButton/releases/download/v1.1.1/VoiceButton-macOS-1.1.1-arm64.zip) | 开启辅助功能和输入监控，默认右 Option。[使用说明](apps/macos/Usage.md) |
| Windows 10/11 · x64 | [1.1.1 · EXE](https://github.com/wuzhichen/VoiceButton/releases/download/v1.1.1/VoiceButton.exe) | 右键托盘图标打开设置，默认右 Alt。[使用说明](apps/windows/README.md) |

升级前请先退出旧版。Mac 版使用本地签名，未经 Apple 公证，升级后可能需要重新授权。Windows 版需要 .NET Framework 4.8+，未经商业代码签名。

[发行说明与 SHA-256 校验值](https://github.com/wuzhichen/VoiceButton/releases/tag/v1.1.1) · [历史版本](releases/)

## 使用

在「语音工具与快捷键」中，选择或录制与输入法一致的快捷键。可以让所有应用共用一个快捷键，也可以自动跟随输入法或固定使用某个语音工具。

| 鼠标操作 | 效果 |
| :--- | :--- |
| 长按 | 默认 180 毫秒后开始听写，松开停止，不补点击或回车 |
| 短按 | 保留原生点击 |
| 双击 | 在同一可编辑文本框内发送一次 Enter，可在菜单中关闭 |

> 双击可能直接发送消息，请先在本地练习框测试。检测到输入法正在组字时，VoiceButton 会拦截回车。应用不报告组字状态时，请自行确认文字和选词已完成再双击。程序仍须确认同一可写输入框、空选区和鼠标位置。详见[两端实测与限制](docs/parity.md)。

**隐私**：VoiceButton 不录音、不上传输入内容。语音识别、转写和联网由所选输入法或听写软件处理。

**许可**：个人和企业均可免费使用，禁止广告及捆绑推广。修改和再分发须遵守 [LICENSE](LICENSE)。

[开发文档](docs/README.md) · [双端验收](docs/parity.md)
