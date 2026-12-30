#!/usr/bin/env python3
import importlib.util
import json
import os
import plistlib
import stat
import sys
import tempfile
import zipfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]
APP = REPO / "ManagerApp" / "macOS" / "WEXGuardManager.app"
spec = importlib.util.spec_from_file_location("wex_manager", APP / "Contents" / "Resources" / "manager.py")
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)

results = []
passed = failed = 0

def run(name, fn):
    global passed, failed
    try:
        fn()
        passed += 1
        print("PASS:", name)
        results.append({"name": name, "status": "PASS"})
    except Exception as e:
        failed += 1
        print("FAIL:", name, "->", e)
        results.append({"name": name, "status": "FAIL", "error": str(e)})

def assert_(cond, msg="assertion failed"):
    if not cond:
        raise AssertionError(msg)

def make_fake_oc(root: Path, weg=False):
    oc = root / "EFI" / "OC"
    (oc / "Kexts" / "WhateverXe.kext" / "Contents" / "MacOS").mkdir(parents=True)
    (oc / "OpenCore.efi").write_bytes(b"MZ\x00\x01fake-efi-binary")
    b = bytearray(8192); b[:4] = b"\xcf\xfa\xed\xfe"
    for i in range(4, len(b)): b[i] = (i * 7) & 0xFF
    (oc / "Kexts" / "WhateverXe.kext" / "Contents" / "MacOS" / "WhateverXe").write_bytes(b)
    (oc / "Kexts" / "WhateverXe.kext" / "Contents" / "Info.plist").write_bytes(plistlib.dumps({"CFBundleIdentifier": "org.b00t0x.WhateverXe", "CFBundleExecutable": "WhateverXe"}))
    cfg = {
        "PlatformInfo": {"Generic": {"MLB": "OLD_MLB_17CHARS12", "SystemSerialNumber": "C02OLD123456", "SystemUUID": "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE", "ROM": b"\x02\x03\x04\x05\x06\x07"}},
        "Kernel": {"Add": [{"BundlePath": "WhateverXe.kext", "Enabled": True}] + ([{"BundlePath": "WhateverGreen.kext", "Enabled": True}] if weg else [])},
    }
    (oc / "config.plist").write_bytes(plistlib.dumps(cfg))
    return oc

def tree_hash(root: Path):
    import hashlib
    h = hashlib.sha256()
    for fp in sorted(root.rglob("*")):
        if fp.is_file():
            h.update(str(fp.relative_to(root)).encode())
            h.update(m.sha256_file(fp).encode())
    return h.hexdigest()

GOOD_CPU = "Intel(R) Core(TM) i5-12450H"
GOOD_GPU = ["8086:46a3"]

def test_ioreg_parser():
    sample = '''
+-o Root  <class IORegistryEntry, id 0x100000100, retain 8>
  +-o AppleACPIPlatformExpert  <class AppleACPIPlatformExpert, id 0x100000101, retain 11>
    +-o AppleDeviceManagementHIDEventService  <class IOHIDDevice, id 0x1, retain 1>
      "vendor-id" = <02000000>
      "device-id" = <6d000000>
  +-o IGPU  <class IOPCIDevice, id 0x100000220, retain 7>
    "vendor-id" = <86800000>
    "device-id" = <a3460000>
    "device_type" = <"VGA compatible controller">
  +-o GFX0  <class IOPCIDevice, id 0x100000330, retain 5>
    "vendor-id" = <02100000>
    "device-id" = <df730000>
'''
    pairs = m.parse_pci_pairs(sample)
    assert_("8086:46a3" in pairs, f"应解析出 8086:46a3，实际 {pairs}")
    assert_("8086:0000" not in pairs, f"跨块配对错误: {pairs}")
    ok, _ = m.evaluate_gate(GOOD_CPU, pairs)
    assert_(ok, "解析出真实显卡对后硬件门禁应通过")

run("ioreg 解析 vendor-id/device-id 小端转换并正确配对", test_ioreg_parser)

def test_gate_rules():
    ok, _ = m.evaluate_gate(GOOD_CPU, GOOD_GPU)
    assert_(ok)
    ok, _ = m.evaluate_gate("Intel(R) Core(TM) i7-12700H", GOOD_GPU)
    assert_(not ok, "错 CPU 拒绝")
    ok, _ = m.evaluate_gate(GOOD_CPU, ["8086:46a6"])
    assert_(not ok, "错核显 ID 拒绝")
    ok, _ = m.evaluate_gate(GOOD_CPU, ["1002:73df"])
    assert_(not ok, "独显代替核显拒绝")

run("macOS 硬件门禁正反例（不依赖 hw.model spoof）", test_gate_rules)

