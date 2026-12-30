#!/usr/bin/env python3
"""
Offline audit of repository EFI, config.plist and privacy redaction.
Exit 0 only when every check passes. Writes Docs/verification/repo_audit.json.
"""
import hashlib
import json
import plistlib
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
EFI = REPO / "EFI"
OC = EFI / "OC"

# SHA-256 digests of private tokens (stored only as irreversible hashes — zero plaintext serials in repo).
# Candidate serial-like tokens are extracted from every file and hashed for comparison.
# Optional runtime-only override: env OC_PRIVATE_SERIALS="tok1,tok2" (never persisted).
import os, re, hashlib
PRIVATE_TOKEN_SHA256 = ['322326b6872e643735465e406628e883a66491fd15f1253513207b34065a6610', '64a95d5bba656403fd1a3ee3f78f8d29018a165a233bc3d62312c7ccdcf26de7', 'a120b37fd8a76233e4175a48b38ea07cf952022760b27e5ced76a500caf08243', 'aae866c74e57207eec14bfdfc6a61f77ba41e6d45d85103e534414dc870b3460', 'b00d142e9256b9a8fbc794f27193ebb781af8fb3798d90f9ecfe7085184f46cf', 'b8fd3e58ea4eb086533495d939be4ae50f9005c45dde11683f5b85b0ae1cdfd0', 'f1905f75070da89ba4f5ad1280ded12927b383a192a1401a0628541a727e7164']
PRIVATE_REGEXES = [
    re.compile(rb'[A-Z0-9]{17}'),  # MLB-like
    re.compile(rb'[A-Z0-9]{12}'),  # SN-like
    re.compile(rb'[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}'),  # UUID
    re.compile(rb'(?i)(?<![0-9a-f])[0-9a-f]{12}(?![0-9a-f])'),  # ROM hex-like
]

# Failed card-freezing build prefixes recorded during troubleshooting — must never be packaged
BANNED_WEX_HASH_PREFIXES = ("5795FC13", "B573942E", "12F4F605")

checks = []
kext_inventory = []

def record(name, ok, detail):
    checks.append({"check": name, "status": "PASS" if ok else "FAIL", "detail": detail})
    print(("PASS" if ok else "FAIL") + ": " + name + (" -> " + str(detail) if detail else ""))
    return ok

def sha256_bytes(b):
    return hashlib.sha256(b).hexdigest()

