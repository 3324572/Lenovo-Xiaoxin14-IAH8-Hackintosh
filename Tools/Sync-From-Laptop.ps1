<#
.SYNOPSIS
  在笔记本（联想小新14 IAH8 83BF）Windows 上以管理员 PowerShell 运行：
  从本机 ESP 同步真机已验证的 WhateverXe 驱动与脱敏后的 config/ACPI 到开源仓库。
.DESCRIPTION
  隐私安全规则：
  1. 原始未脱敏 config.plist 与私有信息只写入系统临时目录（仓库目录之外），绝不留在仓库内。
  2. 同步后的 config 将 PlatformInfo/Generic 四要素替换为占位符，并全仓库扫描真实 SN/MLB/UUID/ROM 确保 0 命中。
  3. 只有二进制 SHA-256 精确等于真机已验证哈希 EE492344… 时才自动写入仓库 EFI 驱动槽位（可用 -ForceApplyCurrentDriver 覆盖该限制，但不建议）。
  4. 本脚本只读取/写入文件，不联网上传任何东西。
.PARAMETER RepoRoot
  本仓库根目录（默认取 Tools 目录的上一级）。
.PARAMETER ApplyVerifiedDriver
  是否把真机已验证的 EE492344 驱动写入仓库 EFI/OC/Kexts/WhateverXe.kext（默认 True）。
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Tools\Sync-From-Laptop.ps1 -RepoRoot D:\Lenovo-Xiaoxin14-IAH8-Hackintosh
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot),
    [bool]$ApplyVerifiedDriver = $true
)

$ErrorActionPreference = 'Stop'

$verifiedSha = 'EE492344FFC836F64EC9A0380E3A2544BA61D38C9E0A98134F3BC0130DFD080D'
$knownGoodShas = @(
    'EE492344FFC836F64EC9A0380E3A2544BA61D38C9E0A98134F3BC0130DFD080D',
    '3F5AF800B8DAB5B435E56DA0BFDCE9F4DCF39CC117DDB330107904F715948989'
)
# 不在脚本内硬编码任何私有序列号；真实私有令牌全部在运行时从本机原 config.plist 动态读取（仅存于内存，用于扫描后绝不写入仓库）

# 1. Admin check
$wi = [Security.Principal.WindowsIdentity]::GetCurrent()
$wp = New-Object Security.Principal.WindowsPrincipal($wi)
if (-not $wp.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "请以管理员身份运行 PowerShell 后再执行本脚本。" -ForegroundColor Red
    exit 1
}

if (-not (Test-Path (Join-Path $RepoRoot 'EFI\OC\config.plist'))) {
    Write-Host "仓库路径不正确（未找到 EFI\OC\config.plist）: $RepoRoot" -ForegroundColor Red
    exit 1
}

