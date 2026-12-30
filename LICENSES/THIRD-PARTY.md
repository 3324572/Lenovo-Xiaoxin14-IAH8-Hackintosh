# 第三方组件与许可证对照表（THIRD-PARTY）

> 本表按 2026-12-30 实际抓取并核对的上游 LICENSE / LICENSE.txt / 源码头 SPDX 与 `Info.plist` 编写。
> **第三方组件各自遵循其原始许可证；本仓库顶层 MITNC-1.1 许可证不覆盖、也不改变任何第三方组件的许可证。**

| 组件与版本 | Bundle Identifier | 上游项目 | 经核实的许可证类型 | 本仓库对应许可证文本 |
|---|---|---|---|---|
| WhateverXe 0.9.0（含本项目线性平面保护补丁） | org.b00t0x.WhateverXe | https://github.com/b00t0x/WhateverXe | BSD-3-Clause（主体代码）/ AppleIntelTGLCompat 源码头标注 BSD-2-Clause | `LICENSES/WhateverXe-BSD-3-Clause.txt`、`LICENSES/BSD-2-Clause.txt` |
| AppleIntelTGLCompat 0.8.1（`/Library/Extensions` 图形配套组件） | org.b00t0x.AppleIntelTGLCompat | https://github.com/b00t0x/WhateverXe/tree/main/AppleIntelTGLCompat（官方安装包来自 WhateverXe-Graphics v0.4.6） | 源码头 SPDX BSD-2-Clause；官方 pkg 内二进制遵循上游 THIRD_PARTY 声明 | `LICENSES/BSD-2-Clause.txt`、`LICENSES/WhateverXe-Graphics-THIRD_PARTY.md` |
| AMFIAnchor 0.1.2 / AMFIAnchorInjector 1.0.0 | org.b00t0x.AMFIAnchor / org.b00t0x.AMFIAnchorInjector | https://github.com/b00t0x/AMFIAnchor | BSD-3-Clause（另附 Lilu BSD-3-Clause、MacKernelSDK APSL-2.0） | `LICENSES/AMFIAnchor-BSD-3-Clause.txt`、`LICENSES/Lilu-BSD-3-Clause.txt` |
| Lilu 1.7.2 | as.vit9696.Lilu | https://github.com/acidanthera/Lilu | BSD-3-Clause | `LICENSES/Lilu-BSD-3-Clause.txt` |
| OpenCore 1.0.8 / OpenCanopy / apfs_aligned.efi / OcBinaryData GoldenGate 主题 | acidanthera.oc.* | https://github.com/acidanthera/OpenCorePkg / https://github.com/acidanthera/OcBinaryData | BSD-3-Clause | `LICENSES/OpenCore-BSD-3-Clause.txt` |
| OpenHfsPlus.efi | — | Acidanthera OpenCore 构建 / 社区预编译 | BSD-3-Clause（OpenCore 系构建，APFS/HFS 驱动见上游说明） | `LICENSES/OpenCore-BSD-3-Clause.txt` |
| VirtualSMC / SMCBatteryManager / SMCProcessor / SMCSuperIO 1.3.8 | as.vit9696.VirtualSMC 等 | https://github.com/acidanthera/VirtualSMC | BSD-3-Clause（VirtualSMC 核心与各传感器插件遵循上游 LICENSE） | `LICENSES/VirtualSMC-BSD-3-Clause.txt` |
| AppleALC 1.9.8 | as.vit9696.AppleALC | https://github.com/acidanthera/AppleALC | BSD-3-Clause | `LICENSES/AppleALC-BSD-3-Clause.txt` |
| RestrictEvents 1.1.6 | as.vit9696.RestrictEvents | https://github.com/acidanthera/RestrictEvents | BSD-3-Clause | `LICENSES/RestrictEvents-BSD-3-Clause.txt` |
| BrightnessKeys 1.0.3 | as.acidanthera.BrightnessKeys | https://github.com/acidanthera/BrightnessKeys | BSD-3-Clause | `LICENSES/BrightnessKeys-BSD-3-Clause.txt` |
| NVMeFix 1.1.3 | org.acidanthera.NVMeFix | https://github.com/acidanthera/NVMeFix | 主体 BSD-3-Clause；上游 `LICENSE.txt` 附带 Linux GPL-2.0 WITH Linux-syscall-note 通知文本 | `LICENSES/NVMeFix-LICENSE.txt` |
| VoodooPS2Controller 2.3.7 | as.acidanthera.voodoo.driver.PS2Controller | https://github.com/acidanthera/VoodooPS2 | APSL-2.0（上游 LICENSE 原文） | `LICENSES/VoodooPS2Controller-APSL-2.0.txt` |
| BlueToolFixup 2.7.2 | as.acidanthera.BlueToolFixup | https://github.com/acidanthera/BrcmPatchRAM | GPL-2.0（上游 LICENSE 原文） | `LICENSES/BlueToolFixup-GPL-2.0.txt` |
| VoodooI2C 2.9.1 / VoodooI2CHID 1.0 | com.alexandred.VoodooI2C / com.alexandred.VoodooI2CHID | https://github.com/VoodooI2C/VoodooI2C | GPL-3.0（上游 `LICENSE.txt` 原文） | `LICENSES/VoodooI2C-GPL-3.0.txt` |
| AMFIPass 1.4.1（com.dhinakg.AMFIPass） | com.dhinakg.AMFIPass | https://github.com/dortania/OpenCore-Legacy-Patcher（Dhinak G 等作者） | BSD-3-Clause（上游 `LICENSE.txt` 原文） | `LICENSES/AMFIPass-BSD-3-Clause.txt` |
| AirPort_RTW89 0.8.5 | com.rtw89.driver | https://github.com/FranciumOS-org/AirPort_RTW89 | GPL-2.0 系列（上游 LICENSE 含 GPL-2.0 SPDX 说明） | `LICENSES/AirPort_RTW89-GPL-2.0.txt` |
| RealtekBluetoothFirmware 1.0.3 / RealtekBTPatcher 1.0.3 | com.realtek.RealtekBluetoothFirmware / com.realtek.RealtekBTPatcher | https://github.com/Nguyen12345tt/RealtekBluetoothFirmware | GPL-3.0（上游 LICENSE 原文；原作者 thegwchr 账号已注销，本仓库改用活跃维护分支） | `LICENSES/RealtekBluetoothFirmware-GPL-3.0.txt` |
| ECEnabler 1.0.6 | com.1Revenger1.ECEnabler | https://github.com/averycblack/ECEnabler | **上游仓库未附显式 LICENSE 文件、源码头无许可证声明（NOASSERTION）**；仅原样分发其二进制，保留原作者全部权利 | 无上游 LICENSE 文本（见说明） |
| XHCI-unsupported 0.9.2（纯 Info.plist 注入器，无代码二进制） | org.rehabman.injector.XHCI.unsupported | https://github.com/RehabMan/OS-X-USB-Inject-All | GPL-2.0（上游 `License.md` 原文） | `LICENSES/XHCI-unsupported-GPL-2.0.txt` |
| RealtekCardReader 0.9.8 / RealtekCardReaderFriend 1.0.5 | science.firewolf.rtsx / science.firewolf.rtsf | https://github.com/0xFireWolf/RealtekCardReader | BSD-3-Clause（上游 LICENSE 原文） | `LICENSES/RealtekCardReader-BSD-3-Clause.txt`、`LICENSES/RealtekCardReaderFriend-BSD-3-Clause.txt` |
| IO80211FamilyLegacy.kext / IOSkywalkFamily.kext（旧无线协议栈兼容组件） | com.apple.iokit.IO80211FamilyLegacy / com.apple.iokit.IOSkywalkFamily | Apple Inc. macOS 系统二进制（经由 OCLP/legacy-wifi 社区方式用于非 Apple 硬件） | **Apple Inc. 专有软件版权（非开源许可证）**；需用户自行确保持有合法 macOS 许可 | 不适用（Apple 软件许可协议） |

