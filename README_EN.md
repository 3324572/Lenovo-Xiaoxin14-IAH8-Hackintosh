# Lenovo Xiaoxin 14 IAH8 (83BF) Hackintosh — OpenCore EFI & Hardware-Locked Manager

[![release](https://img.shields.io/badge/release-v1.0.0-38B6FF?style=flat-square)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/tag/v1.0.0) [![stars](https://img.shields.io/github/stars/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh?style=flat-square&logo=github&label=stars)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh) [![license](https://img.shields.io/badge/license-MITNC--1.1-E05D44?style=flat-square)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/blob/main/LICENSE) [![platform](https://img.shields.io/badge/platform-Windows-38B6FF?style=flat-square)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/tag/v1.0.0) [![OpenCore](https://img.shields.io/badge/OpenCore-1.0.8-3B3B3B?style=flat-square&logo=apple&logoColor=white)](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh)

> **STRICT HARDWARE SUPPORT:** Lenovo Xiaoxin 14 IAH8 only (`LENOVO` model `83BF`, board `LNVNB161216`, Intel Core `i5-12450H`, UHD 48EU iGPU PCI ID `8086:46A3`).
> The companion manager applications enforce this check **inside their business logic**, not just in the UI: bypassing the buttons and calling the install functions directly on any other machine raises a hardware mismatch error before any file is touched. Do not flash the `config.plist` or ACPI on other laptops.

See [README.md](README.md) for full Chinese documentation. Key points in English:

## License — MITNC-1.1

Original project code is licensed under the **MIT + No Capture License (MITNC-1.1, `LicenseRef-MITNC-1.1`)**.

- **MITNC is NOT Non-Commercial.** `NC` here stands for **No Capture** (restricting AI scraping/training under specific license-defined conditions), not Non-Commercial use.
- MITNC-1.1 is a **Source-Available** license, **not an OSI-approved Open Source license** (GitHub will show `Other`).
- **Third-party components retain their own licenses** (BSD-3-Clause, BSD-2-Clause, GPL-2.0, GPL-3.0, APSL-2.0, and Apple proprietary copyrights). We verified upstream license texts individually and included them in `LICENSES/` with an index in `LICENSES/THIRD-PARTY.md` and attribution in `NOTICE.md`.

## What the patch does

Upstream WhateverXe `0.9.0` (commit `6a92835`) works on Alder Lake UHD (`8086:46A3`) with Metal acceleration, but can show white vertical bands / progress-bar flicker during boot handoff and shutdown framebuffer switch. Forcing linear mode globally breaks desktop tiling/Metal rendering.

Our `kern_wex_linear_guard.hpp` captures the firmware linear `PLANE_SURF` via MMIO before graphics takeover (only if `PLANE_CTL` bit31 enabled and bits `12:10` linear). It strips bits `0x7000` **only** when a non-linear value is about to overwrite a plane still pointing at that exact firmware console surface. Once the desktop owns a different tiled surface, it never touches plane surf writes again — preserving Metal acceleration and desktop wallpapers, while protecting shutdown switch-back.

## Three distinct driver hashes (do not conflate)

- **Laptop-verified build (`EE492344FFC836F64EC9A0380E3A2544BA61D38C9E0A98134F3BC0130DFD080D`, 1,822,115 B):** tested on the physical laptop (Metal working, no vertical bars/bands, normal wallpaper, no boot hang). Now published in this repo at `Prebuilt/EE492344-verified/WhateverXe.kext` and as a [downloadable kext zip](https://github.com/3324572/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/download/v1.0.0/WhateverXe-EE492344-Verified.zip) (zip SHA-256 `689c8c428932712e09ae91a385940c645e2d84fa627ddda1fb732ba802604c2f`). It is **not** inside the default EFI zip, which still ships the build below.
- **VM cross-compiled reproducible patched build (`2C2C65CD7578E5985AF3C8D73329A806092C16D1B8CC0FD4EEE9BD219455A282`, 1,820,756 B; kept in `Prebuilt/WhateverXe-2C2C65-crossbuild.kext`):** built from clean `6a92835` + `Patches/` via `Scripts/build_driver.py`. Two clean builds are byte-identical; 8,382 relocations verified by prelink simulation; undefined symbol set matches official 0.9.0 (396 vs 396, 0 missing / 0 extra). **This exact binary hash has not yet been boot-tested on the physical laptop.**
- **Official 0.9.0 rollback binary (`3F5AF800B8DAB5B435E56DA0BFDCE9F4DCF39CC117DDB330107904F715948989`, 1,865,936 B):** embedded inside both managers for offline one-click rollback.

## Manager apps (`ManagerApp/`)

- **Windows (`WEXGuard-Manager.exe`)**: self-contained single-file WinForms (.NET 8) app with admin manifest. Default action only replaces `WhateverXe.kext` and backs up the entire `OC` folder with a per-file SHA-256 manifest before writing. Includes offline official rollback, backup restoration, and local-only serial generation (zero network upload code).
- **macOS (`WEXGuardManager.app`)**: pure standard-library Python + native `osascript` dialogs (no Xcode needed). Right-click → Open on first launch. Uses CPU brand string + `ioreg` PCI ID for hardware gate (ignores spoofed `hw.model`). Privileged worker re-verifies hardware inside the elevated process.

## Honest limits

`EFI/OC/config.plist` in this repo is a reconstructed, redacted template (offline laptop at build time), with placeholder serials (`REPLACE_YOUR_*`) and two DSDT-dependent SSDTs disabled. Use the managers' default driver-only mode to preserve your working config, or run `Tools/Sync-From-Laptop.ps1` on the laptop to merge verified machine-specific files into the repo.
