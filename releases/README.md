# 可运行程序归档

按平台 / 版本分开，源码与交付包在同一个仓库。只提交明确要交付的成品、SHA256SUMS 和使用说明，不提交整棵构建目录、运行日志或用户配置。版本目录不可覆写，重新打包要使用新版本或明确的修订号。Windows x64 1.0.0 保留实机验证通过的原始 EXE，不以新编译文件替换；它没有商业签名。Mac 用 ditto 封装 .app 成 ZIP，避免 Windows checkout 破坏权限和链接。

Windows 在 releases/windows/1.0.0 下运行 Get-FileHash .\VoiceButton.exe -Algorithm SHA256 后和 SHA256SUMS 比较。macOS 在对应目录执行 shasum -a 256 -c SHA256SUMS。每次发布记录来源、构建命令、平台/架构、签名和实测状态。若单文件接近 GitHub 的 100 MiB 上限，改用此私有库 Release 并在相应版本目录记录校验值和链接。
