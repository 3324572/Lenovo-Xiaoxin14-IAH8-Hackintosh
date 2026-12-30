# config.plist 与配置说明

## 1. 当前仓库 `config.plist` 的性质

以 OpenCore 1.0.8 官方 `Docs/Sample.plist` 为底生成，清除了示例警告键与示例 ACPI/Patch 条目，填入本机型所需的 Kexts、ACPI、Drivers、NVRAM、DeviceProperties、PlatformInfo 与 Picker 设置。

- **隐私占位符**：`PlatformInfo/Generic` 中 `MLB="REPLACE_YOUR_MLB"`、`SystemSerialNumber="REPLACE_YOUR_SN"`、`SystemUUID="00000000-0000-0000-0000-000000000001"`、`ROM` 为 `02:00:00:00:00:01`（本地管理单播字节），无真实三码。
- **完整刷写前必做**：请用管理器的“本地生成新序列号”或在 macOS 上用 `GenSMBIOS` 生成 `MacBookPro16,2` 对应的合法序列号（建议先在官网序列号查询页确认为“已失效/未购买日期”的空号，降低 iServices 冲突风险），切勿直接拿占位符使用 iCloud。

## 2. 为什么管理器默认只换 `WhateverXe.kext`？

因为你在笔记本上已经有一份验证通过的 EFI 配置（含真机生成的 SMBIOS、可能不同的 Quirks 或 ACPI 细节）。默认驱动模式：

1. 校验目标确实是 OpenCore 目录（含 `OpenCore.efi` 与 `config.plist`）。
2. 校验 `Kernel/Add` 中存在已启用的 `WhateverXe.kext`，且没有任何已启用的 `WhateverGreen.kext` / `NootedGreen.kext`。
3. **写前完整复制 `OC` 目录到备份根目录**并逐文件校验 SHA-256 写入 `manifest.json`（注意 `manifest.json` 放在备份目录根部，不放进 `OC/` 内部，保证恢复后 `OC` 目录不多出任何文件）。
4. 用临时目录在 `Kexts/` 同卷内构建新驱动，原子式改名替换 `WhateverXe.kext`，任何一步失败自动把旧目录改回原名。
5. 写后重新读取 `Contents/MacOS/WhateverXe` 的 SHA-256 与源二进制比对。

## 3. 关键参数来源依据

| 参数 | 值 / 规则 | 官方依据 |
|---|---|---|
| `boot-args` | `-igfxdvmt -no_compat_check -vi2c-force-polling -lilubetaall -amfipassbeta -allow3d -disablegfxfirmware` | WhateverXe README 必要参数 `-allow3d -disablegfxfirmware`；60MB DVMT 机型 `-igfxdvmt`；AMFIAnchor/Tahoe `-lilubetaall -amfipassbeta` |
| `DeviceProperties` `PciRoot(0x0)/Pci(0x2,0x0)` | `framebuffer-patch-enable=01000000`、`framebuffer-stolenmem=0000C003` | WhateverXe README 固定 DVMT 补丁（`0x03C00000` = 60MB stolen memory） |
| `SecureBootModel` | `Disabled` | `AirPort_RTW89` 官方 README 强制要求 |
| `Vault` | `Optional` | OpenCore 默认 Sample 为 `Secure` 会导致未签名 vault 拒绝启动 |
| `AMFIAnchor` 顺序 | `Lilu` → `AMFIAnchor` → `AMFIAnchorInjector`（codeless）→ `AMFIPass` | AMFIAnchor README；`AMFIAnchor` 与 Injector `MinKernel=20.0.0`、`MaxKernel=25.99.99` |
| `AirPort_RTW89` 顺序 | `IOSkywalkFamily` → `IO80211FamilyLegacy` → `AMFIPass` → `AirPort_RTW89` → `AirPortRTW89Front.kext`（显式路径） | `AirPort_RTW89` 官方 README 指定相对顺序与显式插件 BundlePath 条目；`Kernel/Block` `IOSkywalkFamily` Exclude |
| Wi-Fi `MinKernel` | 四个 Wi-Fi 相关 kext 设 `23.0.0` | README 建议 Sonoma（23）及以上统一 23.0.0 |
| OpenCanopy 资源 | `PickerVariant=Default` 对应 `Resources/Image/Acidanthera/GoldenGate/`；`Apple.icns` 与 `ExtApple.icns` 为**透明底纯白苹果**（仅 `ic07`+`ic13` 两块 PNG，无底板无阴影）；`Background.icns` 为原创日落湖面背景（`ic07` 与 `ic13` 同图 960×600 PNG） | 已对照 OpenCore 1.0.8 `Platform/OpenCanopy/GuiApp.c` 与 `Images.c` 源码核实加载路径与 PNG 块解析规则（Scale 1 读 `ic07`、Scale 2 读 `ic13`） |

## 4. ACPI 来源

| 文件名 | 来源与处理 | 默认状态 |
|---|---|---|
| `SSDT-EC.aml` | Dortania `SSDT-EC-LAPTOP.dsl` 编译（带 `CondRefOf` 防重复定义保护、生成 `ACID0001` 设备） | 启用 |
| `SSDT-PLUG-ALT.aml` | Dortania `SSDT-PLUG-DRTNIA.dsl` 编译（因本环境 iasl 版本与 OC `SSDT-PLUG-ALT.dsl` 的 `_SB_` 作用域重复定义冲突，改用 Dortania 模板，0 错误） | 启用 |
| `SSDT-MCHC.aml` / `SSDT-SBUS.aml` | 从 OC 官方 `SSDT-SBUS-MCHC.dsl` 拆分分别编译 | 启用 |
| `SSDT-ALS0.aml` / `SSDT-PNLF.aml` | Dortania 笔记本亮度/ALS 模板编译 | 启用 |
| `SSDT-USBX.aml` / `SSDT-XOSI.aml` | Dortania 官方仓库预编译 `.aml` | 启用 |
| `SSDT-RTCAWAC.aml` / `SSDT-USB-Reset.aml` | 强依赖真机 DSDT（`STAS` / `RHUB` 等名称）与 `ACPI/Patch` 配套重命名，未盲写；放校验和合法的占位表 | **禁用（`Enabled=False`）** |

所有对应 `.dsl` 源码与占位 `.placeholder.dsl` 存于 `Docs/acpi-sources/`。若启用 `SSDT-RTCAWAC` / `SSDT-USB-Reset`，请先使用 SSDTTime 对真机 DSDT 生成并同时写入官方推荐的 `ACPI/Patch` 重命名规则。