## 关于许可证传播与“仅代码 vs 二进制”的特别说明

1. **GPL 系列组件（GPL-2.0 / GPL-3.0）**：`BlueToolFixup`（GPL-2.0）、`AirPort_RTW89`（GPL-2.0 文本）、`RealtekBluetoothFirmware` / `RealtekBTPatcher`（GPL-3.0）、`VoodooI2C` / `VoodooI2CHID`（GPL-3.0）以及纯 plist 的 `XHCI-unsupported`（随 GPL-2.0 仓库分发）均按各自 GPL 许可证提供。对应上游源码仓库链接见上表，本项目未修改这些组件的二进制（除 AirPort_RTW89 按官方 README 移除了未使用的内嵌插件目录——内核 `Kexts` 包内插件删除属于目录组合调整，原始 kext 二进制本身未改）。
2. **APSL-2.0 组件**：`VoodooPS2Controller` 上游 LICENSE 为 Apple Public Source License 2.0。
3. **Apple 专有系统 kext**：`IO80211FamilyLegacy.kext` 与 `IOSkywalkFamily.kext` 为 Apple 官方系统二进制，不受任何开源许可证覆盖。分发此类旧版系统框架用于在非 Apple 硬件上恢复 Wi-Fi 是 Hackintosh 社区（如 OpenCore Legacy Patcher）的通行做法，但不代表授予额外权利；请使用者自行遵守所在地法律与 Apple 软件许可条款。
4. **WhateverXe-Graphics 官方 pkg**：上游明确声明其 `LICENSE.txt`（BSD-2-Clause）只适用于打包脚本与 CI 工作流，pkg 内的 Apple/Intel 图形驱动衍生二进制遵循上游 `THIRD_PARTY.md`（原文已附于本目录）。因此本仓库只附带 `AppleIntelTGLCompat.kext` 与官方下载链接，不重新打包或冒称拥有图形负载权利。
5. **ECEnabler**：上游仓库（`averycblack/ECEnabler`）当前无 `LICENSE` 文件（README 与源码首行均无许可证声明）。我们如实标注为 NOASSERTION，不擅自替它标注 BSD 或 MIT。
6. **本项目原创代码与修改**：`Patches/` 中的线性平面保护逻辑、`Tests/`、`Scripts/`、`ManagerApp/`、`Tools/` 及文档均为本项目编写，采用顶层 `MITNC-1.1` 许可证（`LicenseRef-MITNC-1.1`）。上游 BSD 授权部分保留原版权声明。