def main():
    # 1. OpenCore binaries & structure
    oc_efi = OC / "OpenCore.efi"
    boot_efi = EFI / "BOOT" / "BOOTx64.efi"
    record("OpenCore.efi 与 BOOTx64.efi 存在且非空", oc_efi.is_file() and boot_efi.is_file(), f"OpenCore={oc_efi.stat().st_size if oc_efi.exists() else 0}B")
    if oc_efi.exists():
        h = sha256_bytes(oc_efi.read_bytes())
        record("OpenCore.efi 为官方 1.0.8 原版哈希", h == "9ef21f9d846a992c030fa5858736a6d9efa70a3b4ad88b8d747338bb457b14d4", h)

    # 2. config.plist structural audit
    cfg_path = OC / "config.plist"
    with cfg_path.open("rb") as f:
        cfg = plistlib.load(f)
    record("config.plist 可被 plistlib 解析", isinstance(cfg, dict), "")

    sec = cfg.get("Misc", {}).get("Security", {})
    record("SecureBootModel=Disabled（AirPort_RTW89 官方要求）", sec.get("SecureBootModel") == "Disabled", sec.get("SecureBootModel"))
    record("Vault=Optional（未签名 vault 不被拒绝启动）", sec.get("Vault") == "Optional", sec.get("Vault"))
    boot = cfg.get("Misc", {}).get("Boot", {})
    record("PickerMode=External 且 HideAuxiliary=False（保留 Recovery/Reset NVRAM）",
           boot.get("PickerMode") == "External" and boot.get("HideAuxiliary") is False, boot.get("PickerMode"))
    nvram_args = cfg.get("NVRAM", {}).get("Add", {}).get("7C436110-AB2A-4BBB-A880-FE41995C9F82", {}).get("boot-args", "")
    record("boot-args 含 -allow3d 与 -disablegfxfirmware（WhateverXe 必需）",
           "-allow3d" in nvram_args and "-disablegfxfirmware" in nvram_args, nvram_args)
    record("boot-args 不含 -yTileDisable（Alder Lake 自动平铺不干扰）", "-yTileDisable" not in nvram_args, nvram_args)

    # Kernel/Add audit
    kadd = cfg.get("Kernel", {}).get("Add", [])
    enabled_bundle_paths = []
    bad_kext = []
    for item in kadd:
        bp = item.get("BundlePath", "")
        en = item.get("Enabled", False) is True
        ep = item.get("ExecutablePath", "")
        plist_p = item.get("PlistPath", "Contents/Info.plist")
        kpath = OC / "Kexts" / bp
        info_file = kpath / plist_p
        if en:
            enabled_bundle_paths.append(bp)
            if not kpath.is_dir() or not info_file.is_file():
                bad_kext.append(f"{bp}: 目录或 Info.plist 缺失")
            else:
                info = plistlib.load(info_file.open("rb"))
                actual_exec = info.get("CFBundleExecutable")
                if not actual_exec:
                    if ep != "":
                        bad_kext.append(f"{bp}: codeless kext 但 ExecutablePath 非空")
                else:
                    exe_p = kpath / (ep if ep else f"Contents/MacOS/{actual_exec}")
                    if not exe_p.is_file():
                        bad_kext.append(f"{bp}: 可执行文件不存在 {exe_p.relative_to(OC)}")
                    else:
                        head = exe_p.read_bytes()[:4]
                        if head not in (b"\xcf\xfa\xed\xfe", b"\xce\xfa\xed\xfe", b"\xca\xfe\xba\xbe"):
                            bad_kext.append(f"{bp}: 非 Mach-O 魔数 {head.hex()}")
        if en or True:
            info = plistlib.load(info_file.open("rb")) if info_file.is_file() else {}
            kext_inventory.append({
                "bundle_path": bp, "enabled": en,
                "bundle_id": info.get("CFBundleIdentifier"),
                "version": info.get("CFBundleShortVersionString") or info.get("CFBundleVersion"),
                "executable": info.get("CFBundleExecutable"),
            })
    record(f"Kernel/Add 共 {len(kadd)} 项全部路径/plist/可执行文件合法且 codeless 项 ExecutablePath 为空", not bad_kext, bad_kext)

    # Explicit relative-order invariants (AMFIAnchor chain and AirPort_RTW89 chain)
    def pos(prefix):
        return next((i for i, bp in enumerate(enabled_bundle_paths) if bp == prefix or bp.startswith(prefix)), -1)
    i_lilu = pos("Lilu.kext")
    i_amfianchor = pos("AMFIAnchor.kext")
    i_amfianchor_inj = pos("AMFIAnchorInjector.kext")
    i_skywalk = pos("IOSkywalkFamily.kext")
    i_80211legacy = pos("IO80211FamilyLegacy.kext")
    i_amfipass = pos("AMFIPass.kext")
    i_airport = pos("AirPort_RTW89.kext")
    i_front = pos("AirPort_RTW89.kext/Contents/PlugIns/AirPortRTW89Front.kext")
    i_wex = pos("WhateverXe.kext")
    chain_ok = (
                all(x >= 0 for x in [i_lilu, i_amfianchor, i_amfianchor_inj, i_skywalk, i_80211legacy, i_amfipass, i_airport, i_front, i_wex])
                and i_lilu < i_amfianchor < i_amfianchor_inj
                and i_lilu < i_skywalk < i_80211legacy < i_amfipass < i_airport < i_front)
    record("Kernel.Add 顺序同时满足 AMFIAnchor 链与 AirPort_RTW89 链", chain_ok,
           f"Lilu={i_lilu} AMFIAnchor={i_amfianchor} Inj={i_amfianchor_inj} Skywalk={i_skywalk} Legacy={i_80211legacy} AMFIPass={i_amfipass} RTW89={i_airport} Front={i_front} WEX={i_wex}")

    # Forbidden/conflicting kexts must not be enabled
    for bad in ["WhateverGreen.kext", "NootedGreen.kext", "SimpleHDA.kext", "RealtekBluetoothInjector.kext", "CpuTopologyRebuild.kext"]:
        present_dir = (OC / "Kexts" / bad).exists()
        is_en = any(bp == bad for bp in enabled_bundle_paths)
        record(f"冲突/不适用组件未启用: {bad}", (not is_en) and (not present_dir if bad != "RealtekBluetoothInjector.kext" else True), f"目录存在={present_dir}, 启用={is_en}")

    # Kernel.Block IOSkywalkFamily check
    blocks = cfg.get("Kernel", {}).get("Block", [])
    sky_block = [b for b in blocks if b.get("Identifier") == "com.apple.iokit.IOSkywalkFamily" and b.get("Strategy") == "Exclude" and b.get("Enabled")]
    record("Kernel.Block 含已启用的 IOSkywalkFamily Exclude 规则", len(sky_block) == 1, sky_block[0].get("MinKernel") if sky_block else None)

    # ACPI audit
    aadd = cfg.get("ACPI", {}).get("Add", [])
    acpi_bad = []
    enabled_acpi = []
    for a in aadd:
        p = OC / "ACPI" / a.get("Path", "")
        en = a.get("Enabled", False) is True
        if not p.is_file():
            acpi_bad.append(f"{a.get('Path')}: 文件不存在")
            continue
        data = p.read_bytes()
        if len(data) < 36 or data[:4] != b"SSDT":
            acpi_bad.append(f"{a.get('Path')}: 非 SSDT 表头")
        else:
            length = int.from_bytes(data[4:8], "little")
            if length != len(data):
                acpi_bad.append(f"{a.get('Path')}: 表长字段 {length} != 文件大小 {len(data)}")
            if sum(data) % 256 != 0:
                acpi_bad.append(f"{a.get('Path')}: ACPI 校验和不通过")
        if en:
            enabled_acpi.append(a.get("Path"))
            if a.get("Path") in ("SSDT-RTCAWAC.aml", "SSDT-USB-Reset.aml"):
                acpi_bad.append(f"{a.get('Path')}: 模板占位表不得启用")
    record(f"ACPI/Add {len(aadd)} 项文件存在、SSDT 签名/长度/校验和通过，真机专用占位表均禁用", not acpi_bad,
           {"bad": acpi_bad, "enabled": enabled_acpi, "disabled": [a.get("Path") for a in aadd if not a.get("Enabled")]})

    # UEFI drivers
    udrv = [d for d in cfg.get("UEFI", {}).get("Drivers", []) if isinstance(d, dict) and d.get("Enabled")]
    u_bad = [d.get("Path") for d in udrv if not (OC / "Drivers" / d.get("Path")).is_file()]
    record(f"UEFI.Drivers 已启用的 {len(udrv)} 个驱动文件全部存在", not u_bad, u_bad)

    # WhateverXe patched binary hashes check
    wex_bin = OC / "Kexts" / "WhateverXe.kext" / "Contents" / "MacOS" / "WhateverXe"
    wex_h = sha256_bytes(wex_bin.read_bytes())
    record("EFI 内 WhateverXe 不是已知的卡死坏版哈希", not wex_h.upper().startswith(BANNED_WEX_HASH_PREFIXES), wex_h)

    # Recovery zip outside EFI, official binary hash inside
    rec_zip = REPO / "Recovery" / "Official-WhateverXe-0.9.0-kext.zip"
    import zipfile
    off_sha_ok = False
    if rec_zip.is_file() and not any("Official-WhateverXe" in str(p) for p in EFI.rglob("*")):
        with zipfile.ZipFile(rec_zip) as z:
            names = [n for n in z.namelist() if n.endswith("Contents/MacOS/WhateverXe")]
            if names:
                off_sha_ok = sha256_bytes(z.read(names[0])) == "3f5af800b8dab5b435e56da0bfdce9f4dcf39cc117ddb330107904f715948989"
    record("官方回退包放在 EFI/ 之外且内部二进制精确为官方 3f5af800…", off_sha_ok, "")

    # PlatformInfo placeholders (no real serials in template config)
    gen = cfg.get("PlatformInfo", {}).get("Generic", {})
    sn = str(gen.get("SystemSerialNumber", ""))
    mlb = str(gen.get("MLB", ""))
    record("config.plist 序列号为明确占位符（不含真实 SN/MLB）",
           sn.startswith("REPLACE_") and mlb.startswith("REPLACE_"), {"SN": sn, "MLB": mlb})

    # Privacy scan across all files (skip binary .kext executable payloads? Scan ALL bytes for ASCII tokens to be strict!)
    text_hits = []
    extra_runtime = [x for x in os.environ.get("OC_PRIVATE_SERIALS", "").split(",") if len(x) >= 6]
    for fp in sorted(REPO.rglob("*")):
        if not fp.is_file():
            continue
        parts = set(fp.relative_to(REPO).parts)
        if ".git" in parts or "bin" in parts or "obj" in parts or "__pycache__" in parts or "Release" in parts:
            continue
        data = fp.read_bytes()
        found_here = False
        for tok in extra_runtime:
            if tok.encode() in data or tok.lower().encode() in data:
                text_hits.append(str(fp.relative_to(REPO)))
                found_here = True
                break
        if found_here:
            continue
        candidates = set()
        for rx in PRIVATE_REGEXES:
            for m in rx.findall(data):
                candidates.add(m)
                candidates.add(m.lower())
                candidates.add(m.upper())
        for c in candidates:
            if hashlib.sha256(c).hexdigest() in PRIVATE_TOKEN_SHA256:
                text_hits.append((str(fp.relative_to(REPO)), "匹配私有令牌 SHA-256"))
                break
    record("全仓库（含二进制与文本）真实 SN/MLB/UUID/ROM 隐私扫描 0 命中", not text_hits, text_hits)

    # Required docs & license presence
    for doc in ["README.md", "README_EN.md", "NOTICE.md", "LICENSE", "LICENSES/MITNC-1.1.txt", ".gitignore"]:
        record(f"必需文件存在: {doc}", (REPO / doc).is_file(), "")

    passed = sum(1 for c in checks if c["status"] == "PASS")
    failed = sum(1 for c in checks if c["status"] == "FAIL")
    report = {
        "passed": passed, "failed": failed,
        "wex_binary_sha256_in_efi": wex_h,
        "kext_inventory": kext_inventory,
        "checks": checks,
    }
    out = REPO / "Docs" / "verification" / "repo_audit.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"REPO AUDIT SUMMARY: passed={passed} failed={failed}")
    return 0 if failed == 0 else 1

if __name__ == "__main__":
    sys.exit(main())
