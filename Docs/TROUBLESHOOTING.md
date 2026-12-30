# 排错、回滚与恢复指南

## 1. 改完驱动后黑屏或进度条卡死，怎么恢复？

### 方案 A：你仍能进入 Windows（最常见情况）

1. 打开 `WEXGuard-Manager.exe`（管理员运行）。
2. 在目标路径输入之前用过的盘符（如 `S:\EFI\OC`），或点“自动查找/挂载 EFI 分区”。
3. **首选**：点下方“一键回退官方原版 0.9.0”（内嵌在程序里，不需要下载任何东西；会自动先备份当前 OC 再写入官方 `3f5af800…` 二进制）。官方版有开关机白条小瑕疵但 **Metal 加速能正常进桌面**，方便进系统排错。
4. **或者**在第 4 区备份列表选中出问题前最近的一次 `OC-年-月-日-时-分-秒` 备份，点“恢复选中的备份”。程序会先校验备份里每个文件的 SHA-256 与 `manifest.json` 完全一致，然后整目录恢复并再次复核。

### 方案 B：连 Windows 都进不去 / 不想在系统里操作，用 PE 或另一台电脑

1. 用任意 PE U 盘（微 PE / FirPE 等）或 Linux Live U 盘启动，找到 ESP 分区（FAT32 格式，卷标常为 `SYSTEM_DRV`）。
2. 备份（复制）整个 `EFI\OC` 目录到 U 盘根目录以防万一。
3. 把仓库 `Recovery/Official-WhateverXe-0.9.0-kext.zip` 解压出的 `WhateverXe.kext` **整个替换** `EFI\OC\Kexts\WhateverXe.kext`。
   - 如果你之前让管理器做过备份，也可以直接拿备份目录里的 `OC\Kexts\WhateverXe.kext` 覆盖回去。
4. 重启并在 OpenCore 菜单中按空格（或展开辅助项）选择 **Reset NVRAM** 一次再启动 macOS（`Misc/Boot/HideAuxiliary=False` 保证 Reset NVRAM 和 Recovery 项不会被隐藏）。

### 方案 C：在 macOS 恢复环境（Recovery）终端手动恢复

- 注意 Recovery 终端里**不要输入中文路径**。ESP 挂载盘符名常为 `EFI` 或 `SYSTEM_DRV`。
- 先用 `ls /Volumes` 确认卷名（带空格的卷名不要手敲错，先 `cd /Volumes/ESP卷名` 再操作），或先 `diskutil list` 找到 EFI 分区（如 `disk0s1`）执行 `diskutil mount disk0s1`（Recovery 下部分盘若提示需权限，可加 `sudo`）。
- 只替换驱动最安全：用 U 盘里备份的 `WhateverXe.kext` 拷回 `EFI/OC/Kexts/` 覆盖。

## 2. 常见现象对照

| 现象 | 可能原因 | 处理建议 |
|---|---|---|
| 进度条走到约 10–15%（`EXITBS:START`）完全不动 | 驱动格式错（`MH_EXECUTE` 未转 `MH_KEXT_BUNDLE` 或残留懒桩跳死地址），常见于自行用 Windows `ld64.lld` 直接编译未转换的驱动 | 立即回退到 `3f5af800…` 官方版或 `EE492344…` 真机验证版；确认驱动 `filetype` 为 `0x11`（`MH_KEXT_BUNDLE`） |
| 进入桌面 Metal 丢失（关于本机显示仅 7MB 显存 / 无 Metal 支持） | 错误地加了 `-yTileDisable` 或全局强制线性模式，或 `AppleIntelTGLCompat` 未加载/版本不对 | 移除 `-yTileDisable`，保留 `-allow3d -disablegfxfirmware` 与本补丁的局部保护；检查 `/Library/Extensions/AppleIntelTGLCompat.kext` 为官方 0.8.1 版并已更新内核缓存重启 |
| 桌面壁纸黑、不渲染，但开机动画正常 | 全平铺或全线性锁死导致 WindowServer Metal 合成异常 | 本补丁只在控制台 surf 阶段保护，进入桌面完全放行；若你测试的是其它强制参数版驱动，请先换回官方版或本补丁驱动并清 NVRAM |
| 开关机又有白色竖条 | 驱动被恢复成了官方未打补丁版（例如系统重装、管理器回退到了官方版） | 重新安装 `EE492344…` 真机验证驱动或本仓库补丁驱动 |
| 蓝牙打不开 | 蓝牙固件未匹配硬件 ID 或误启用了 `RealtekBluetoothInjector`（Tahoe 禁用） | 使用 `Nguyen12345tt/RealtekBluetoothFirmware` 1.0.3（本仓库已配），不要启用 `RealtekBluetoothInjector.kext` 与未确认的 `RealtekBTPatcher`（默认已禁用） |
| Wi-Fi 在 Tahoe `26.7.3` (`25G342`) 卡 `boot-uuid-media` | `AirPort_RTW89` 官方 README 提及的特定版本 Skywalk AVB / 以太网冲突 | 确认你**确实是** `26.7.3 (25G342)` 版本时，在 `config.plist` 中把预置的两条 `AppleSkywalkAVB` 与 `AppleEthernetRL` Block 项的 `Enabled` 改为 `true`（其它版本不要开） |
| 管理器提示“硬件强校验未通过” | 你不在 `83BF` 机型上运行，或虚拟机里运行（虚拟机 CPU 型号/主板料号不同会被拒绝，这是设计本意！） | 本管理器仅允许物理本机写入；在虚拟机里只可使用仓库的 `EFI` 文件自行研究，管理器会保护你的虚拟机 ESP 不被写入 |

## 3. 清除安装驱动后的缓存（可选但推荐）

在 macOS 替换 `/Library/Extensions` 下的 `AppleIntelTGLCompat.kext` 后需要重建内核缓存；而放在 OpenCore `Kexts/` 里的 `WhateverXe.kext` 由 OpenCore 每次开机直接注入，**不依赖** macOS `/Library/Extensions` 缓存，替换 EFI 内驱动后重启即生效。若遇到 Kext 缓存异常，可在 macOS 终端执行官方缓存重建：

```sh
sudo kmutil rebuild
sudo reboot
```