def test_business_lock():
    with tempfile.TemporaryDirectory() as td:
        oc = make_fake_oc(Path(td) / "target")
        before = tree_hash(Path(td) / "target")
        # Build a valid payload kext
        pk = Path(td) / "payload.kext"
        (pk / "Contents" / "MacOS").mkdir(parents=True)
        (pk / "Contents" / "Info.plist").write_bytes(plistlib.dumps({"CFBundleIdentifier": "org.b00t0x.WhateverXe", "CFBundleExecutable": "WhateverXe"}))
        b = bytearray(8192); b[:4] = b"\xcf\xfa\xed\xfe"
        (pk / "Contents" / "MacOS" / "WhateverXe").write_bytes(b)
        for bad in [("i5-12500H", GOOD_GPU), (GOOD_CPU, ["8086:46a6"])]:
            threw = False
            try:
                m.install_kext_to_oc(bad[0], bad[1], Path(td) / "target", pk, Path(td) / "bk")
            except PermissionError:
                threw = True
            assert_(threw, "业务层非本机写必须抛 PermissionError")
        assert_(tree_hash(Path(td) / "target") == before, "被拦截后目标目录必须零字节变化")
        assert_(not (Path(td) / "bk").exists(), "被拦截时也不应产生备份")

run("业务层硬门禁：绕过 UI 直接调安装接口非本机拒绝且目标零改动", test_business_lock)

def test_wrong_bundle_and_magic():
    with tempfile.TemporaryDirectory() as td:
        bad1 = Path(td) / "Bad1.kext"
        (bad1 / "Contents" / "MacOS").mkdir(parents=True)
        (bad1 / "Contents" / "Info.plist").write_bytes(plistlib.dumps({"CFBundleIdentifier": "com.apple.Other", "CFBundleExecutable": "WhateverXe"}))
        (bad1 / "Contents" / "MacOS" / "WhateverXe").write_bytes(b"\xcf\xfa\xed\xfe" + b"\x00" * 8192)
        t1 = False
        try: m.verify_wex_kext(bad1)
        except ValueError: t1 = True
        assert_(t1, "错误 bundle id 必须拒绝")
        bad1.joinpath("Contents/Info.plist").write_bytes(plistlib.dumps({"CFBundleIdentifier": "org.b00t0x.WhateverXe", "CFBundleExecutable": "WhateverXe"}))
        bad1.joinpath("Contents/MacOS/WhateverXe").write_bytes(b"MZ\x90\x00" + b"\x00" * 8192)  # PE not Mach-O
        t2 = False
        try: m.verify_wex_kext(bad1)
        except ValueError: t2 = True
        assert_(t2, "Windows PE 文件必须拒绝（防止把 Windows 文件误写进 kext）")

run("拒绝错误 bundle id 和误选 Windows PE 文件（非 Mach-O）", test_wrong_bundle_and_magic)

def test_weg_conflict():
    with tempfile.TemporaryDirectory() as td:
        oc = make_fake_oc(Path(td) / "wgc", weg=True)
        before = tree_hash(Path(td) / "wgc")
        t = False
        try: m.install_embedded_official(GOOD_CPU, GOOD_GPU, Path(td) / "wgc", Path(td) / "wgbk")
        except ValueError: t = True
        assert_(t and tree_hash(Path(td) / "wgc") == before, "WEG 冲突必须拒绝")

run("config 启用 WhateverGreen 时拒绝安装并保证目录未动", test_weg_conflict)

def test_official_install_and_config_untouched():
    with tempfile.TemporaryDirectory() as td:
        oc = make_fake_oc(Path(td) / "inst")
        cfg_before = m.sha256_file(oc / "config.plist")
        r = m.install_embedded_official(GOOD_CPU, GOOD_GPU, Path(td) / "inst", Path(td) / "ibk")
        cur = m.sha256_file(oc / "Kexts/WhateverXe.kext/Contents/MacOS/WhateverXe")
        assert_(cur == m.OFFICIAL_SHA256, "官方原版安装后哈希必须为 3f5af800…")
        assert_(m.sha256_file(oc / "config.plist") == cfg_before, "config.plist 必须逐字节未动")
        assert_(Path(r["backup_dir"], "OC", "config.plist").is_file(), "备份 OC 存在")
        assert_(not (oc / "manifest.json").exists(), "manifest.json 不在 OC 内")

run("安装内置官方回退包：真实哈希精确匹配且 config 逐字节不动", test_official_install_and_config_untouched)

def test_builtin_patched_install():
    with tempfile.TemporaryDirectory() as td:
        oc = make_fake_oc(Path(td) / "pin")
        r = m.install_embedded_patched(GOOD_CPU, GOOD_GPU, Path(td) / "pin", Path(td) / "pbk")
        assert_(r["sha256"] == m.BUILTIN_PATCHED_SHA256, "内置补丁哈希必须为 2c2c65cd…")

run("安装内置交叉编译补丁包：哈希精确为 2c2c65cd…", test_builtin_patched_install)

