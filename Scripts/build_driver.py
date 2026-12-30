#!/usr/bin/env python3
"""Cross-compile WhateverXe + AppleIntelTGLCompat with LLVM 19 on Linux (or clang on macOS)."""
import argparse
import concurrent.futures
import json
import plistlib
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import make_official_kext
import verify_kext


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--src', type=Path, required=True, help='Patched WhateverXe source root (6a92835 + guard)')
    ap.add_argument('--sdk', type=Path, required=True, help='MacKernelSDK root')
    ap.add_argument('--lilu-src', type=Path, required=True, help='Lilu 1.7.2 source root (contains Lilu/ subdir)')
    ap.add_argument('--llvm-bin', type=Path, required=True, help='Directory with clang++, ld64.lld, llvm-strip, llvm-nm')
    ap.add_argument('--out', type=Path, required=True)
    ap.add_argument('--official-ref', type=Path, default=None)
    ap.add_argument('--jobs', type=int, default=2)
    ap.add_argument('--only', choices=['WhateverXe', 'AppleIntelTGLCompat'], default=None, help='Build only one target (default: build both)')
    ap.add_argument('--official-tgl-ref', type=Path, default=None, help='Official AppleIntelTGLCompat binary for undefined symbol diff')
    args = ap.parse_args()

    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    sdk = args.sdk.resolve()
    lilu_res = out / 'LiluRes'
    (lilu_res / 'Headers').mkdir(parents=True, exist_ok=True)
    import shutil
    # Symlink directory layout matching <Lilu.kext/Contents/Resources/Headers/...> includes
    lilu_inc_parent = out / 'lilu_inc'
    if lilu_inc_parent.exists(): shutil.rmtree(lilu_inc_parent)
    (lilu_inc_parent / 'Lilu.kext' / 'Contents').mkdir(parents=True)
    (lilu_inc_parent / 'Lilu.kext' / 'Contents' / 'Resources').mkdir(parents=True, exist_ok=True)
    os_symlink(args.lilu_src.resolve() / 'Lilu' / 'Headers', lilu_inc_parent / 'Lilu.kext' / 'Contents' / 'Resources' / 'Headers')
    os_symlink(args.lilu_src.resolve() / 'Lilu' / 'Library', lilu_inc_parent / 'Lilu.kext' / 'Contents' / 'Resources' / 'Library')

    clang = str(args.llvm_bin / 'clang++')
    lld = str(args.llvm_bin / 'ld64.lld')
    strip = str(args.llvm_bin / 'llvm-strip')
    nm = str(args.llvm_bin / 'llvm-nm')

    # Run upstream check_boot_stack on compiled .o + .su
    sys.path.insert(0, str(args.src / 'tools'))
    import check_boot_stack

    targets = [('WhateverXe', '0.9.0'), ('AppleIntelTGLCompat', '0.8.1')]
    if args.only:
        targets = [t for t in targets if t[0] == args.only]
    for name, ver in targets:
        bdir = out / name
        (bdir / 'obj').mkdir(parents=True, exist_ok=True)
        bundle = bdir / f'{name}.kext' / 'Contents'
        (bundle / 'MacOS').mkdir(parents=True, exist_ok=True)

        common = [
            clang, '-target', 'x86_64-apple-macos10.6' if name == 'WhateverXe' else 'x86_64-apple-macos10.15',
            '-std=c++17', '-O2', '-g', '-mkernel', '-fapple-kext', '-fno-exceptions', '-fno-rtti',
            '-fno-stack-protector', '-fno-builtin', '-fno-asynchronous-unwind-tables', '-mno-red-zone',
            '-fstack-usage', '-nostdinc', '-DKERNEL', '-DKERNEL_PRIVATE', '-D__APPLE__', '-D__MACH__',
            '-I' + str(sdk / 'Headers'), '-I' + str(lilu_inc_parent / 'Lilu.kext' / 'Contents' / 'Resources'),
            '-I' + str(args.src / name), '-I' + str(args.src / 'WhateverXe'), '-Wall', '-Wextra', '-Wno-unused-parameter',
            '-Wno-deprecated-declarations', '-Wno-vla', '-Wno-ossharedptr-misuse', '-Wno-unknown-warning-option',
            '-fdebug-compilation-dir=.', '-ffile-prefix-map=' + str(args.src.resolve()) + '=/WhateverXe',
            '-ffile-prefix-map=' + str(sdk) + '=/MacKernelSDK',
            '-ffile-prefix-map=' + str(args.lilu_src.resolve()) + '=/Lilu',
            '-DPRODUCT_NAME=' + name, '-DMODULE_VERSION=' + ver,
        ]
        if name == 'WhateverXe':
            extra = [
                '-mmacosx-version-min=10.6', '-DAPPLE_KEXT_ASSERTIONS=1', '-DDRIVER_PRIVATE', '-DAPPLE', '-DNeXT',
                '-fno-common', '-fasm-blocks', '-mmmx', '-msse', '-msse2', '-msse3', '-mssse3', '-mfpmath=sse',
                '-ftree-vectorize', '-fno-non-call-exceptions',
                '-fno-use-cxa-atexit', '-fno-c++-static-destructors', '-fno-threadsafe-statics',
            ]
            sources = sorted((args.src / name).glob('*.cpp')) + [args.lilu_src.resolve() / 'Lilu' / 'Library' / 'plugin_start.cpp']
            min_ver = '10.6'
        else:
            extra = ['-mmacosx-version-min=10.15']
            sources = [args.src / name / 'AppleIntelTGLCompat.cpp']
            min_ver = '10.15'

        tasks = []
        for src in sources:
            obj = bdir / 'obj' / (src.stem + '.o')
            cmd = common + extra + ['-c', str(src), '-o', str(obj)]
            if obj.exists() and obj.stat().st_mtime >= src.stat().st_mtime and obj.with_suffix('.su').exists():
                continue
            tasks.append((src, obj, cmd))

        def run_one(t):
            src, obj, cmd = t
            r = subprocess.run(cmd, capture_output=True, text=True)
            if r.returncode != 0:
                return (str(src), False, r.stderr)
            return (str(src), True, r.stderr)

        errors = []
        with concurrent.futures.ThreadPoolExecutor(max_workers=args.jobs) as ex:
            for src, ok, log in ex.map(run_one, tasks):
                if not ok:
                    errors.append((src, log))
                    print(f'COMPILE FAILED: {src}\n{log[-3000:]}')
                elif 'warning:' in log:
                    warns = [l for l in log.splitlines() if 'warning:' in l]
                    print(f'{Path(src).name}: {len(warns)} warning(s), first: {warns[0] if warns else ""}')
        if errors:
            sys.exit(3)

        objs = sorted(str(bdir / 'obj' / (Path(src).stem + '.o')) for src in sources)
        for o in objs:
            if not Path(o).exists():
                print(f'Missing object file: {o}')
                sys.exit(3)
        if name == 'WhateverXe':
            rep = check_boot_stack.check_objects([Path(o) for o in objs])
            (bdir / 'boot-stack.json').write_text(json.dumps(rep, indent=2) + '\n')
            print('boot stack check passed')

        raw_exe = bdir / 'raw_bundle'
        link_cmd = [lld, '-arch', 'x86_64', '-bundle', '-undefined', 'dynamic_lookup', '-no_fixup_chains',
                    '-platform_version', 'macos', min_ver, '11.0', '-o', str(raw_exe), *objs, str(sdk / 'Library' / 'x86_64' / 'libkmod.a')]
        r = subprocess.run(link_cmd, capture_output=True, text=True)
        if r.returncode != 0:
            print('LINK FAILED:\n', r.stderr)
            sys.exit(4)
        subprocess.run([strip, '-S', str(raw_exe)], check=True)

        # Write Info.plist using upstream build.py metadata
        libs = {x: '10.0.0' for x in ['com.apple.kpi.bsd', 'com.apple.kpi.dsep', 'com.apple.kpi.iokit',
                                      'com.apple.kpi.libkern', 'com.apple.kpi.mach', 'com.apple.kpi.unsupported']}
        libs['com.apple.iokit.IOPCIFamily'] = '1.1'
        ident = 'org.b00t0x.' + name
        info = dict(CFBundleIdentifier=ident, CFBundleExecutable=name, CFBundleName=name,
                    CFBundlePackageType='KEXT', CFBundleVersion=ver, CFBundleShortVersionString=ver,
                    OSBundleCompatibleVersion=ver, OSBundleRequired='Root', OSBundleLibraries=libs)
        if name == 'WhateverXe':
            libs['as.vit9696.Lilu'] = '1.2.0'
            info['IOKitPersonalities'] = {ident: dict(CFBundleIdentifier=ident, IOClass=name, IOMatchCategory=name,
                                                     IOProviderClass='IOResources', IOResourceMatch='IOKit')}
        else:
            info['OSBundleCompatibleVersion'] = '0.5.0'
            info['IOKitPersonalities'] = plistlib.loads((args.src / 'AppleIntelTGLCompat' / 'GraphicsPolicy.plist').read_bytes())
        (bundle / 'Info.plist').write_bytes(plistlib.dumps(info))

        out_kext_bin = bundle / 'MacOS' / name
        make_official_kext.convert(str(raw_exe), str(out_kext_bin))
        ref_bin = (str(args.official_ref) if name == 'WhateverXe' and args.official_ref else
                   (str(args.official_tgl_ref) if name == 'AppleIntelTGLCompat' and args.official_tgl_ref else None))
        ok = verify_kext.verify(str(out_kext_bin), ref_bin)
        if not ok:
            print(f'VERIFICATION FAILED for {name}')
            sys.exit(5)
        print(f'Built & verified: {out_kext_bin}')


def os_symlink(src, dst):
    import os
    if os.path.lexists(dst): os.unlink(dst)
    os.symlink(str(src), str(dst))


if __name__ == '__main__':
    main()
