# Lenovo Xiaoxin 14 IAH8 (83BF) Hackintosh — 线性保护版 OpenCore EFI 与硬件锁集成管理器

[![release](https://img.shields.io/badge/release-v1.0.0-38B6FF?style=flat-square)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/tag/v1.0.0) [![stars](https://img.shields.io/github/stars/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh?style=flat-square&logo=github&label=stars)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh) [![license](https://img.shields.io/badge/license-MITNC--1.1-E05D44?style=flat-square)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/blob/main/LICENSE) [![platform](https://img.shields.io/badge/platform-Windows-38B6FF?style=flat-square)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/tag/v1.0.0) [![OpenCore](https://img.shields.io/badge/OpenCore-1.0.8-3B3B3B?style=flat-square&logo=apple&logoColor=white)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh)

仓库地址：https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh

Windows 一键 EFI 下载助手（只下载不写盘、五步确认）：https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/tag/v1.0.0


> ⚠️ **本仓库及配套集成应用仅支持联想小新 14 IAH8 这一款具体机型：**
> - 机型代号：**`83BF`**（联想 OEM `LENOVO`）
> - 主板料号：**`LNVNB161216`**
> - CPU：**Intel Core i5-12450H**（Alder Lake-H，12 代）
> - 核显：**Intel UHD Graphics 48EU，PCI ID `8086:46A3`**
>
> 集成管理器在**业务逻辑层硬编码执行硬件门禁**：即使绕过界面按钮直接调用安装接口，只要上述任一项不匹配就会抛出异常并拒绝写盘，且不会在磁盘上留下任何修改。其它 Intel Xe-LP 笔记本不要直接套用这里的 `config.plist`、ACPI 或硬件锁应用。

本项目做两件事：

1. **整理开源仓库**：给出可复现构建的 WhateverXe 线性平面保护补丁（消除开机/关机白竖条、竖直亮条、进度条 Logo 闪烁/白条，同时保持进入桌面后的 Metal 加速与正常壁纸渲染），连同 OpenCore 1.0.8 EFI、配置规则与测试脚本完整公开。
2. **提供硬件锁集成管理器**：
   - **Windows 管理端**：单文件离线 exe `WEXGuard-Manager.exe`（无需安装 .NET，内嵌管理员提权清单）。
   - **macOS 本机端**：双击运行的 `WEXGuardManager.app`（只用 macOS 自带 `python3` 标准库 + 原生 `osascript` 弹窗，无需 Xcode）。
   - 两端共同安全底线：**默认只替换 `WhateverXe.kext`、不碰本机 `config.plist` / 序列号 / ACPI / 其它 kext**；每次写盘前自动完整备份整个 `OC` 目录并生成逐文件 SHA-256 清单；写后复核 SHA-256；内嵌官方原版 `0.9.0` 驱动支持**断网一键回退**；SMBIOS 序列号仅在本地生成写入，**程序代码不包含任何联网上传接口**。

---

## 许可证：MITNC-1.1（请务必读懂这三点）

本项目原创部分采用 **[MITNC-1.1](https://github.com/the-shop/mitnc)**（`MIT + No Capture License`，`SPDX-License-Identifier: LicenseRef-MITNC-1.1`），全文见根目录 [`LICENSE`](LICENSE) 与 [`LICENSES/MITNC-1.1.txt`](LICENSES/MITNC-1.1.txt)。

- **MITNC ≠ MIT-NC（非商业）**：这里的 `NC` 是 **No Capture（禁止抓取）**，即禁止满足许可证特定定义条件的 AI 公司抓取本作品用于模型训练/微调等。它不是 Non-Commercial，并不禁止商业使用。
- **MITNC-1.1 是 Source-Available（源码可见）许可证，不是 OSI 认证的开源许可证**。上传到 GitHub 后，右侧许可证栏会显示 `Other`，这是正常现象。
- **第三方组件不受 MITNC 约束**：WhateverXe、Lilu、OpenCore、VoodooI2C、AirPort_RTW89、Apple 系统 kext 等各遵循其原始许可证（BSD-3-Clause / BSD-2-Clause / GPL-2.0 / GPL-3.0 / APSL-2.0 / Apple 专有版权等）。我们逐一核对并附上了上游许可证原文，详见 [`LICENSES/THIRD-PARTY.md`](LICENSES/THIRD-PARTY.md) 与 [`NOTICE.md`](NOTICE.md)。

---

## 二、显卡补丁到底改了什么？（根因与修复机制）

### 2.1 为什么不能直接用官方 `0.9.0`，也不能用“无脑锁死线性模式”？

- 官方原版 WhateverXe `0.9.0` 在 Alder Lake（ADL）上进入桌面后 Metal 加速正常，但在**开机引导 / 登录切换 / 关机回切帧缓冲**阶段会出现中央白竖条、竖直亮条或短暂白条闪烁。
- 固件开机控制台帧缓冲（`PLANE_SURF` 指向的线性平面）在 XNU 图形驱动接管时被错误地按**平铺（tiled）地址**去写入，或者驱动初始化时把线性模式强改后又破坏了开机画面的内存映射，从而产生显示瑕疵。
- **错误修法 1（全局强锁线性、禁平铺）**：部分方案（如强制 `-yTileDisable` 或一直禁平铺）会导致进入桌面后 Metal 壁纸/窗口合成异常，甚至显卡加速丢失。用户明确不接受牺牲壁纸、加速或关机图标来换“无竖条”。
- **错误修法 2（未正确处理 `ld64.lld` 懒桩/重定位的改包）**：Windows 上直接用 `ld64.lld` 链出的产物默认是 `MH_EXECUTE` 而非 `MH_KEXT_BUNDLE`，转换时若未清理 `__la_symbol_ptr` 懒绑定槽位的自引用重定位并正确处理 dyld bind 链（含 **64 位补码负偏移**），一进内核跳转到外部符号就会直接跳死地址，卡在 `EXITBS:START`（进度条停在 10–15%）。本项目绝不打包任何这类卡死版二进制。

### 2.2 本项目的线性保护（Linear Plane Guard）

新增头文件 [`Patches/kern_wex_linear_guard.hpp`](Patches/kern_wex_linear_guard.hpp)，对 [`Patches/linear_plane_guard_kern_xe.patch`](Patches/linear_plane_guard_kern_xe.patch) 所述 `kern_xe.cpp` 仅做 4 处插入：

1. **纯 MMIO 捕获开机线性平面**：在内核图形接管前读取 Intel 显示寄存器，仅当 `PLANE_CTL` 的 bit31 已启用且 bits `12:10` 指示为线性平铺模式时，才记录开机固件使用的线性 `PLANE_SURF` 地址。
2. **只在危险瞬间清掉错误的线性位**：仅当平面处于启用状态、准备写入的 `PLANE_SURF` 是非线性平铺值、且**当前 MMIO 中的 `PLANE_SURF` 仍等于捕获的开机控制台 surf 地址**时，才对该次写入执行 `value & ~0x7000`（清掉非线性平铺选择位）。
3. **进入桌面后 100% 放行**：当 macOS 建立自己的桌面 tiled surface（当前 `PLANE_SURF` 不再是控制台 surf）后完全不再干预，所以 **Metal 性能与壁纸合成完全不受影响**。
4. **关机回切保护**：关机切回控制台 surf 时保护逻辑重新生效，避免关机回切出现白条。

### 2.3 三个驱动版本，别下错了

仓库和 Release 里现在公开了全部三个版本，谁都可以直接下载：

| 版本 | 二进制大小 | SHA-256 | 实测情况与下载位置 |
|---|---|---|---|
| **真机实测通过的补丁版（推荐）** | 1,822,115 B | `EE492344FFC836F64EC9A0380E3A2544BA61D38C9E0A98134F3BC0130DFD080D` | 在联想小新 14 IAH8 真机上实测通过：Metal 加速正常，无竖条、白竖条、绿杠，壁纸正常，不卡死。<br>下载：[Release 直接下载 zip](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/download/v1.0.0/WhateverXe-EE492344-Verified.zip)，或仓库目录 [`Prebuilt/WhateverXe-EE492344-verified.kext`](Prebuilt/WhateverXe-EE492344-verified.kext)。**默认 EFI 包里装的不是这一版**，想用这一版需手动替换。 |
| **同源重编译补丁版（EFI 默认自带）** | 1,820,756 B | `2C2C65CD7578E5985AF3C8D73329A806092C16D1B8CC0FD4EEE9BD219455A282` | 源码和补丁与上一版相同，在云电脑上重新编译（上游 commit `6a92835`）。两次干净构建字节一致，8,382 条重定位模拟、未定义符号比对（与官方版 396 对 396）和 7 组单元测试均通过。<br>文件位置：仓库与 EFI 包内的 `EFI/OC/Kexts/WhateverXe.kext/Contents/MacOS/WhateverXe`。<br>**这个编译产物还没在真机上开机实测过**，管理器里会标注“待真机复测”。 |
| **官方原版 0.9.0（回退用）** | 1,865,936 B | `3F5AF800B8DAB5B435E56DA0BFDCE9F4DCF39CC117DDB330107904F715948989` | WhateverXe 官方原版。Metal 正常，但开机/关机可能出现白条。<br>下载：Release 里的 `Recovery-Official-WhateverXe-0.9.0.zip`，或仓库 `Recovery/Official-WhateverXe-0.9.0-kext.zip`，两个管理器里也内置了离线回退。 |

另外，开发早期曾编译出三个会导致卡死的坏版本，哈希前缀 `5795FC13…`、`B573942E…`、`12F4F605…` 已写进 `Tools/verify_repo.py` 的拦截名单，自检时会直接拦住，不会打进包里。

---

## 三、怎么换成真机实测通过的驱动？

不想手动替换的话，下载 Release 里的 Windows 版驱动管理工具（`WEXGuard-Manager-Windows-v1.0.0.zip`），在工具里选中 `EE492344…` 这个版本的驱动文件再执行。它会先完整备份现有的 `OC` 文件夹，只替换 `WhateverXe.kext`，不动你的 `config.plist`、序列号和 ACPI。

手动替换也很简单：

1. 挂载你的 EFI 分区（可用 Explorer++ 或 `mountvol`），找到 `EFI\OC\Kexts\WhateverXe.kext\Contents\MacOS\WhateverXe`。
2. 先备份原来的 `WhateverXe` 文件，再把它替换成上面下载包里 `WhateverXe.kext\Contents\MacOS\WhateverXe` 里的同名文件。
3. 其他 `Info.plist`、`config.plist` 都不用动。如果之后遇到显示问题，把备份换回去即可，或者换官方 0.9.0 回退包。

仓库根目录的 `EFI/OC/config.plist` 是一份脱敏后的通用模板，序列号是占位符，两个依赖 DSDT 改名的 SSDT 默认禁用。直接用完整 EFI 前，请先在 ProperTree 或 OpenCore Auxiliary Tools 里填入你自己的序列号。

---

## 四、仓库目录说明

```text
EFI/OC/                         OpenCore 1.0.8 引导、驱动、ACPI、主题资源、脱敏 config.plist
SystemExtensions/
  AppleIntelTGLCompat.kext      官方 0.4.6 包提取的 0.8.1 版（装到 macOS /Library/Extensions，不放 EFI！）
Recovery/
  Official-WhateverXe-0.9.0-kext.zip  官方原版 0.9.0 回退包（放在 EFI/ 外避免 OC 重复扫到）
Prebuilt/
  EE492344-verified/           笔记本实测通过的 WhateverXe 驱动完整 kext
  WhateverXe-EE492344-Verified.zip  同一驱动的直接下载压缩包
Patches/
  linear_plane_guard_kern_xe.patch    可直接 git apply 的补丁（已验证补丁后与编译源字节一致）
  kern_wex_linear_guard.hpp           线性保护头文件
  kern_xe.cpp.patched-reference       打补丁后的完整参考文件
Scripts/                        驱动交叉编译、dyld 转换、重定位模拟验证、仓库审计脚本
Tests/test_guard.cpp            保护逻辑的 C++ 单元测试（7 组场景）
ManagerApp/                     集成管理器源码与预构建产物（Windows WinForms + macOS .app）
Tools/                          真机同步、发布打包、一键推 GitHub 脚本
Docs/                           验证报告、配置说明、排错与恢复指南、测试与审计 JSON
LICENSES/                       第三方许可证原文与逐项对照表 THIRD-PARTY.md
NOTICE.md                       上游致谢、商标与版权归属
```

---

## 五、驱动与配置要点（都经过官方 README 核对）

- **显卡**：不放 `WhateverGreen` / `NootedGreen`（与 WhateverXe 冲突，管理器检测到目标已启用 WEG 会拒绝写入）；`boot-args` 包含 `-allow3d -disablegfxfirmware`；针对固定 60MB DVMT 的机型加 `-igfxdvmt` 并配合 `DeviceProperties` 中 `PciRoot(0x0)/Pci(0x2,0x0)` 的 `framebuffer-patch-enable=01000000` 与 `framebuffer-stolenmem=0000C003`。Alder Lake 自动使用平铺模式，**不要**加 `-yTileDisable` 或设 `AAPL,GfxYTile`。AMFI 保持开启（`csr-active-config=00000000`）。
- **AMFI / Tahoe 信任链顺序**：`Lilu` → `AMFIAnchor` → `AMFIAnchorInjector`（codeless，`ExecutablePath=""`），并开启 `AMFIPass`（配合 `-amfipassbeta`）。
- **Wi-Fi（`AirPort_RTW89` 0.8.5）**：`SecureBootModel=Disabled`；`Kernel/Add` 相对顺序为 `Lilu` → `IOSkywalkFamily` → `IO80211FamilyLegacy`（已按官方说明删除其内部博通插件 `AirPortBrcmNIC`）→ `AMFIPass` → `AirPort_RTW89` → 显式插件条目 `AirPort_RTW89.kext/Contents/PlugIns/AirPortRTW89Front.kext`（已按官方说明移除 `OwlyAirLinkBridge` 插件）；`Kernel/Block` 添加 `com.apple.iokit.IOSkywalkFamily`（`Strategy=Exclude`、`MinKernel=23.0.0`）。
  - 官方 README 提到的 **Tahoe `26.7.3`（`25G342`）卡 `boot-uuid-media`** 附加 Block 规则（`com.apple.driver.AppleSkywalkAVB` 和 `com.apple.driver.AppleEthernetRL`）已作为 **`Enabled=False` 的预置备选**写入 `config.plist`：只有当你确实遇到对应版本卡 `boot-uuid-media` 时才手动改为 `true`，其它版本不要开启。
- **蓝牙**：原作者 `thegwchr` 的 GitHub 账号已整体注销（404），网上 1.0.0 旧包只匹配 `0BDA:C822` 一个 ID，已弃用；改用活跃维护的 [`Nguyen12345tt/RealtekBluetoothFirmware` `1.0.3`](https://github.com/Nguyen12345tt/RealtekBluetoothFirmware)（README 明确列出覆盖 RTL8852 系列含 `0BDA:385A` 等，GPL-3.0），配合 `BlueToolFixup`。`RealtekBluetoothInjector.kext` **仅限 macOS 11 及更早，Tahoe 绝不可启用**，故完全不放进 EFI；`RealtekBTPatcher.kext` 保留在 EFI 但默认 `Enabled=False`。
- **SMC**：`VirtualSMC` 不内嵌子插件，`SMCBatteryManager`、`SMCProcessor`、`SMCSuperIO` 作为三个顶层 kext 紧随 `VirtualSMC` 之后加载（并已在配置中保持此顺序）。
- **ACPI**：`SSDT-EC`、`SSDT-PLUG-ALT`、`SSDT-MCHC`、`SSDT-SBUS`、`SSDT-ALS0`、`SSDT-PNLF` 编译自模板并清理重复定义，`SSDT-USBX` 与 `SSDT-XOSI` 采用官方预编译版本，全部通过签名、长度与 `sum mod 256 == 0` 校验。`SSDT-RTCAWAC` 与 `SSDT-USB-Reset` 强依赖具体机器的 DSDT 名称与 `ACPI/Patch` 重命名配合，盲目启用有风险——仓库保留了文件名但用**禁用的空壳表**占位（`Enabled=False`），待同步真机文件后再开启。

### 诚实边界：关于仓库里的 `config.plist`

由于开发期间笔记本离线，仓库内 `EFI/OC/config.plist` 是基于官方 OpenCore 1.0.8 `Sample.plist` 重建的**脱敏模板**（序列号均为 `REPLACE_YOUR_*` 占位符），Booter/Kernel Quirks 采用通用安全模板，**不是从真机导出的逐字节配置**。
- **日常维护请用集成管理器（默认只换驱动，不动 config）**，这样不会覆盖你本机已经调好的配置和真序列号。
- 如果要刷完整 `EFI`（高级模式），请先填入你自己的三码/五码序列号，或先用 `Tools/Sync-From-Laptop.ps1` 从真机同步脱敏配置。

---

## 六、集成管理器使用说明

### Windows（推荐在 Windows 下管理 ESP）

1. 解压 `WEXGuard-Manager-Windows-v1.0.0.zip`，右键 **`WEXGuard-Manager.exe` → 以管理员身份运行**（程序本身已声明 `requireAdministrator`）。
2. 界面第 1 区会读取本机 WMI 硬件并显示门禁结果（绿色“通过”才允许写入；非 `83BF`/`LNVNB161216`/`i5-12450H`/`8086:46A3` 一律变红并拦截所有写操作）。
3. 第 2 区可自动查找已挂载的 EFI 盘符，或点“自动查找/挂载 EFI 分区”用系统自带 `diskpart` 给 EFI 分区分配临时盘符（用完后可点“卸载 EFI 盘符”安全移除）。
4. 第 3 区选择驱动来源（默认显示本机扫描到的驱动哈希标签，**优先选中带 ★ 的真机已验证版**）：
   - 安装本机已验证驱动（导入裸二进制自动封装成干净的 `WhateverXe.kext`）
   - 安装内置交叉编译补丁版（`2c2c65cd…`）
   - 回退官方原版 `0.9.0`（`3f5af800…`）
   - 自选 `WhateverXe.kext` 目录或任意驱动二进制文件
5. 点击执行前会弹出确认框，显示目标 OC 路径和自动备份目录（默认 `D:\桌面\OC-Backups`）。所有写入在后台线程执行，界面不会卡死。
6. 万一重启黑屏/异常：回 Windows 打开管理器 → 第 4 区选择最近的 `OC-备份` → “恢复选中的备份”；或直接用“回退官方原版 0.9.0”。详见 [`Docs/TROUBLESHOOTING.md`](Docs/TROUBLESHOOTING.md)。
7. “本地生成新序列号”按钮只在本机随机生成 MLB/SN/UUID/ROM 并写本机 `config.plist`（写前自动备份整个 `OC`），不发送任何网络请求。建议生成后用 `GenSMBIOS` 等工具自行核对序列号唯一性。

### macOS（`.app` 本机版）

1. 解压 `WEXGuard-Manager-macOS-v1.0.0.zip`。
2. 因为 `.app` 是本地构建未做 Apple 公证签名，首次打开请在 Finder 中**右键 `WEXGuardManager.app` → 打开 → 再点“打开”**（不要双击首次直接开导致 Gatekeeper 拦截）。
3. 菜单为中文原生列表弹窗，提供：查看当前驱动 SHA 与身份、自动 `diskutil` 定位并挂载 EFI、安装内置补丁版、导入外部驱动（可选中真机验证二进制）、一键回退官方原版、从备份恢复、本地生成序列号、打开官方 `WhateverXe-Graphics` 0.4.6 下载页（支持下载后自动核对官方 SHA-256 `70d5045937c3d34dabf6c5b7faf001bec904f6c64b6c1d4d0d350bea62200933` 再调起安装器）。
4. 需要写入 ESP 时，macOS 会弹出系统原生管理员密码框（`osascript` 的 `with administrator privileges`）。**提权子进程内部会再次读取真实 CPU 与 `ioreg` PCI ID 做硬件校验**，不是只在弹窗前检查一次。
5. `hw.model` 已被 spoof 为 `MacBookPro16,2`，所以本程序**不把 `hw.model` 当作识别依据**，只认 CPU Brand String（`i5-12450H`）和 `ioreg` 里 PCI `device-id`/`vendor-id` 的小端解析结果 `8086:46A3`。

---

## 七、从源码复现与验证

### 7.1 验证补丁可干净打入上游源码

```bash
# 在 WhateverXe 0.9.0 commit 6a928354b034fa6f43eafba795d0293a6d8ea37c 的干净源码根目录
git apply --check -p1 /path/to/repo/Patches/linear_plane_guard_kern_xe.patch
git apply -p1 /path/to/repo/Patches/linear_plane_guard_kern_xe.patch
cp /path/to/repo/Patches/kern_wex_linear_guard.hpp WhateverXe/kern_wex_linear_guard.hpp
```

### 7.2 交叉编译（Linux/macOS，LLVM 19.1.7）

依赖：LLVM 19.1.7（`clang++`、`ld64.lld`、`llvm-strip`）、`MacKernelSDK`、Lilu `1.7.2` 源码（取 `Headers`/`Library`）、`WhateverXe` 打补丁后的源码目录。

```bash
python3 Scripts/build_driver.py \
  --src /path/to/patched-WhateverXe \
  --sdk /path/to/MacKernelSDK \
  --lilu-src /path/to/Lilu \
  --llvm-bin /path/to/llvm19/bin \
  --out ./driver_build \
  --official-ref /path/to/official-0.9.0/WhateverXe.kext/Contents/MacOS/WhateverXe \
  --jobs 4
```

`Scripts/make_official_kext.py` 与 `Scripts/macho_common.py` 修复了跨平台链接转 kext 时的三个关键问题：
1. dyld bind 操作码常量按 xnu `<mach-o/dyld_info.h>` 精确对齐（`0x10`~`0xc0`），并区分 `bind_off`（`dyld+16`）与 `lazy_bind_off`（`dyld+32`）。
2. `ADD_ADDR_ULEB` 等指令的地址偏移增量按 **64 位补码有符号数**处理（`ld64.lld` 乱序绑定 `__got` 槽位时会往回跳负偏移），并对段内地址回绕做无符号掩码处理。
3. 过滤掉指向 `__la_symbol_ptr` 槽位自身的 100 个自引用重定位与 `dyld_stub_binder` 未定义符号，把所有外部调用/数据引用精确绑定到 `nlist` 符号表，并重写成 6-LC `MH_KEXT_BUNDLE`（`LC_UUID` 清零确保输出字节级可复现）。

验证器 `Scripts/verify_kext.py` 按 OpenCore `OcAppleKernelLib/Link.c` 的真实重定位规则模拟预链接全部重定位（检查写槽唯一、local 指针落在加载段内、external 跳转目标精确等于目标符号模拟地址、不残留写入 `__la_symbol_ptr`），并将未定义符号集与官方二进制逐一比对（要求 `0 缺失、0 多余`）。

### 7.3 运行全部自检

- 保护逻辑单元测试：编译运行 `Tests/test_guard.cpp`（7 组场景，输出 `WEXLinearGuard: all 7 unit scenarios PASSED`）。
- 仓库与隐私审计：`python3 Scripts/verify_repo.py`（检查驱动顺序、ACPI 校验和、禁用项状态、隐私序列号全仓库 0 泄漏、官方回退包哈希，输出 `Docs/verification/repo_audit.json`）。
- 管理器 Core 测试：`dotnet run --project ManagerApp/src/CoreTests`（20 项测试，覆盖硬件强锁绕过测试、官方回退真实哈希、备份恢复整目录一致性等）。
- macOS 后端测试：`python3 ManagerApp/macOS/tests/test_macos_logic.py`（13 项测试）。

完整验证记录（含哪些是真机验证、哪些只是编译/模拟验证）见 [`Docs/VERIFICATION.md`](Docs/VERIFICATION.md)。

---

## 八、GitHub 发布页与 Release

官方发布页：**https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/tag/v1.0.0**

下载器已内置上述发布页地址，进入第 2 步会自动下载 `Lenovo-Xiaoxin14-IAH8-EFI-v1.0.0.zip` 并按 `SHA256SUMS.txt` 核对哈希，不需要手动填写链接。

<details><summary>维护者重新打包发布命令（点击展开）</summary>


本仓库已在本地完成 `git init` 与首次提交（或按 `Tools/prepare-release.sh` 打包）。

1. **打包 Release 资产**：运行 `bash Tools/prepare-release.sh`（生成 `Release/` 下的四个 zip + 官方回退包 + `SHA256SUMS.txt`）。
2. **一键创建 GitHub 仓库并推送**：安装 [GitHub CLI (`gh`)](https://cli.github.com/)，运行：
   ```bash
   bash Tools/push_to_github.sh
   ```
   - 未登录时脚本会自动启动 `gh auth login` 设备码流程：终端显示一个 8 位临时 code，你打开 `https://github.com/login/device` 输入即可（只需一次，30 秒完成）。
   - 默认创建 **Public** 仓库 `Lenovo-Xiaoxin14-IAH8-Hackintosh`（可通过第一个参数改仓库名），推送主分支，并创建 `v1.0.0` Release 上传全部 zip 和 `SHA256SUMS.txt`。
</details>
   - 也可设置环境变量 `GH_TOKEN`（带 `repo` 权限的 Personal Access Token）供脚本非交互执行。

---

## 九、风险声明与回退承诺

- 修改 EFI / 内核扩展有风险。请务必在 Windows 或外置 U 盘有可用恢复手段（`diskpart` 挂载 ESP、`diskutil mount` 挂载 EFI、OpenCore `Reset NVRAM` 入口已保留可见）。
- 本项目明确保留了 `Recovery`（恢复分区）和 `Reset NVRAM` 辅助启动项可见（`Misc/Boot/HideAuxiliary=False`），方便黑屏时进恢复环境处理。
- 开源整理者不对任何第三方硬件（非 `83BF`）造成的启动失败负责。请在使用管理器前确认界面顶部的硬件门禁显示为绿色“通过”。