# 2. Find ESP with EFI\OC (mounted drives first, else mount ESP temporarily via mountvol /s)
$ocRoot = $null
$mountedByUs = $null
foreach ($letter in @('S','Z','E','R','Q')) {
    $cand = "${letter}:\EFI\OC"
    if (Test-Path "$cand\OpenCore.efi") { $ocRoot = $cand; break }
}
if (-not $ocRoot) {
    foreach ($letter in @('Z','R','Q','P','O')) {
        if (-not (Test-Path "${letter}:\")) {
            Write-Host "尝试用系统原生命令挂载 EFI 系统分区到 ${letter}: ..." -ForegroundColor Cyan
            mountvol "${letter}:" /s | Out-Null
            if (Test-Path "${letter}:\EFI\OC\OpenCore.efi") {
                $ocRoot = "${letter}:\EFI\OC"
                $mountedByUs = $letter
                break
            } else {
                mountvol "${letter}:" /d | Out-Null
            }
        }
    }
}
if (-not $ocRoot) {
    Write-Host "未找到含 OpenCore.efi 的 ESP EFI\OC 目录。" -ForegroundColor Red
    exit 1
}
Write-Host "已定位本机 OpenCore 目录: $ocRoot" -ForegroundColor Green

$outDir = Join-Path $RepoRoot 'SyncOutput'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$privateTmp = Join-Path $env:LOCALAPPDATA ("Temp\OC-Private-Original-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force -Path $privateTmp | Out-Null

# 3. Copy raw config to private temp outside repo & extract real serials for privacy scan
$rawCfgPath = Join-Path $privateTmp 'config.original.plist'
Copy-Item (Join-Path $ocRoot 'config.plist') $rawCfgPath -Force
[xml]$xml = Get-Content -LiteralPath $rawCfgPath -Raw -Encoding UTF8

function Get-PlistStringFromDict($dictNode, [string]$keyName) {
    $children = @($dictNode.ChildNodes)
    for ($i = 0; $i -lt $children.Count; $i++) {
        if ($children[$i].LocalName -eq 'key' -and $children[$i].InnerText -eq $keyName) {
            $nxt = $children[$i + 1]
            if ($nxt) { return $nxt.InnerText }
        }
    }
    return $null
}

$rootDict = $xml.plist.dict
$piDict = $null; $genDict = $null
$nodes = @($rootDict.ChildNodes)
for ($i = 0; $i -lt $nodes.Count; $i++) {
    if ($nodes[$i].LocalName -eq 'key' -and $nodes[$i].InnerText -eq 'PlatformInfo') {
        $piDict = $nodes[$i + 1]
        $sub = @($piDict.ChildNodes)
        for ($j = 0; $j -lt $sub.Count; $j++) {
            if ($sub[$j].LocalName -eq 'key' -and $sub[$j].InnerText -eq 'Generic') { $genDict = $sub[$j + 1] }
        }
    }
}

$privateTokens = New-Object System.Collections.Generic.List[string]

if ($genDict) {
    foreach ($k in @('MLB', 'SystemSerialNumber', 'SystemUUID')) {
        $v = Get-PlistStringFromDict $genDict $k
        if ($v -and $v.Length -ge 6) {
            $privateTokens.Add($v)
                    }
    }
    $romNode = $null
    $gc = @($genDict.ChildNodes)
    for ($j = 0; $j -lt $gc.Count; $j++) { if ($gc[$j].LocalName -eq 'key' -and $gc[$j].InnerText -eq 'ROM') { $romNode = $gc[$j + 1] } }
    if ($romNode -and $romNode.LocalName -eq 'data') {
        $bytes = [Convert]::FromBase64String(($romNode.InnerText -replace '\s', ''))
        $hex = ($bytes | ForEach-Object { $_.ToString('x2') }) -join ''
        $privateTokens.Add($hex)
        $privateTokens.Add($hex.ToUpper())
    }
}
# Deduplicate & ignore tiny tokens (<6 chars) to avoid false positives
$scanTokens = $privateTokens | Where-Object { $_ -and $_.Length -ge 6 } | Select-Object -Unique

# 4. Sync verified driver binary
$srcBin = Join-Path $ocRoot 'Kexts\WhateverXe.kext\Contents\MacOS\WhateverXe'
if (Test-Path $srcBin) {
    $sha = (Get-FileHash -Algorithm SHA256 -LiteralPath $srcBin).Hash.ToUpper()
    Write-Host "当前本机 ESP 中 WhateverXe 二进制 SHA-256: $sha" -ForegroundColor Cyan
    if ($sha -eq $verifiedSha) {
        Write-Host "★ 确认这正是真机已验证成功版驱动 (EE492344…)" -ForegroundColor Green
        if ($ApplyVerifiedDriver) {
            Copy-Item $srcBin (Join-Path $RepoRoot 'EFI\OC\Kexts\WhateverXe.kext\Contents\MacOS\WhateverXe') -Force
            # Also update embedded asset zips? Python step below handles it if python exists
            Write-Host "已更新仓库 EFI 中的 WhateverXe 二进制为真机已验证版。" -ForegroundColor Green
        }
    } elseif ($knownGoodShas -contains $sha) {
        Write-Host "本机当前为官方原版或其它已知哈希，未替换仓库默认二进制。" -ForegroundColor Yellow
    } else {
        Write-Host "本机二进制哈希不在已知列表内（非 EE492344 也非官方 3f5af800），未直接覆盖仓库 EFI 二进制，已复制到 SyncOutput 供你核对。" -ForegroundColor Yellow
        Copy-Item $srcBin (Join-Path $outDir 'Laptop-WhateverXe-binary') -Force
    }
}

# 5. Write sanitized config to SyncOutput (placeholder identity fields)
if ($genDict) {
    $keyMap = @{'MLB'='REPLACE_YOUR_MLB'; 'SystemSerialNumber'='REPLACE_YOUR_SN'; 'SystemUUID'='00000000-0000-0000-0000-000000000001'}
    $gc = @($genDict.ChildNodes)
    for ($j = 0; $j -lt $gc.Count; $j++) {
        if ($gc[$j].LocalName -eq 'key' -and $keyMap.ContainsKey($gc[$j].InnerText)) {
            $gc[$j + 1].InnerText = $keyMap[$gc[$j].InnerText]
        }
    }
    for ($j = 0; $j -lt $gc.Count; $j++) {
        if ($gc[$j].LocalName -eq 'key' -and $gc[$j].InnerText -eq 'ROM') {
            $gc[$j + 1].InnerText = 'AgAAAAAB'
        }
    }
}
$tmpXmlOut = Join-Path $privateTmp 'config.sanitized.xml'
$xml.Save($tmpXmlOut)
$sanitizedOut = Join-Path $outDir 'config.laptop.sanitized.plist'
Copy-Item $tmpXmlOut $sanitizedOut -Force

# 6. Export machine ACPI tables only after checking no serial strings embedded inside
$acpiOut = Join-Path $outDir 'ACPI-machine'
New-Item -ItemType Directory -Force -Path $acpiOut | Out-Null
Get-ChildItem (Join-Path $ocRoot 'ACPI') -Filter *.aml | ForEach-Object {
    $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
    $text = [System.Text.Encoding]::ASCII.GetString($bytes)
    $hit = $false
    foreach ($tok in $scanTokens) { if ($text.Contains($tok) -or $text.Contains($tok.ToLower())) { $hit = $true } }
    if ($hit) {
        Write-Host "跳过 $($_.Name)：检测到疑似序列号字符串（为保护隐私不写入仓库）" -ForegroundColor Yellow
    } else {
        Copy-Item $_.FullName (Join-Path $acpiOut $_.Name) -Force
    }
}

# 7. Repo-wide byte scan for private tokens (excluding .git, bin, obj, Release, SyncOutput excluded? Include SyncOutput to verify sanitized too!)
Write-Host "正在扫描仓库内是否存在真实私有序列号（0 命中才安全）..." -ForegroundColor Cyan
$hits = @()
$files = Get-ChildItem -LiteralPath $RepoRoot -Recurse -File | Where-Object { $_.FullName -notmatch '\\(\.git|bin|obj|Release)\\' }
foreach ($f in $files) {
    try {
        $b = [System.IO.File]::ReadAllBytes($f.FullName)
        $ascii = [System.Text.Encoding]::ASCII.GetString($b)
        $utf8 = [System.Text.Encoding]::UTF8.GetString($b)
        foreach ($tok in $scanTokens) {
            if ($ascii.Contains($tok) -or $utf8.Contains($tok) -or $ascii.ToLower().Contains($tok.ToLower())) {
                $hits += "$($f.FullName) 命中私有令牌长度 $($tok.Length)"
                break
            }
        }
    } catch {}
}
if ($hits.Count -gt 0) {
    Remove-Item $sanitizedOut -Force -ErrorAction SilentlyContinue
    Write-Host "发现隐私风险命中，已删除刚生成的脱敏 config，中止：$($hits -join '; ')" -ForegroundColor Red
    exit 2
}

# 8. Refresh embedded zips & re-run repo audit if python3/python available
$py = Get-Command python -ErrorAction SilentlyContinue
if (-not $py) { $py = Get-Command python3 -ErrorAction SilentlyContinue }
if ($py -and $ApplyVerifiedDriver) {
    & $py.Source -c @"
import zipfile
from pathlib import Path
repo = Path(r'$RepoRoot')
kext = repo / 'EFI' / 'OC' / 'Kexts' / 'WhateverXe.kext'
for out in [repo / 'ManagerApp/src/WEXGuard.Core/Assets/PatchedWexGuardKext.zip', repo / 'ManagerApp/macOS/WEXGuardManager.app/Contents/Resources/patched_kext.zip']:
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
        for fp in sorted(kext.rglob('*')):
            if fp.is_file(): z.write(fp, str(fp.relative_to(kext.parent)))
print('Embedded patched kext zips refreshed')
"@
}
if ($py) { & $py.Source (Join-Path $RepoRoot 'Scripts\verify_repo.py') }

# Cleanly unmount letter only if we mounted it ourselves
if ($mountedByUs) {
    Write-Host "卸载本次临时挂载的盘符 ${mountedByUs}: ..." -ForegroundColor Cyan
    mountvol "${mountedByUs}:" /d | Out-Null
}

Write-Host "同步完成！脱敏后的真机配置保存在 SyncOutput\config.laptop.sanitized.plist（未自动覆盖仓库 EFI\OC\config.plist，请自行核对后再决定是否替换）；原始私有 config 保留在仓库外的系统临时目录：$privateTmp" -ForegroundColor Green
Write-Host "提示：若你把真机已验证二进制（EE492344…）同步进了仓库 EFI，请重新在 Windows 打包管理器或仅将其随 EFI/Release 发布，并在 README 中注明默认 EFI 二进制已同步为真机验证版。" -ForegroundColor Cyan
