#!/usr/bin/env bash
# Build release zips + SHA256SUMS.txt into Release/
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REL="$ROOT/Release"
mkdir -p "$REL"

echo "[1/5] 运行仓库离线自检与隐私扫描..."
PYTHONDONTWRITEBYTECODE=1 python3 -B "$ROOT/Scripts/verify_repo.py"

echo "[2/5] 编译运行保护逻辑 C++ 单元测试..."
CXX="$(command -v clang++ || command -v g++ || true)"
if [ -n "$CXX" ]; then
  TMPBIN="$(mktemp -d)"
  "$CXX" -std=c++17 -O2 -I "$ROOT/Patches" "$ROOT/Tests/test_guard.cpp" -o "$TMPBIN/test_guard"
  "$TMPBIN/test_guard" | tee "$ROOT/Docs/verification/unit_tests.log"
  rm -rf "$TMPBIN"
else
  echo "警告：未找到 clang++/g++，跳过 C++ 现场重编译（已有 unit_tests.log 留存）"
fi

echo "[3/5] 打包 EFI / Windows 管理器 / macOS .app / 官方回退 / 源码压缩包..."
python3 - "$ROOT" << 'PY'
import hashlib, os, shutil, subprocess, sys, zipfile
from pathlib import Path

root = Path(sys.argv[1]).resolve()
rel = root / "Release"
for f in rel.glob("*.zip"):
    f.unlink()

def zip_dir_contents(zf, base: Path, arc_prefix: str = ""):
    for p in sorted(base.rglob("*")):
        if any(part in ("__pycache__", ".git", "bin", "obj") for part in p.parts):
            continue
        if p.is_dir():
            continue
        arc = arc_prefix + str(p.relative_to(base)).replace(os.sep, "/")
        # Preserve executable bits via ZipInfo external_attr
        zi = zipfile.ZipInfo.from_file(p, arcname=arc)
        mode = (p.stat().st_mode & 0xFFFF) << 16
        zi.external_attr = mode | 0o20
        zi.compress_type = zipfile.ZIP_DEFLATED
        zf.writestr(zi, p.read_bytes())

# 1. EFI zip
efi_zip = rel / "Lenovo-Xiaoxin14-IAH8-EFI-v1.0.0.zip"
with zipfile.ZipFile(efi_zip, "w", zipfile.ZIP_DEFLATED) as z:
    zip_dir_contents(z, root / "EFI", "EFI/")
    z.writestr("READ-ME-FIRST.txt",
        "1. 本 EFI 仅支持联想小新14 IAH8 (83BF / i5-12450H / 8086:46A3)。\n"
        "2. 这是脱敏模板：刷入前必须把 config.plist 中 PlatformInfo/Generic 的 REPLACE_YOUR_* 换成你自己的序列号，或使用 WEXGuard 管理器在目标机上写入。\n"
        "3. 推荐日常使用管理器只替换驱动（默认不动 config/序列号/ACPI）。详见仓库 README.md 与 Docs/CONFIG_NOTES.md。\n")

# 2. Windows manager zip
win_src = root / "ManagerApp" / "dist" / "windows" / "WEXGuard-Manager.exe"
if not win_src.is_file():
    sys.exit("未找到 Windows 单文件 WEXGuard-Manager.exe，请先 dotnet publish 或放入 dist/windows")
win_zip = rel / "WEXGuard-Manager-Windows-v1.0.0.zip"
with zipfile.ZipFile(win_zip, "w", zipfile.ZIP_DEFLATED) as z:
    z.write(win_src, "WEXGuard-Manager.exe")
    z.writestr("README-Windows.txt",
        "仅限联想小新14 IAH8 (83BF / i5-12450H / UHD 8086:46A3)。\n"
        "1. 右键 WEXGuard-Manager.exe -> 以管理员身份运行（程序已内置管理员清单）。\n"
        "2. 第1区硬件门禁变绿后才允许写入；非本机会在业务层拒绝任何写盘。\n"
        "3. 点“自动查找/挂载 EFI 分区”定位本机 OC；候选列表里自动优先标出 ★ 笔记本真机已验证驱动 EE492344…。\n"
        "4. 默认只替换 WhateverXe.kext，写前自动备份完整 OC 到 D:\\桌面\\OC-Backups（无 D 盘桌面则到系统桌面），不动 config/序列号/ACPI。\n"
        "5. 可随时一键回退内嵌官方原版 0.9.0（3f5af800…）或从备份列表整目录恢复。\n"
        "6. 序列号生成只写本机 config.plist，绝不上传网络。\n")

