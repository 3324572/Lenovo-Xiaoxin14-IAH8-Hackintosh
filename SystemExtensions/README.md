# SystemExtensions — 装在 macOS 系统内的驱动组件

本目录下的 `AppleIntelTGLCompat.kext`（版本 **0.8.1**，Bundle ID `org.b00t0x.AppleIntelTGLCompat`）提取自官方图形包：

- 官方项目与安装包：https://github.com/b00t0x/WhateverXe-Graphics/releases/tag/v0.4.6
- 安装包文件名：`WhateverXe-Graphics-0.4.6.pkg`
- 官方 `SHA256SUMS` 公布的 SHA-256：`70d5045937c3d34dabf6c5b7faf001bec904f6c64b6c1d4d0d350bea62200933`

## 为什么不能放进 `EFI/OC/Kexts/`？

`AppleIntelTGLCompat` 需要进入 macOS 的内核扩展系统路径 `/Library/Extensions` 参与图形栈加载（官方包用 macOS 安装器写入 `/Library/Extensions` 并配置对应的代码签名信任链）。把它直接塞进 OpenCore 注入目录不符合官方安装设计。

## 推荐安装方式

在 macOS 内直接运行官方 `WhateverXe-Graphics-0.4.6.pkg`（下载后先执行 `shasum -a 256` 核对上面的哈希），或者把本目录中的 `AppleIntelTGLCompat.kext` 复制到 `/Library/Extensions/` 后执行 `sudo kmutil rebuild` 并重启。

> 版权说明：官方 `WhateverXe-Graphics` 仓库声明其打包脚本为 BSD-2-Clause，但 pkg 内的二进制负载遵循上游 `THIRD_PARTY.md`（Apple/Intel 图形衍生组件版权归原权利方所有）。本目录原样保留官方包内组件的 Info.plist 与签名结构，不修改其二进制。