def test_custom_binary_import():
    with tempfile.TemporaryDirectory() as td:
        make_fake_oc(Path(td) / "cin")
        binf = Path(td) / "WhateverXe_official_fmt"
        raw = bytearray(1822115); raw[:4] = b"\xcf\xfa\xed\xfe"
        binf.write_bytes(raw)
        sha = m.sha256_file(binf)
        r = m.install_custom_binary(GOOD_CPU, GOOD_GPU, Path(td) / "cin", binf, Path(td) / "cbk")
        assert_(r["sha256"] == sha, "外部裸二进制导入后哈希必须一致")

run("外部裸二进制自动封装 kext 并导入（哈希一致）", test_custom_binary_import)

def test_backup_restore_roundtrip():
    with tempfile.TemporaryDirectory() as td:
        oc = make_fake_oc(Path(td) / "rtr")
        h0 = tree_hash(Path(td) / "rtr")
        bk = m.create_backup(oc, Path(td) / "rbk")
        m.install_embedded_official(GOOD_CPU, GOOD_GPU, Path(td) / "rtr", Path(td) / "rbk2")
        assert_(tree_hash(Path(td) / "rtr") != h0, "安装后应有变化")
        r = m.restore_backup(Path(td) / "rtr", bk, GOOD_CPU, GOOD_GPU)
        assert_(tree_hash(Path(td) / "rtr") == h0, "恢复后 OC 目录哈希树必须与最初完全一致")

run("OC 备份→替换→恢复往返，整棵目录逐字节恢复", test_backup_restore_roundtrip)

def test_restore_rejects_corrupted_backup():
    with tempfile.TemporaryDirectory() as td:
        oc = make_fake_oc(Path(td) / "cor")
        bk = m.create_backup(oc, Path(td) / "cbk")
        (bk / "OC" / "OpenCore.efi").write_bytes(b"TAMPERED")
        h_before = tree_hash(Path(td) / "cor")
        t = False
        try: m.restore_backup(Path(td) / "cor", bk, GOOD_CPU, GOOD_GPU)
        except IOError: t = True
        assert_(t and tree_hash(Path(td) / "cor") == h_before, "备份被篡改时必须中止恢复且目标不动")

run("备份被篡改时恢复前 manifest 校验拦截", test_restore_rejects_corrupted_backup)

def test_serials_local():
    with tempfile.TemporaryDirectory() as td:
        oc = make_fake_oc(Path(td) / "ser")
        orig_bytes = (oc / "config.plist").read_bytes()
        r = m.apply_serials_local(GOOD_CPU, GOOD_GPU, Path(td) / "ser", Path(td) / "sbk")
        assert_((Path(r["backup_dir"]) / "OC" / "config.plist").read_bytes() == orig_bytes, "备份原 config 字节一致")
        cfg = plistlib.loads((oc / "config.plist").read_bytes())
        gen = cfg["PlatformInfo"]["Generic"]
        assert_(len(gen["MLB"]) == 17 and len(gen["SystemSerialNumber"]) == 12, "序列号长度")
        assert_(len(gen["ROM"]) == 6 and (gen["ROM"][0] & 3) == 2, "ROM 本地位")
        assert_(isinstance(gen["SystemUUID"], str) and len(gen["SystemUUID"]) == 36, "UUID 字符串")

run("序列号本地生成：plistlib 写回回读合法、原配置备份完整", test_serials_local)

def test_embedded_zip_safety():
    with tempfile.TemporaryDirectory() as td:
        evil_zip = Path(td) / "evil.zip"
        with zipfile.ZipFile(evil_zip, "w") as z:
            z.writestr("../../escape.txt", "hack")
        t = False
        try: m.extract_zip_safely(evil_zip, Path(td) / "out")
        except IOError: t = True
        assert_(t and not (Path(td) / "escape.txt").exists(), "防 Zip Slip 路径穿越")

run("Zip 解压防目录穿越（Zip Slip）安全测试", test_embedded_zip_safety)

def test_app_plist_and_exec_bits():
    info = plistlib.loads((APP / "Contents/Info.plist").read_bytes())
    assert_(info["CFBundleExecutable"] == "WEXGuard" and info["CFBundlePackageType"] == "APPL", "Info.plist 合法")
    mode = (APP / "Contents/MacOS/WEXGuard").stat().st_mode
    assert_(mode & stat.S_IXUSR, "启动器必须有可执行权限")

run(".app Info.plist 与启动脚本可执行权限", test_app_plist_and_exec_bits)

report = {"passed": passed, "failed": failed, "platform_note": "Core logic tested on Linux VM against real .app Resources; osascript UI dialogs not executed (non-macOS environment).", "results": results}
out_json = REPO / "Docs/verification/macos_tests.json"
out_json.parent.mkdir(parents=True, exist_ok=True)
out_json.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
print(f"SUMMARY: passed={passed} failed={failed}")
sys.exit(0 if failed == 0 else 1)
