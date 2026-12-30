#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
WEXGuard Manager for macOS — 仅限联想小新14 IAH8 (83BF / i5-12450H / UHD 8086:46A3)。
只用 macOS 自带组件：python3 标准库 + osascript 原生弹窗 + diskutil/sysctl/ioreg。
所有写盘操作强制业务层硬件门禁 + 写前完整 OC 备份 + SHA-256 复核；绝不联网上传任何数据。
"""
import base64
import hashlib
import json
import os
import plistlib
import re
import secrets
import shlex
import shutil
import subprocess
import sys
import tempfile
import time
import uuid
import zipfile
from pathlib import Path

RES_DIR = Path(__file__).resolve().parent
OFFICIAL_ZIP = RES_DIR / "official_rollback.zip"
PATCHED_ZIP = RES_DIR / "patched_kext.zip"

OFFICIAL_SHA256 = "3F5AF800B8DAB5B435E56DA0BFDCE9F4DCF39CC117DDB330107904F715948989"
VERIFIED_LAPTOP_SHA256 = "EE492344FFC836F64EC9A0380E3A2544BA61D38C9E0A98134F3BC0130DFD080D"
BUILTIN_PATCHED_SHA256 = "2C2C65CD7578E5985AF3C8D73329A806092C16D1B8CC0FD4EEE9BD219455A282"
WEXGFX_PKG_SHA_EXACT = "70d5045937c3d34dabf6c5b7faf001bec904f6c64b6c1d4d0d350bea62200933"  # exact value from official WhateverXe-Graphics v0.4.6 SHA256SUMS
EXPECTED_HASHES = {
    OFFICIAL_SHA256: "官方原版 WhateverXe 0.9.0（3f5af800…，一键回退用）",
    VERIFIED_LAPTOP_SHA256: "笔记本真机已验证成功版（EE492344…）",
    BUILTIN_PATCHED_SHA256: "云电脑交叉编译补丁版（2c2c65cd…，模拟验证通过，本哈希待真机复测）",
}


def known_hash_label(sha: str) -> str:
    return EXPECTED_HASHES.get(sha.upper(), "未登记的自定义驱动二进制")


def sha256_file(path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest().upper()


def parse_pci_pairs(ioreg_text: str) -> list:
    """Parse (vendor-id, device-id) from ioreg output in little-endian Intel hex format."""
    pairs = []
    chunks = re.split(r"\n[^\n]*\+-o\s+", "\n" + ioreg_text)
    for ch in chunks:
        vm = re.search(r'"vendor-id"\s*=\s*<([0-9a-fA-F]{8})>', ch)
        dm = re.search(r'"device-id"\s*=\s*<([0-9a-fA-F]{8})>', ch)
        if vm and dm:
            vendor = int.from_bytes(bytes.fromhex(vm.group(1)), "little")
            device = int.from_bytes(bytes.fromhex(dm.group(1)), "little")
            pairs.append(f"{vendor:04x}:{device:04x}")
    return pairs


def evaluate_gate(cpu_brand: str, pci_pairs: list) -> tuple:
    failures = []
    cb = (cpu_brand or "").lower()
    if "i5-12450h" not in cb:
        failures.append(f"CPU 不是 i5-12450H（当前: {cpu_brand}）")
    norm_pairs = [p.lower().replace("0x", "") for p in pci_pairs]
    if "8086:46a3" not in norm_pairs:
        failures.append(f"未找到 8086:46A3 核显 PCI ID（检测到的 PCI 设备: {pci_pairs[:12]}；hw.model 因伪装不作判据）")
    return (len(failures) == 0, failures)


def verify_wex_kext(kext_dir, expected_sha: str = None):
    kext_dir = Path(kext_dir)
    ip = kext_dir / "Contents" / "Info.plist"
    if not ip.is_file():
        raise ValueError(f"驱动目录缺少 Contents/Info.plist: {kext_dir}")
    with ip.open("rb") as f:
        info = plistlib.load(f)
    bid = info.get("CFBundleIdentifier")
    if bid != "org.b00t0x.WhateverXe":
        raise ValueError(f"驱动 Bundle Identifier 不是 org.b00t0x.WhateverXe（实际: {bid}），已拒绝")
    exec_name = info.get("CFBundleExecutable") or "WhateverXe"
    exe = kext_dir / "Contents" / "MacOS" / exec_name
    if not exe.is_file():
        raise ValueError(f"驱动缺少可执行文件: {exe}")
    if exe.stat().st_size < 4096:
        raise ValueError(f"驱动二进制体积异常: {exe.stat().st_size} 字节")
    head = exe.read_bytes()[:4]
    if head not in (b"\xcf\xfa\xed\xfe", b"\xce\xfa\xed\xfe", b"\xca\xfe\xba\xbe"):
        raise ValueError("驱动文件不是有效的 Mach-O 二进制（魔数不符）")
    sha = sha256_file(exe)
    if expected_sha and sha.upper() != expected_sha.upper():
        raise ValueError(f"驱动 SHA-256 不符：期望 {expected_sha[:16]}…，实际 {sha[:16]}…")
    return sha


def verify_config_for_install(config_path):
    with open(config_path, "rb") as f:
        cfg = plistlib.load(f)
    add = cfg.get("Kernel", {}).get("Add", [])
    wex_on = False
    for item in add:
        bp = str(item.get("BundlePath", ""))
        enabled = item.get("Enabled", False) is True
        if enabled and ("WhateverGreen.kext" in bp or "NootedGreen.kext" in bp):
            raise ValueError(f"检测到冲突驱动 {bp} 已启用，与 WhateverXe 不能同开，已拒绝写入")
        if enabled and bp.lower() == "whateverxe.kext":
            wex_on = True
    if not wex_on:
        raise ValueError("目标 config.plist 的 Kernel/Add 中未启用 WhateverXe.kext，已拒绝写入")
    return True


def resolve_oc_dir(path) -> Path:
    p = Path(path).expanduser().resolve()
    if not p.is_dir():
        raise ValueError(f"目录不存在: {p}")
    if (p / "OpenCore.efi").is_file() and (p / "config.plist").is_file():
        return p
    if (p / "EFI" / "OC" / "OpenCore.efi").is_file():
        return p / "EFI" / "OC"
    if (p / "OC" / "OpenCore.efi").is_file():
        return p / "OC"
    raise ValueError(f"未在 {p} 找到 EFI/OC/OpenCore.efi，拒绝写入非 EFI 位置")


def _copy_tree(src: Path, dst: Path):
    dst.mkdir(parents=True, exist_ok=True)
    for item in src.iterdir():
        target = dst / item.name
        if item.is_dir():
            _copy_tree(item, target)
        else:
            shutil.copyfile(item, target)


def _tree_manifest(root: Path) -> list:
    out = []
    for fp in sorted(root.rglob("*")):
        if fp.is_file():
            rel = str(fp.relative_to(root)).replace(os.sep, "/")
            out.append({"rel": rel, "sha256": sha256_file(fp), "size": fp.stat().st_size})
    return out


def _verify_manifest(root: Path, manifest: dict):
    expected = {e["rel"]: e["sha256"] for e in manifest["entries"]}
    actual = _tree_manifest(root)
    if {e["rel"] for e in actual} != set(expected.keys()):
        raise IOError("目录文件集合与清单不一致（有缺失或多出文件）")
    for e in actual:
        if e["sha256"].upper() != expected[e["rel"]].upper():
            raise IOError(f"文件哈希与清单不一致: {e['rel']}")


def create_backup(oc_dir: Path, backup_root: Path) -> Path:
    backup_root.mkdir(parents=True, exist_ok=True)
    stamp = time.strftime("%Y%m%d-%H%M%S")
    cand = backup_root / f"OC-{stamp}"
    i = 1
    while cand.exists():
        cand = backup_root / f"OC-{stamp}-{i}"
        i += 1
    _copy_tree(oc_dir, cand / "OC")
    manifest = {"created_local": time.strftime("%Y-%m-%d %H:%M:%S"), "entries": _tree_manifest(oc_dir)}
    _verify_manifest(cand / "OC", manifest)
    with (cand / "manifest.json").open("w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)
    return cand


def swap_wex_kext(oc_dir: Path, payload_kext: Path, expected_sha: str) -> str:
    kexts = oc_dir / "Kexts"
    kexts.mkdir(exist_ok=True)
    staged = kexts / (".wex-new-" + secrets.token_hex(4))
    _copy_tree(payload_kext, staged)
    staged_exe = staged / "Contents" / "MacOS" / "WhateverXe"
    if sha256_file(staged_exe).upper() != expected_sha.upper():
        raise IOError("暂存驱动二进制哈希不一致，中止")
    final = kexts / "WhateverXe.kext"
    prev = kexts / (".wex-prev-" + secrets.token_hex(4))
    had_old = final.exists()
    if had_old:
        os.replace(str(final), str(prev))
    try:
        os.replace(str(staged), str(final))
        verify_wex_kext(final, expected_sha)
    except Exception:
        if not final.exists() and had_old and prev.exists():
            os.replace(str(prev), str(final))
        raise
    if prev.exists():
        try:
            shutil.rmtree(prev)
        except Exception:
            pass
    return expected_sha.upper()


def install_kext_to_oc(cpu_brand: str, pci_pairs: list, target_oc, payload_kext, backup_root, expected_sha=None, label=""):
    ok, fails = evaluate_gate(cpu_brand, pci_pairs)  # Business-layer hardware lock
    if not ok:
        raise PermissionError("硬件强校验未通过，已拒绝执行任何写盘操作：\n- " + "\n- ".join(fails))
    oc_dir = resolve_oc_dir(target_oc)
    payload_sha = verify_wex_kext(payload_kext, expected_sha)
    verify_config_for_install(oc_dir / "config.plist")
    backup_dir = create_backup(oc_dir, Path(backup_root).expanduser())
    swap_wex_kext(oc_dir, Path(payload_kext), payload_sha)
    return {
        "ok": True, "sha256": payload_sha, "label": known_hash_label(payload_sha),
        "backup_dir": str(backup_dir), "source": label,
        "message": f"安装成功且写入后 SHA-256 复核一致。\n身份: {known_hash_label(payload_sha)}\n来源: {label}\n写前完整 OC 备份: {backup_dir}\n未改动本机 config.plist、序列号、ACPI 或其它驱动。"
    }


def extract_zip_safely(zip_path: Path, dest: Path) -> Path:
    dest.mkdir(parents=True, exist_ok=True)
    dest_full = str(dest.resolve()) + os.sep
    with zipfile.ZipFile(zip_path, "r") as z:
        for info in z.infolist():
            target = Path(os.path.abspath(dest / info.filename))
            if not str(target).startswith(dest_full) and str(target) != str(dest.resolve()):
                raise IOError(f"压缩包包含非法路径: {info.filename}")
            if info.is_dir():
                target.mkdir(parents=True, exist_ok=True)
            else:
                target.parent.mkdir(parents=True, exist_ok=True)
                with z.open(info, "r") as src, open(target, "wb") as out:
                    shutil.copyfileobj(src, out)
    return dest


def find_kext_under(root: Path) -> Path:
    if root.name.endswith(".kext"):
        return root
    for p in sorted(root.rglob("*.kext")):
        ip = p / "Contents" / "Info.plist"
        if ip.is_file():
            with ip.open("rb") as f:
                if plistlib.load(f).get("CFBundleIdentifier") == "org.b00t0x.WhateverXe":
                    return p
    raise ValueError(f"在 {root} 中找不到 WhateverXe.kext")


def install_embedded_official(cpu_brand: str, pci_pairs: list, target_oc, backup_root):
    with tempfile.TemporaryDirectory() as td:
        extract_zip_safely(OFFICIAL_ZIP, Path(td))
        kext = find_kext_under(Path(td))
        return install_kext_to_oc(cpu_brand, pci_pairs, target_oc, kext, backup_root, OFFICIAL_SHA256, "内置官方原版 0.9.0 一键回退")


def install_embedded_patched(cpu_brand: str, pci_pairs: list, target_oc, backup_root):
    with tempfile.TemporaryDirectory() as td:
        extract_zip_safely(PATCHED_ZIP, Path(td))
        kext = find_kext_under(Path(td))
        return install_kext_to_oc(cpu_brand, pci_pairs, target_oc, kext, backup_root, BUILTIN_PATCHED_SHA256, "内置云电脑交叉编译补丁驱动")


def install_custom_binary(cpu_brand: str, pci_pairs: list, target_oc, binary_path, backup_root):
    binary_path = Path(binary_path)
    if not binary_path.is_file() or binary_path.stat().st_size < 4096:
        raise ValueError("所选二进制文件不存在或体积过小")
    with binary_path.open("rb") as f:
        head = f.read(4)
    if head not in (b"\xcf\xfa\xed\xfe", b"\xce\xfa\xed\xfe", b"\xca\xfe\xba\xbe"):
        raise ValueError("所选文件不是 Mach-O 二进制")
    with tempfile.TemporaryDirectory() as td:
        extract_zip_safely(OFFICIAL_ZIP, Path(td))
        kext = find_kext_under(Path(td))
        shutil.copyfile(binary_path, kext / "Contents" / "MacOS" / "WhateverXe")
        return install_kext_to_oc(cpu_brand, pci_pairs, target_oc, kext, backup_root, None, f"自选二进制 {binary_path.name}")


def restore_backup(target_oc, backup_dir, cpu_brand, pci_pairs) -> dict:
    ok, fails = evaluate_gate(cpu_brand, pci_pairs)
    if not ok:
        raise PermissionError("硬件强校验未通过，拒绝恢复写入：\n- " + "\n- ".join(fails))
    backup_dir = Path(backup_dir)
    with (backup_dir / "manifest.json").open("r", encoding="utf-8") as f:
        manifest = json.load(f)
    _verify_manifest(backup_dir / "OC", manifest)
    oc_dir = resolve_oc_dir(target_oc)
    if not (oc_dir / "OpenCore.efi").is_file():
        raise ValueError("目标 OC 缺少 OpenCore.efi，拒绝覆盖")
    parent = oc_dir.parent
    staged = parent / (".OC-restoring-" + secrets.token_hex(4))
    _copy_tree(backup_dir / "OC", staged)
    _verify_manifest(staged, manifest)
    prev = parent / (".OC-prev-" + secrets.token_hex(4))
    os.replace(str(oc_dir), str(prev))
    try:
        os.replace(str(staged), str(oc_dir))
        _verify_manifest(oc_dir, manifest)
    except Exception:
        if not oc_dir.exists() and prev.exists():
            os.replace(str(prev), str(oc_dir))
        raise
    if prev.exists():
        try:
            shutil.rmtree(prev)
        except Exception:
            pass
    return {"ok": True, "message": f"已从备份恢复整个 OC 目录（{len(manifest['entries'])} 个文件 SHA-256 全部复核一致）。\n备份来源: {backup_dir}"}


def generate_serials() -> dict:
    alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ0123456789"
    mlb = "C02" + "".join(secrets.choice(alphabet) for _ in range(14))
    sn = "C02" + "".join(secrets.choice(alphabet) for _ in range(9))
    u = str(uuid.UUID(bytes=secrets.token_bytes(16))).upper()
    b = bytearray(secrets.token_bytes(6))
    b[0] = (b[0] & 0xFC) | 0x02
    return {"MLB": mlb, "SystemSerialNumber": sn, "SystemUUID": u, "ROM": bytes(b)}


def apply_serials_local(cpu_brand: str, pci_pairs: list, target_oc, backup_root) -> dict:
    ok, fails = evaluate_gate(cpu_brand, pci_pairs)
    if not ok:
        raise PermissionError("硬件强校验未通过，拒绝写序列号：\n- " + "\n- ".join(fails))
    oc_dir = resolve_oc_dir(target_oc)
    cfg_path = oc_dir / "config.plist"
    with cfg_path.open("rb") as f:
        plistlib.load(f)
    backup_dir = create_backup(oc_dir, Path(backup_root).expanduser())
    with cfg_path.open("rb") as f:
        cfg = plistlib.load(f)
    gen = cfg.setdefault("PlatformInfo", {}).setdefault("Generic", {})
    s = generate_serials()
    gen.update(s)
    tmp_out = cfg_path.with_suffix(".new.plist")
    with tmp_out.open("wb") as f:
        plistlib.dump(cfg, f, fmt=plistlib.FMT_XML, sort_keys=False)
    os.replace(str(tmp_out), str(cfg_path))
    with cfg_path.open("rb") as f:
        chk = plistlib.load(f)
    if chk["PlatformInfo"]["Generic"]["MLB"] != s["MLB"]:
        raise IOError("写后回读校验失败，请使用备份恢复")
    return {"ok": True, "backup_dir": str(backup_dir), "message":
            f"已仅写入本机 config.plist（未访问网络）。\n写前备份: {backup_dir}\nMLB={s['MLB']}\nSN={s['SystemSerialNumber']}\nUUID={s['SystemUUID']}"}


# ------------------- macOS native I/O helpers (only invoked on macOS) -------------------

def _osa(script: str, timeout: int = 60):
    p = subprocess.run(["osascript", "-e", script], capture_output=True, text=True, timeout=timeout)
    if p.returncode != 0:
        err = p.stderr.strip()
        if "User canceled" in err or "-128" in err:
            return None
        raise RuntimeError(f"osascript 失败: {err}")
    return p.stdout.strip()


def alert(msg: str, title="WEXGuard 管理器"):
    m = msg.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n")
    t = title.replace("\\", "\\\\").replace('"', '\\"')
    try:
        _osa(f'display alert "{t}" message "{m}" as informational buttons {{"好"}} default button "好"')
    except Exception:
        pass


def confirm(msg: str, title="请确认") -> bool:
    m = msg.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n")
    t = title.replace("\\", "\\\\").replace('"', '\\"')
    r = _osa(f'display dialog "{m}" buttons {{"取消", "确认执行"}} default button "确认执行" with icon caution', timeout=180)
    return r is not None and "确认执行" in r


def choose_list(title: str, prompt: str, items: list):
    arr = ", ".join('"' + x.replace('"', '\\"') + '"' for x in items)
    script = f'choose from list {{{arr}}} with prompt "{prompt.replace(chr(34), chr(39))}" with title "{title}" OK button name "执行" cancel button name "退出"'
    r = _osa(script, timeout=600)
    if not r or r == "false":
        return None
    return r


def choose_file(prompt: str):
    r = _osa(f'POSIX path of (choose file with prompt "{prompt}")', timeout=300)
    return r if r else None


def choose_folder(prompt: str):
    r = _osa(f'POSIX path of (choose folder with prompt "{prompt}")', timeout=300)
    return r if r else None


def ask_text(prompt: str, default=""):
    r = _osa(f'text returned of (display dialog "{prompt}" default answer "{default}" buttons {{"取消", "确定"}} default button "确定")', timeout=180)
    return r


def privileged_do(cmd: str, prompt="需要管理员权限写入 EFI 系统分区"):
    # AppleScript string escaping
    esc = cmd.replace("\\", "\\\\").replace('"', '\\"')
    pr = prompt.replace("\\", "\\\\").replace('"', '\\"')
    script = f'do shell script "{esc}" with prompt "{pr}" with administrator privileges'
    return _osa(script, timeout=120)


def probe_mac():
    cb = subprocess.run(["sysctl", "-n", "machdep.cpu.brand_string"], capture_output=True, text=True).stdout.strip()
    hm = subprocess.run(["sysctl", "-n", "hw.model"], capture_output=True, text=True).stdout.strip()
    io = subprocess.run(["ioreg", "-l"], capture_output=True, text=True, timeout=30).stdout
    pairs = parse_pci_pairs(io)
    return cb, pairs, hm


def backup_root_default() -> Path:
    desk = Path.home() / "Desktop"
    if desk.is_dir():
        return desk / "OC-Backups"
    return Path.home() / "OC-Backups"


def mount_and_locate_oc() -> Path:
    out = subprocess.run(["diskutil", "list"], capture_output=True, text=True).stdout
    ids = []
    for line in out.splitlines():
        m = re.search(r"^\s*\d+:\s+EFI\s+.*?(disk\d+s\d+)\s*$", line)
        if m and m.group(1) not in ids:
            ids.append(m.group(1))
    # Also check any already-mounted /Volumes for EFI/OC
    for v in sorted(Path("/Volumes").glob("*")):
        try:
            oc = v / "EFI" / "OC"
            if (oc / "OpenCore.efi").is_file():
                return oc
        except Exception:
            pass
    for ident in ids:
        # Try mount without sudo first (often works on macOS for EFI), fallback privileged
        subprocess.run(["diskutil", "mount", ident], capture_output=True, text=True, timeout=30)
        info = subprocess.run(["diskutil", "info", ident], capture_output=True, text=True, timeout=20).stdout
        m = re.search(r"Mount Point:\s+(.+)", info)
        if m and m.group(1).strip() and m.group(1).strip() != "Not applicable (no file system)":
            root = Path(m.group(1).strip())
            if (root / "EFI" / "OC" / "OpenCore.efi").is_file():
                return root / "EFI" / "OC"
    raise ValueError("未能自动挂载含 EFI/OC 的 EFI 分区（diskutil list 未找到可用 EFI 分区或挂载失败）")


def run_mac_app():
    if sys.platform != "darwin":
        raise SystemExit("WEXGuardManager.app 图形交互端只能在 macOS 本机运行（逻辑自检请用 --self-check）。")
    cb, pairs, hm = probe_mac()
    ok, fails = evaluate_gate(cb, pairs)
    try:
        oc_dir = mount_and_locate_oc()
    except Exception as e:
        oc_dir = Path("/Volumes/EFI/EFI/OC")
        alert(f"初次自动定位 EFI 未成功（可在菜单第 2 项重试）：{e}")

    menu = [
        "1. 查看硬件门禁与当前驱动状态（只读）",
        "2. 重新自动挂载 EFI 并定位 OpenCore 路径",
        "3. 【默认】安装内置交叉编译补丁驱动（2c2c65cd…，写前备份 OC）",
        "4. 导入自选驱动二进制或 WhateverXe.kext 文件夹",
        "5. 一键回退到官方原版 WhateverXe 0.9.0（3f5af800…）",
        "6. 从本地备份恢复整个 OC 目录",
        "7. 本地生成并写入新 SMBIOS 序列号（只写本机，不上传）",
        "8. 检查 AppleIntelTGLCompat 并下载/打开官方图形包 0.4.6",
        "9. 手动指定 OC 路径",
    ]

    while True:
        choice = choose_list("WEXGuard 管理器（仅限小新14 IAH8 83BF）", f"目标 OC：{oc_dir}\n硬件门禁：{'通过' if ok else '未通过（禁止写入）'}", menu)
        if choice is None:
            return
        try:
            if choice.startswith("1"):
                cur_sha = sha256_file(oc_dir / "Kexts" / "WhateverXe.kext" / "Contents" / "MacOS" / "WhateverXe") if (oc_dir / "Kexts" / "WhateverXe.kext" / "Contents" / "MacOS" / "WhateverXe").is_file() else "(未找到)"
                tgl = Path("/Library/Extensions/AppleIntelTGLCompat.kext/Contents/Info.plist")
                tgl_ver = "未安装"
                if tgl.is_file():
                    tgl_ver = plistlib.load(tgl.open("rb")).get("CFBundleShortVersionString", "?")
                alert(f"硬件门禁：{'通过' if ok else '未通过'}\n" + ("\n".join(fails) if fails else f"CPU={cb}，核显 8086:46A3 已识别（hw.model={hm} 不作判据）") +
                      f"\n\n当前 WhateverXe SHA-256:\n{cur_sha}\n身份: {known_hash_label(cur_sha) if '(' not in cur_sha[:1] else cur_sha}" +
                      f"\n\nOC 路径: {oc_dir}\nAppleIntelTGLCompat (/L/E): {tgl_ver}")
            elif choice.startswith("2"):
                oc_dir = mount_and_locate_oc()
                alert(f"已定位本机 OpenCore 目录：\n{oc_dir}\n（可用菜单第 9 项手动指定其它挂载点）")
            elif choice.startswith("3"):
                if not confirm("将安装内置云电脑交叉编译补丁驱动（SHA 2c2c65cd…）。\n注意：此哈希在云电脑通过单元与重定位模拟验证，但不同于你笔记本上已验证成功的 EE492344 实体。\n\n写前会完整备份 OC 到桌面 OC-Backups。"):
                    continue
                # Mount/elevate via privileged helper that runs pure operations? Use in-process with privilege escalation wrapper:
                res = _run_write_via_admin('install_patched', str(oc_dir), str(backup_root_default()))
                alert(res)
            elif choice.startswith("4"):
                p = ask_text("请输入驱动文件或 .kext 文件夹路径（可拖拽路径到此输入框后回车）：", "")
                if not p:
                    continue
                p = p.strip().strip('"').replace("\\ ", " ")
                src = Path(p)
                if not confirm(f"将导入：{src}\n写前完整备份 OC，仅替换 WhateverXe.kext，不动 config/序列号。继续？"):
                    continue
                mode = "install_kext" if src.is_dir() and src.name.endswith(".kext") else "install_bin"
                res = _run_write_via_admin(mode, str(oc_dir), str(backup_root_default()), str(src))
                alert(res)
            elif choice.startswith("5"):
                if not confirm(f"确认一键回退到官方原版 WhateverXe 0.9.0？\n官方二进制 SHA-256 必须为 3f5af800…\n目标：{oc_dir}"):
                    continue
                res = _run_write_via_admin("install_official", str(oc_dir), str(backup_root_default()))
                alert(res)
            elif choice.startswith("6"):
                bk_root = backup_root_default()
                bks = sorted([p.name for p in bk_root.glob("OC-*") if p.is_dir()], reverse=True) if bk_root.is_dir() else []
                if not bks:
                    alert("桌面 OC-Backups 下没有找到备份目录（OC-日期时间）")
                    continue
                sel = choose_list("选择要恢复的备份", "选择一个备份目录（恢复会还原整个 OC 目录）", bks)
                if not sel:
                    continue
                if not confirm(f"确认从 {sel} 恢复整个 OC 目录到 {oc_dir} ？"):
                    continue
                res = _run_write_via_admin("restore", str(oc_dir), str(bk_root), str(bk_root / sel))
                alert(res)
            elif choice.startswith("7"):
                if not confirm("将在本机随机生成 SMBIOS 四要素并仅写入本机 config.plist。\n绝不上传网络；写前自动完整备份 OC。建议随后用 GenSMBIOS 校验唯一性。"):
                    continue
                res = _run_write_via_admin("serials", str(oc_dir), str(backup_root_default()))
                alert(res)
            elif choice.startswith("8"):
                tgl_pl = Path("/Library/Extensions/AppleIntelTGLCompat.kext/Contents/Info.plist")
                tgl_ver = plistlib.load(tgl_pl.open("rb")).get("CFBundleShortVersionString", "?") if tgl_pl.is_file() else "未安装"
                ans = choose_list("官方图形包组件", f"当前 /Library/Extensions 中 AppleIntelTGLCompat 版本: {tgl_ver}\n官方 0.4.6 pkg 校验 SHA-256: {WEXGFX_PKG_SHA_EXACT}", ["打开官方下载页（浏览器）", "安装官方 pkg（先下载并核对 SHA-256 后再运行官方安装器）"])
                if ans and ans.startswith("打开"):
                    subprocess.run(["open", "https://github.com/b00t0x/WhateverXe-Graphics/releases/tag/v0.4.6"])
                elif ans and ans.startswith("安装"):
                    _download_and_open_official_pkg()
            elif choice.startswith("9"):
                p = ask_text("输入 EFI 挂载根目录或 EFI/OC 路径：", str(oc_dir))
                if p:
                    oc_dir = resolve_oc_dir(p)
                    alert(f"OC 路径已更新并验证含 OpenCore.efi：\n{oc_dir}")
        except Exception as e:
            alert(f"操作未完成/已中止：\n{e}")


def _run_write_via_admin(op: str, oc: str, bk: str, extra: str = "") -> str:
    # Invoke self in --worker mode through macOS built-in sudo privilege prompt via osascript
    args = ["/usr/bin/python3", str(Path(__file__).resolve()), "--worker", op, oc, bk]
    if extra:
        args.append(extra)
    cmd = " ".join(shlex.quote(a) for a in args)
    esc = cmd.replace("\\", "\\\\").replace('"', '\\"')
    script = f'do shell script "{esc}" with prompt "需要管理员权限写入 EFI 分区（操作前会自动备份）" with administrator privileges'
    out = _osa(script, timeout=180)
    try:
        data = json.loads(out)
        return data.get("message", str(data))
    except Exception:
        return out or "已完成"


def _download_and_open_official_pkg():
    url = "https://github.com/b00t0x/WhateverXe-Graphics/releases/download/v0.4.6/WhateverXe-Graphics-0.4.6.pkg"
    dest = Path.home() / "Downloads" / "WhateverXe-Graphics-0.4.6.pkg"
    subprocess.run(["curl", "-fL", "-o", str(dest), url], check=True, timeout=600)
    sha = sha256_file(dest)
    if sha.upper() != WEXGFX_PKG_SHA_EXACT.upper():
        raise RuntimeError(f"官方 pkg SHA-256 校验未通过（实际 {sha}），已拒绝打开安装器")
    subprocess.run(["open", str(dest)], check=True)


def self_check() -> int:
    with tempfile.TemporaryDirectory() as td:
        extract_zip_safely(OFFICIAL_ZIP, Path(td) / "o")
        off_k = find_kext_under(Path(td) / "o")
        verify_wex_kext(off_k, OFFICIAL_SHA256)
        extract_zip_safely(PATCHED_ZIP, Path(td) / "p")
        pat_k = find_kext_under(Path(td) / "p")
        verify_wex_kext(pat_k, BUILTIN_PATCHED_SHA256)
    print("SELF-CHECK PASS: embedded official 3f5af800… and patched 2c2c65cd… both verified inside .app")
    return 0


def worker_cli(argv) -> int:
    # argv: op oc bk [extra]  — called under administrator privileges by osascript on target Mac
    op, oc, bk = argv[0], argv[1], Path(argv[2])
    extra = argv[3] if len(argv) > 3 else ""
    cb, pairs, _ = probe_mac()  # Hardware re-verified inside privileged worker (cannot spoof from caller!)
    if op == "install_patched":
        r = install_embedded_patched(cb, pairs, oc, bk)
    elif op == "install_official":
        r = install_embedded_official(cb, pairs, oc, bk)
    elif op == "install_bin":
        r = install_custom_binary(cb, pairs, oc, extra, bk)
    elif op == "install_kext":
        r = install_kext_to_oc(cb, pairs, oc, extra, bk, None, "自选 .kext")
    elif op == "restore":
        r = restore_backup(oc, extra, cb, pairs)
    elif op == "serials":
        r = apply_serials_local(cb, pairs, oc, bk)
    else:
        raise ValueError("unknown worker op")
    print(json.dumps({"message": r["message"]}, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    args = sys.argv[1:]
    if "--self-check" in args:
        raise SystemExit(self_check())
    elif "--preflight" in args:
        raise SystemExit(0)
    elif "--run" in args:
        run_mac_app()
    elif "--worker" in args:
        i = args.index("--worker")
        raise SystemExit(worker_cli(args[i + 1:]))
    else:
        print("WEXGuard Manager macOS backend ready. Use .app to launch UI, or --self-check.")
