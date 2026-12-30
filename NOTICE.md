# NOTICE

本仓库（`Lenovo-Xiaoxin14-IAH8-Hackintosh`）是一个面向 **联想小新14 IAH8（机型代号 `83BF`、主板料号 `LNVNB161216`、CPU `i5-12450H`、核显 `8086:46A3`）** 的黑苹果引导与显卡补丁项目。

## 1. 许可证结构

- 本项目原创部分（补丁逻辑、脚本、集成管理应用、测试与文档）采用 **MIT + No Capture License（MITNC-1.1，`SPDX-License-Identifier: LicenseRef-MITNC-1.1`）**，全文见根目录 `LICENSE` 与 `LICENSES/MITNC-1.1.txt`。
  - 它属于 **Source-Available（源码可见）许可证，不是 OSI 认证的 Open Source 许可证**。GitHub 会自动将其识别为 `Other`。
  - 这里的 **No Capture（禁止抓取）** 指上游 MITNC 定义条件下针对特定 AI 公司抓取/训练行为的限制，**不是 Non-Commercial（非商业限制）**；具体以 `LICENSE` 英文原文为准。
- **所有第三方 kext、驱动、ACPI 模板与主题资源继续遵循其各自原始许可证。** 顶层 MITNC-1.1 绝不替代或覆盖第三方许可证；详细逐项对照与许可证原文位置见 `LICENSES/THIRD-PARTY.md` 与 `LICENSES/`。

## 2. 上游致谢

- **WhateverXe**（`https://github.com/b00t0x/WhateverXe`，上游原版 `0.9.0`，commit `6a928354b034fa6f43eafba795d0293a6d8ea37c`）：显卡内核驱动主体，本项目仅在其基础上增加 `kern_wex_linear_guard.hpp` 线性平面保护头文件与 4 处钩子调用（BSD-3-Clause，版权 `vit9696` 及上游作者；`AppleIntelTGLCompat` 源码头为 `SPDX-License-Identifier: BSD-2-Clause`）。
- **WhateverXe-Graphics**（`https://github.com/b00t0x/WhateverXe-Graphics`，`v0.4.6`）：官方图形组件包（`AppleIntelTGLCompat` 来自官方安装包；遵守上游 `THIRD_PARTY.md` 关于图形负载权利归属的说明）。
- **AMFIAnchor / AMFIAnchorInjector**（`https://github.com/b00t0x/AMFIAnchor`）：AMFI 信任锚兼容，BSD-3-Clause（`b00t0x`）。
- **Acidanthera 生态**：OpenCore 1.0.8、Lilu、AppleALC、VirtualSMC、RestrictEvents、BrightnessKeys、NVMeFix、VoodooPS2Controller（APSL-2.0）等，BSD-3-Clause / APSL-2.0。
- **OpenCore Legacy Patcher (Dortania)**：提供 `AMFIPass`（BSD-3-Clause，作者 Dhinak G 等）、ACPI 参考模板（`SSDT-EC-LAPTOP`、`SSDT-PLUG-DRTNIA`、`SSDT-ALS0`、`SSDT-PNLF`、`SSDT-USBX`、`SSDT-XOSI`）以及旧无线兼容思路；`IO80211FamilyLegacy` 与 `IOSkywalkFamily` 为 Apple 官方系统二进制，版权归 Apple Inc. 所有。
- **AirPort_RTW89**（`https://github.com/FranciumOS-org/AirPort_RTW89`）：Realtek RTW89 Wi-Fi 驱动（GPL-2.0）。
- **RealtekBluetoothFirmware**（原作者 `thegwchr` 账号已注销，本仓库使用活跃维护分支 `https://github.com/Nguyen12345tt/RealtekBluetoothFirmware` 1.0.3，GPL-3.0，覆盖 RTL8852BE 等硬件 ID）。
- **VoodooI2C / VoodooI2CHID**（`https://github.com/VoodooI2C/VoodooI2C`，GPL-3.0）：触控板 I2C 驱动。
- **RealtekCardReader / RealtekCardReaderFriend**（`https://github.com/0xFireWolf/RealtekCardReader`，BSD-3-Clause）：读卡器驱动。
- **BlueToolFixup**（`https://github.com/acidanthera/BrcmPatchRAM`，GPL-2.0）。
- **ECEnabler**（`https://github.com/averycblack/ECEnabler`）：EC 访问兼容。上游未声明显式许可证，本仓库保留原作者权利并如实标注。
- **RehabMan OS-X-USB-Inject-All**：`XHCI-unsupported.kext`（纯 Info.plist 注入器，GPL-2.0 仓库文本）。
- **White Apple 矢量路径**：来自 `simple-icons`（CC0-1.0 图标集合中 Apple 商标矢量路径）；Apple 标志本身为 Apple Inc. 注册商标，此处仅用于启动菜单图标展示，不代表 Apple 官方背书。

## 3. 商标与免责

Apple、macOS、Intel 分别是各自公司的注册商标或商标。本项目为个人硬件折腾记录与开源整理，与 Apple Inc.、联想集团无任何关联或背书。黑苹果运行 macOS 存在硬件兼容、系统更新失效、数据丢失等风险，使用者自行承担全部风险。
