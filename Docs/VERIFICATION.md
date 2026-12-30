# 验证状态与证据（诚实口径：真机验证 vs 编译/模拟验证严格分开）

本文件区分 **已在真机确认**、**仅在构建机/云电脑验证通过但尚未真机启动测试**、**明确未做或环境受限无法验证** 三类结果。所有机器可读报告保存在 `Docs/verification/`。

## 1. 已在笔记本真机确认的结果

| 项目 | 结论 | 依据 |
|---|---|---|
| 真机成功驱动二进制 | `EE492344FFC836F64EC9A0380E3A2544BA61D38C9E0A98134F3BC0130DFD080D`（1,822,115 B） | 用户在本机启动确认：Metal 加速正常（此前截图显示 Metal 2 / 1920x1200 正常）、无白竖条/竖条、无绿杠、壁纸正常、不卡死 |
| 官方原版对比基准 | `3f5af800b8dab5b435e56da0bfdce9f4dcf39cc117ddb330107904f715948989`（1,865,936 B） | Metal 正常，但有开关机白条/竖条瑕疵 |
| 卡死根因定位 | Windows 版 `ld64.lld` 链出的非官方结构 + `__la_symbol_ptr` 懒桩残留导致外部函数跳转死地址，卡在 `EXITBS:START`（进度条 10–15%） | 早期卡死实拍照片与后续 `MH_KEXT_BUNDLE` 格式转换后真机成功对比 |

## 2. 云电脑已完成、但未在该真机启动验证的项目

| 项目 | 结果 | 可复核证据文件 |
|---|---|---|
| 补丁可打入上游纯净源码 | `git apply --check -p1` 与真实 `git apply` 均通过，且打补丁后 `kern_xe.cpp` 与头文件和编译源码逐字节一致 | 组装脚本断言日志（输出 `PATCH VERIFY: applies cleanly via git apply, output byte-identical to compiled source!`） |
| 保护逻辑 C++ 单元测试 | 7 组场景全部 `PASSED`（控制台 surf 识别、桌面非控制台 surf 放行、非线性/禁用平面不误清、关机回切再保护等） | `Docs/verification/unit_tests.log`（源码 `Tests/test_guard.cpp`） |
| 云电脑交叉编译 WhateverXe 补丁版 | 6-LC `MH_KEXT_BUNDLE`，大小 1,820,756 B，SHA-256 `2c2c65cd7578e5985af3c8d73329a806092c16d1b8cc0fd4eee9bd219455a282`；重定位 `local=346, ext_data=310, ext_branch=7726` 共 8382 条，模拟预链接写入槽唯一、分支目标精确、local 指针均在段内；未定义符号与官方 `396 vs 396`、缺失 0、多余 0 | `Docs/verification/build_driver_det_build1.log`、`driver_build_report.json` |
| 字节级可复现构建 | 两次独立干净构建的 `WhateverXe` 均为 `2c2c65cd…`、`AppleIntelTGLCompat` 均为 `fb08ab4e…`（通过 `make_official_kext.py` 清零 `LC_UUID` 消除链接器随机 UUID） | `driver_build_report.json` 的 `reproducibility_two_clean_builds_byte_identical: true` |
| 云电脑交叉编译 AppleIntelTGLCompat 0.8.1 | 大小 22,708 B，SHA-256 `fb08ab4e4a76a4782e47db0fdf42bd9d804ba5557ab1dc1d02ba4af3d85add99`；重定位 `local=66, ext_data=5, ext_branch=23` 共 94 条模拟通过；未定义符号与官方 0.8.1 `15 vs 15`、缺失 0、多余 0。注：官方包内原版 LC 数为 8，我们的转换器输出为统一 6-LC 结构，按模拟验证一致，但未在 macOS 内独立加载测试此自编译 TGLCompat，所以仓库 `SystemExtensions/` 中放的是**官方包提取的原版 kext**，自编译版仅作源码可构建性证明 | `driver_build_report.json` |

## 3. 集成管理器验证矩阵

| 模块 | 测试内容 | 结果 | 未做项（如实披露） |
|---|---|---|---|
| C# 核心库 `WEXGuard.Core` | 20 项自动化测试：本机画像通过、型号/厂商/CPU/核显/主板任一错误拒绝、macOS 门禁与 spoof 忽略、`OcPaths` 路径解析与非 EFI 拒绝、**绕过 UI 直接调安装/回退/序列号接口时非本机抛异常且目录哈希树零改动**、错误 Bundle ID 拒绝、启用 WEG 冲突拒绝、默认只换 kext 且 config 逐字节不动、内嵌官方回退精确得到 `3f5af800…`、内嵌补丁包精确得到 `2c2c65cd…`、备份-破坏-恢复整树哈希一致、外部裸二进制封装导入、本地序列号格式与写前原字节备份、并发同秒备份目录不冲突 | **20/20 PASS**（见 `core_tests.json` / `core_tests.log`） | 无（纯逻辑在 Linux .NET 8 实跑通过） |
| C# plist 互操作 | C# 写序列号后的 XML plist 用 Python Apple 原生 `plistlib` 解析，字段、字节长度、无关键保留全部通过 | **PASS** | — |
| Windows GUI exe (`WEXGuard-Manager.exe`) | .NET 8 交叉发布自包含单文件（含 `System.Management` 依赖）成功；PE 头检查为 `Machine=0x8664`、`PE32+ (0x20b)`、`Subsystem=2 (Windows GUI)`；内嵌 `requireAdministrator` 清单确认存在；内嵌官方与补丁 kext zip 哈希通过 Core 测试间接验证 | **编译与 PE 检查 PASS**（见 `windows_exe_pe_check.json`） | **GUI 窗口未在真实 Windows 上点击运行过**（开发环境为云电脑 Linux）；WMI/diskpart 代码按 Windows 原生接口编写，首次在笔记本运行如遇界面布局或 WMI 差异属可修问题 |
| macOS 后端 `manager.py` | 13 项测试：`ioreg` 小端十六进制解析配对、硬件门禁正反例、绕过 UI 非本机业务层拦截且目录零改动、错误 Bundle ID 与 Windows PE 文件拒绝（防误写）、WEG 冲突保护、官方与补丁内置包真实哈希安装、外部裸二进制导入、备份恢复往返、篡改备份拦截、序列号 plistlib 写回、Zip Slip 路径穿越拦截、`.app` Info.plist 与可执行位 | **13/13 PASS**（见 `macos_tests.json` / `macos_tests.log`）；`.app --self-check` 亦 PASS（见 `macos_self_check.log`） | **`.app` 的 `osascript` 弹窗界面未在真实 macOS 桌面点击测试**（云电脑为 Linux，无 macOS GUI 环境） |

## 4. 仓库审计

运行 `python3 Scripts/verify_repo.py` 的结果写入 `Docs/verification/repo_audit.json`，检查项包括：官方 `OpenCore.efi` 哈希、安全/引导参数、Kernel/Add 27 项文件与 Mach-O 魔数/codeless 路径一致性、AMFIAnchor 链与 AirPort_RTW89 链相对顺序、冲突驱动未启用、ACPI 签名/长度/校验和及占位表禁用、UEFI 驱动存在、卡死坏版哈希封禁、官方回退包位于 `EFI/` 外、全仓库私有 SN/MLB/UUID/ROM 字节级 0 泄漏。
