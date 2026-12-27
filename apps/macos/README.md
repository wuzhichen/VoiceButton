# macOS 接入目录

由 Mac 上的 T3 Code 从最新已验证工程导入源码、已有图标与构建脚本，保留原工程，不复制 .git、缓存、用户数据和签名材料。不要用旧交接包覆盖新版，不从 Windows 生成 Mac 资源。

~~~sh
git clone https://github.com/wuzhichen/VoiceButton.git
cd VoiceButton
git switch -c mac/import-native
~~~

两台机器都打开仓库根目录，参见 [AGENTS.md](../../AGENTS.md)。源码放在本目录，已构建的 .app 在 Mac 上用 ditto 打成 ZIP，和 SHA256SUMS 一起放入 releases/macos/<版本>/，测试记录放 docs/macos/。先按 [双端验收](../../docs/parity.md) 对照现有实现，保留各自的原始资产。单独提交 mac/import-native 分支并推送，在 GitHub 合并，不覆盖 Windows 版本。