# 2b. Standalone GitHub EFI auto-downloader exe (model + motherboard-locked)
dl_src = root / "ManagerApp" / "dist" / "downloader" / "WEXGuard-EfiAutoDownloader.exe"
if not dl_src.is_file():
    sys.exit("未找到 WEXGuard-EfiAutoDownloader.exe，请先 publish WEXGuard.EfiDownloader")
shutil.copyfile(dl_src, rel / "WEXGuard-EfiAutoDownloader.exe")

# 3. macOS manager .app zip
app_src = root / "ManagerApp" / "macOS" / "WEXGuardManager.app"
mac_zip = rel / "WEXGuard-Manager-macOS-v1.0.0.zip"
with zipfile.ZipFile(mac_zip, "w", zipfile.ZIP_DEFLATED) as z:
    zip_dir_contents(z, app_src, "WEXGuardManager.app/")
    z.writestr("README-macOS.txt",
        "仅限联想小新14 IAH8 (83BF / i5-12450H / UHD 8086:46A3)。\n"
        "1. 首次打开请在 Finder 中【右键 WEXGuardManager.app -> 打开】再点一次“打开”（本地构建未做 Apple 公证，直接双击可能被 Gatekeeper 拦截）。\n"
        "2. 原生中文菜单弹窗：默认只替换 WhateverXe.kext、写前备份 OC 到桌面 OC-Backups、支持一键回退内嵌官方原版（3f5af800…）与备份恢复。\n"
        "3. 硬件识别看 CPU Brand String (i5-12450H) + ioreg PCI ID (8086:46A3)，不信被 spoof 的 MacBookPro16,2；提权子进程内也会再次自检硬件。\n"
        "4. 优先在菜单第 4 项导入你真机已验证的驱动二进制（哈希 EE492344… 会自动显示为“笔记本真机已验证成功版”）；内置补丁驱动 2c2c65cd… 尚未在真机实测该哈希。\n")

# 4. Official rollback zip standalone
rec_dst = rel / "Recovery-Official-WhateverXe-0.9.0.zip"
shutil.copyfile(root / "Recovery" / "Official-WhateverXe-0.9.0-kext.zip", rec_dst)

# 5. Full source zip (git archive when committed, else filtered tree walk)
src_zip = rel / "Lenovo-Xiaoxin14-IAH8-Hackintosh-Source-v1.0.0.zip"
git_ok = subprocess.run(["git", "-C", str(root), "rev-parse", "--verify", "HEAD"], capture_output=True).returncode == 0
if git_ok:
    subprocess.run(["git", "-C", str(root), "archive", "--format=zip", "--prefix=Lenovo-Xiaoxin14-IAH8-Hackintosh/", "-o", str(src_zip), "HEAD"], check=True)
else:
    with zipfile.ZipFile(src_zip, "w", zipfile.ZIP_DEFLATED) as z:
        for p in sorted(root.rglob("*")):
            parts = set(p.relative_to(root).parts)
            if parts & {".git", "Release", "bin", "obj", "__pycache__"}:
                continue
            if p.is_file():
                arc = "Lenovo-Xiaoxin14-IAH8-Hackintosh/" + str(p.relative_to(root)).replace(os.sep, "/")
                zi = zipfile.ZipInfo.from_file(p, arcname=arc)
                zi.external_attr = ((p.stat().st_mode & 0xFFFF) << 16) | 0o20
                zi.compress_type = zipfile.ZIP_DEFLATED
                z.writestr(zi, p.read_bytes())

print("[4/5] 生成 SHA256SUMS.txt ...")
lines = []
for f in sorted(rel.glob("*.zip")):
    h = hashlib.sha256(f.read_bytes()).hexdigest()
    lines.append(f"{h}  {f.name}")
(rel / "SHA256SUMS.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
print("\n".join(f"  {f.name:55s} {f.stat().st_size/1024/1024:7.2f} MB" for f in sorted(rel.glob('*.zip'))))
PY

echo "[5/5] 打包完成，输出目录：$REL"
cat "$REL/SHA256SUMS.txt"
