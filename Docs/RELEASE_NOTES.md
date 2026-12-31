# v1.0.0 — 联想小新14 IAH8 (83BF) 线性保护版 EFI 与硬件锁管理器

首次整理发布，仅面向 **Lenovo XiaoXin 14 IAH8 (`83BF` / `LNVNB161216` / `i5-12450H` / UHD `8086:46A3`)**。

## 包含资产

- `Lenovo-Xiaoxin14-IAH8-EFI-v1.0.0.zip`：OpenCore 1.0.8 EFI（含脱敏 `config.plist` 模板、8 个启用的标准 SSDT + 2 个禁用占位 SSDT、OpenCanopy GoldenGate 透明底白苹果图标与日落壁纸）。**刷完整 EFI 前请自行替换序列号占位符**。
- `WEXGuard-Manager-Windows-v1.0.0.zip`：Windows 单文件管理器（自包含 .NET 8，管理员提权）。**推荐本机用户默认模式：自动识别并安装笔记本真机已验证驱动 `EE492344…` 或任意自选驱动，只换 `WhateverXe.kext`，写前自动完整备份 `OC`。**
- `WEXGuard-Manager-macOS-v1.0.0.zip`：macOS 本机 `.app` 管理器（原生 `osascript` 中文弹窗，首次右键→打开）。
- `Lenovo-Xiaoxin14-IAH8-Hackintosh-Source-v1.0.0.zip`：完整仓库源码（含补丁、构建与重定位转换脚本、测试、文档、第三方许可证原文）。
- `Recovery-Official-WhateverXe-0.9.0.zip`：官方原版 `0.9.0` 驱动独立回退包（二进制 SHA-256 `3f5af800…`）。
- `SHA256SUMS.txt`：以上全部压缩包的 SHA-256 校验清单。

## 重要诚实声明

- 云电脑交叉编译的补丁二进制（SHA-256 `2c2c65cd7578e5985af3c8d73329a806092c16d1b8cc0fd4eee9bd219455a282`）与笔记本真机验证成功的二进制（`EE492344…`）**不是同一个哈希**；前者已通过单元测试、两次独立构建字节级一致性与全量重定位模拟，但**尚未在真机对该确切哈希做启动实测**。
- Windows GUI 窗口与 macOS `.app` 弹窗界面因构建机为无 macOS 桌面的 Linux 云电脑，未在真实系统桌面上点击验收；两端核心安装/回退/硬件锁/序列号逻辑均已通过自动化测试（20/20 与 13/13 通过）。

## 许可证

原创代码与补丁采用 **MITNC-1.1**（`MIT + No Capture`，非非商业限制，属于 Source-Available 非 OSI 许可证）。第三方驱动与组件遵循其各自原始许可证（详见 `LICENSES/THIRD-PARTY.md` 与 `NOTICE.md`）。


## 新增：EFI 自动下载部署专用工具（`WEXGuard-EfiAutoDownloader.exe`）

- 单文件 Windows 程序（自包含 .NET 8，带管理员清单）：在 GitHub Release 页面直接下载 `WEXGuard-EfiAutoDownloader.exe` 后运行。
- 自动从本 Release 下载 `Lenovo-Xiaoxin14-IAH8-EFI-v1.0.0.zip` 和 `SHA256SUMS.txt`，核对 SHA-256 完全一致后才写入目标 EFI 分区（同时支持选择本地 zip 离线部署）。
- **主板型号指纹强锁（业务层硬锁）**：要求 LENOVO + 机型 `83BF` + 主板料号 `LNVNB161216`（必填，空值也拒绝）+ CPU `i5-12450H` + 核显 `8086:46A3`。**不锁主板唯一出厂序列号（SN）**，避免售后换同型号主板后无法使用。
- 部署前完整备份现有 `OC` 与 `BOOTx64.efi`，保留本机原有序列号（原序列号为占位符时才本地随机生成），写入后逐文件 SHA-256 复核，异常自动回滚。
- 支持 http 下载校验与 zip-slip 防护的端到端自动化测试（CoreTests 全部通过）；WinForms 窗口界面未在真实 Windows 桌面点击实测，请首次使用前确认 ESP 内已有可引导的 OpenCore。


### WEXGuard-EfiAutoDownloader.exe（五步向导版更新）

已改为五步流程，不再“下载完直接装”：
1. 第 1 步：主板与机型强校验（LENOVO + 83BF + 主板料号 LNVNB161216 + i5-12450H + 8086:46A3）。主板料号缺失也拒绝。不锁主板唯一出厂序列号。
2. 第 2 步：从 GitHub Release 只下载 EFI zip 到本机缓存目录并与 SHA256SUMS.txt 核对哈希，**不写任何分区**；也可选本地 zip。
3. 第 3 步：问用户要不要去掉菜单里的 OpenCore 版本号。勾选时写入 `Misc/Security/ExposeSensitiveData` 清除 `0x04` 位（6→2，其它位保留）；不勾不动。
4. 第 4 步：枚举所有 EFI 系统分区供用户自己选（不自动挑），弹窗确认后才写入 `EFI/OC`（默认不改 `EFI/BOOT/BOOTx64.efi` 固件引导）。写后先逐文件复核哈希，再做“黑苹果是否已装好”只读检测（是否存在 APFS/HFS+ 分区 + EFI/OC 是否就位）。**只有检测到黑苹果已装好，才询问是否收起辅助项**（`Misc/Boot/HideAuxiliary=true`）。若未通过，只提供“我已人工确认”的备用按钮，不主动改配置。
5. 第 5 步：汇总本次实际改动、备份路径与回滚方法。

验证状态：核心逻辑自动化测试 31/31 通过（Linux 上 .NET 8 测试工程）。EFI 下载器界面已改为 WPF（Windows 11 Fluent 风格，1000x680 DIP）；已在真机 Windows 验证启动无异常、硬件强校验通过、第 1 步到第 2 步按钮跳转，并对第 1-5 步全部页面做了像素渲染检查；写入 EFI 分区及后续写盘分支仍需用户本人选择确认后实测。
