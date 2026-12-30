# 可运行程序归档

| 版本 | macOS arm64 | Windows x64 |
| --- | --- | --- |
| [1.1.1](https://github.com/wuzhichen/VoiceButton/releases/tag/v1.1.1) | [ZIP 与校验值](macos/1.1.1/) | [EXE 与校验值](windows/1.1.1/) |
| [1.1.0](https://github.com/wuzhichen/VoiceButton/releases/tag/v1.1.0) | [ZIP 与校验值](macos/1.1.0/) | [EXE 与校验值](windows/1.1.0/) |
| 统一版本号之前 | [0.2.1](macos/0.2.1/) | [1.0.0](windows/1.0.0/) |

两端归档后运行 `node tools/check.mjs --release`，检查源码版本、发行包校验值和首页下载链接。发布前还需在各平台核验构建产物内部版本。

按平台 / 版本分开，源码与交付包在同一个仓库。只提交明确要交付的成品、SHA256SUMS 和使用说明，不提交整棵构建目录、运行日志或用户配置。版本目录不可覆写，重新打包要使用新版本或明确的修订号。Windows x64 1.0.0 保留实机验证通过的原始 EXE，不以新编译文件替换；它没有商业签名。Mac 用 ditto 封装 .app 成 ZIP，避免 Windows checkout 破坏权限和链接。

Windows 在对应的版本目录下运行 Get-FileHash .\VoiceButton.exe -Algorithm SHA256 后和 SHA256SUMS 比较。macOS 在对应目录执行 shasum -a 256 -c SHA256SUMS。每次发布记录来源、构建命令、平台/架构、签名和实测状态。若单文件接近 GitHub 的 100 MiB 上限，改用 GitHub Release 并在相应版本目录记录校验值和链接。
