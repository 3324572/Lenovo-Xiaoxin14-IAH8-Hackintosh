using System.IO.Compression;
using System.Reflection;
using System.Xml.Linq;

namespace WEXGuard.Core;

public static class InstallService
{
    public const string Official090Sha256 = "3F5AF800B8DAB5B435E56DA0BFDCE9F4DCF39CC117DDB330107904F715948989";
    public const string VerifiedLaptopSha256 = "EE492344FFC836F64EC9A0380E3A2544BA61D38C9E0A98134F3BC0130DFD080D";
    public const string BuiltinPatchedSha256 = "2C2C65CD7578E5985AF3C8D73329A806092C16D1B8CC0FD4EEE9BD219455A282";

    public static string KnownHashLabel(string sha)
    {
        string s = sha.ToUpperInvariant();
        if (s == VerifiedLaptopSha256) return "笔记本真机已验证成功版（EE492344…）";
        if (s == Official090Sha256) return "官方原版 WhateverXe 0.9.0（3f5af800…，一键回退用）";
        if (s == BuiltinPatchedSha256) return "云电脑同源重写交叉编译补丁版（2c2c65cd…，已通过单元与预链接模拟验证，本二进制哈希待真机复测）";
        return "自定义驱动二进制（不在仓库已知哈希表内）";
    }

    public static string? FindManifestResource(string name)
    {
        var asm = typeof(InstallService).Assembly;
        return asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(name, StringComparison.OrdinalIgnoreCase));
    }

    public static string ExtractEmbeddedZip(string resourceName, string destDir)
    {
        string? res = FindManifestResource(resourceName) ?? throw new InvalidOperationException($"内嵌资源缺失: {resourceName}");
        Directory.CreateDirectory(destDir);
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res)!;
        using var za = new ZipArchive(s, ZipArchiveMode.Read);
        string fullDest = Path.GetFullPath(destDir) + Path.DirectorySeparatorChar;
        foreach (var entry in za.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            string target = Path.GetFullPath(Path.Combine(destDir, entry.FullName));
            if (!target.StartsWith(fullDest, StringComparison.Ordinal)) throw new IOException("压缩包包含非法路径");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, true);
        }
        return destDir;
    }

    public static string FindWexKextUnder(string rootDir)
    {
        if (Directory.Exists(rootDir) && rootDir.EndsWith(".kext", StringComparison.OrdinalIgnoreCase))
            return rootDir;
        foreach (var d in Directory.GetDirectories(rootDir, "*.kext", SearchOption.AllDirectories).OrderBy(x => x))
        {
            var ip = Path.Combine(d, "Contents", "Info.plist");
            if (!File.Exists(ip)) continue;
            try
            {
                if (PlistHelper.GetString(PlistHelper.RootDict(PlistHelper.LoadXml(ip)), "CFBundleIdentifier") == "org.b00t0x.WhateverXe")
                    return d;
            }
            catch { }
        }
        throw new DirectoryNotFoundException($"未在 {rootDir} 找到 WhateverXe.kext");
    }

    public static void VerifyMachOBinary(string exePath)
    {
        if (!File.Exists(exePath)) throw new FileNotFoundException("找不到驱动二进制", exePath);
        var fi = new FileInfo(exePath);
        if (fi.Length < 4096) throw new InvalidDataException($"驱动二进制体积异常（仅 {fi.Length} 字节，正常约 1.8MB）");
        byte[] h = new byte[4];
        using (var fs = File.OpenRead(exePath)) { if (fs.Read(h, 0, 4) != 4) throw new InvalidDataException("无法读取驱动文件头"); }
        bool magic = (h[0] == 0xCF && h[1] == 0xFA && h[2] == 0xED && h[3] == 0xFE) ||
                     (h[0] == 0xCE && h[1] == 0xFA && h[2] == 0xED && h[3] == 0xFE) ||
                     (h[0] == 0xCA && h[1] == 0xFE && h[2] == 0xBA && h[3] == 0xBE);
        if (!magic) throw new InvalidDataException("驱动文件不是有效的 Mach-O 二进制（魔数不符）");
    }

    public static void VerifyWexKext(string kextDir, string? expectedSha256 = null)
    {
        var ip = Path.Combine(kextDir, "Contents", "Info.plist");
        if (!File.Exists(ip)) throw new InvalidDataException($"驱动缺少 Contents/Info.plist: {kextDir}");
        var root = PlistHelper.RootDict(PlistHelper.LoadXml(ip));
        string? bid = PlistHelper.GetString(root, "CFBundleIdentifier");
        if (bid != "org.b00t0x.WhateverXe")
            throw new InvalidDataException($"驱动 Bundle Identifier 不是 org.b00t0x.WhateverXe（实际: {bid}），已拒绝写入显卡驱动目录");
        string? exec = PlistHelper.GetString(root, "CFBundleExecutable") ?? "WhateverXe";
        string exe = Path.Combine(kextDir, "Contents", "MacOS", exec);
        VerifyMachOBinary(exe);
        if (expectedSha256 != null)
        {
            string actual = BackupService.Sha256File(exe);
            if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"驱动二进制哈希不符（期望 {expectedSha256[..16]}…，实际 {actual[..16]}…），已中止");
        }
    }

    public static List<(string Path, string Sha256, string Label, long Bytes)> ProbeCandidateDrivers(IEnumerable<string> paths)
    {
        var result = new List<(string, string, string, long)>();
        var seenSha = new HashSet<string>();
        foreach (var p in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!File.Exists(p)) continue;
                VerifyMachOBinary(p);
                string sha = BackupService.Sha256File(p);
                if (!seenSha.Add(sha)) continue;
                result.Add((p, sha, KnownHashLabel(sha), new FileInfo(p).Length));
            }
            catch { }
        }
        // Verified laptop binary first, then official, then other
        return result.OrderByDescending(r => r.Item2 == VerifiedLaptopSha256)
                     .ThenByDescending(r => r.Item2 == Official090Sha256)
                     .ToList();
    }

    private static void EnsureGate(HardwareProfile profile)
    {
        var g = HardwareGate.EvaluateWindows(profile);
        if (!g.Allowed)
            throw new HardwareMismatchException("硬件强校验未通过，已拒绝执行任何写盘操作：\n- " + string.Join("\n- ", g.Failures));
    }

    private static InstallOutcome SwapKextInOc(string ocDir, string payloadKextDir, string backupRoot, string expectedSha)
    {
        string kextsDir = Path.Combine(ocDir, "Kexts");
        Directory.CreateDirectory(kextsDir);
        string staged = Path.Combine(kextsDir, ".wex-new-" + Guid.NewGuid().ToString("N")[..8]);
        BackupService.CopyDirectory(payloadKextDir, staged);
        string stagedSha = BackupService.Sha256File(Path.Combine(staged, "Contents", "MacOS", "WhateverXe"));
        if (stagedSha != expectedSha) throw new IOException("暂存副本哈希不一致，中止写入");

        string finalKext = Path.Combine(kextsDir, "WhateverXe.kext");
        string prevKext = Path.Combine(kextsDir, ".wex-prev-" + Guid.NewGuid().ToString("N")[..8]);
        bool hadOld = Directory.Exists(finalKext);
        if (hadOld) Directory.Move(finalKext, prevKext);
        try
        {
            Directory.Move(staged, finalKext);
            VerifyWexKext(finalKext, expectedSha);
        }
        catch
        {
            if (!Directory.Exists(finalKext) && hadOld && Directory.Exists(prevKext))
                Directory.Move(prevKext, finalKext);
            throw;
        }
        if (Directory.Exists(prevKext)) { try { Directory.Delete(prevKext, true); } catch { } }
        string installedSha = BackupService.Sha256File(Path.Combine(finalKext, "Contents", "MacOS", "WhateverXe"));
        return new InstallOutcome
        {
            BinarySha256 = installedSha,
            Label = KnownHashLabel(installedSha),
            AffectedFiles = 1
        };
    }

    public static InstallOutcome InstallKext(HardwareProfile profile, string targetOcPathOrRoot, string payloadKextDir, string backupRootDir, string? expectedSha256 = null, string? sourceDescription = null)
    {
        EnsureGate(profile); // Business-layer hardware lock: cannot be bypassed by caller
        string ocDir = OcPaths.ResolveOcDirectory(targetOcPathOrRoot);
        VerifyWexKext(payloadKextDir, expectedSha256);
        string payloadSha = BackupService.Sha256File(Path.Combine(payloadKextDir, "Contents", "MacOS", "WhateverXe"));
        PlistHelper.ValidateWhateverXeForInstall(Path.Combine(ocDir, "config.plist"));

        // Full OC backup BEFORE touching target; verifies backup hashes itself.
        string backupDir = BackupService.CreateBackup(ocDir, backupRootDir);
        InstallOutcome outcome = SwapKextInOc(ocDir, payloadKextDir, backupRootDir, payloadSha);
        outcome.BackupDir = backupDir;
        outcome.Message = $"驱动替换成功并复核哈希一致。\n来源: {sourceDescription ?? "自定义 kext"}\n身份: {outcome.Label}\n完整 OC 备份位置: {backupDir}\n未改动本机 config.plist 序列号、ACPI 或其它 kext。";
        return outcome;
    }

    public static InstallOutcome InstallBuiltinPatched(HardwareProfile profile, string targetOcPathOrRoot, string backupRootDir)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "wex-builtin-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ExtractEmbeddedZip("PatchedWexGuardKext.zip", tmp);
            string kext = FindWexKextUnder(tmp);
            string sha = BackupService.Sha256File(Path.Combine(kext, "Contents", "MacOS", "WhateverXe"));
            if (!sha.Equals(BuiltinPatchedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("内置补丁驱动哈希与构建记录不一致，已拒绝安装");
            return InstallKext(profile, targetOcPathOrRoot, kext, backupRootDir, sha, "应用内置补丁驱动（云电脑交叉编译版）");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    public static InstallOutcome InstallOfficialRollback(HardwareProfile profile, string targetOcPathOrRoot, string backupRootDir)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "wex-official-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ExtractEmbeddedZip("OfficialWhateverXe090.zip", tmp);
            string kext = FindWexKextUnder(tmp);
            return InstallKext(profile, targetOcPathOrRoot, kext, backupRootDir, Official090Sha256, "应用内嵌官方原版 0.9.0 一键回退");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    public static InstallOutcome InstallCustomBinaryAsKext(HardwareProfile profile, string targetOcPathOrRoot, string binaryPath, string backupRootDir)
    {
        VerifyMachOBinary(binaryPath); // check before building bundle
        string tmp = Path.Combine(Path.GetTempPath(), "wex-custom-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ExtractEmbeddedZip("OfficialWhateverXe090.zip", tmp);
            string kext = FindWexKextUnder(tmp);
            File.Copy(binaryPath, Path.Combine(kext, "Contents", "MacOS", "WhateverXe"), true);
            return InstallKext(profile, targetOcPathOrRoot, kext, backupRootDir, null, $"导入外部二进制 {Path.GetFileName(binaryPath)}");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    public static InstallOutcome InstallCustomKextFolder(HardwareProfile profile, string targetOcPathOrRoot, string kextFolder, string backupRootDir)
    {
        string kext = kextFolder.EndsWith(".kext", StringComparison.OrdinalIgnoreCase) ? kextFolder : FindWexKextUnder(kextFolder);
        return InstallKext(profile, targetOcPathOrRoot, kext, backupRootDir, null, $"导入外部 kext 目录 {kextFolder}");
    }

    public static InstallOutcome RollbackToBackup(HardwareProfile profile, string targetOcPathOrRoot, string backupDir)
    {
        EnsureGate(profile);
        string ocDir = OcPaths.ResolveOcDirectory(targetOcPathOrRoot);
        if (!File.Exists(Path.Combine(ocDir, "OpenCore.efi")))
            throw new FileNotFoundException("目标 OC 目录缺少 OpenCore.efi，拒绝覆盖");
        var manifest = System.Text.Json.JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(Path.Combine(backupDir, "manifest.json")))!;
        string targetParent = Path.GetDirectoryName(ocDir)!;
        string staged = Path.Combine(targetParent, ".OC-restoring-" + Guid.NewGuid().ToString("N")[..8]);
        BackupService.CopyDirectory(Path.Combine(backupDir, "OC"), staged);
        BackupService.VerifyAgainstManifest(staged, manifest);

        string prev = Path.Combine(targetParent, ".OC-before-restore-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.Move(ocDir, prev);
        try
        {
            Directory.Move(staged, ocDir);
            BackupService.VerifyAgainstManifest(ocDir, manifest);
        }
        catch
        {
            if (!Directory.Exists(ocDir) && Directory.Exists(prev)) Directory.Move(prev, ocDir);
            throw;
        }
        if (Directory.Exists(prev)) { try { Directory.Delete(prev, true); } catch { } }
        return new InstallOutcome
        {
            BackupDir = backupDir,
            BinarySha256 = BackupService.Sha256File(Path.Combine(ocDir, "Kexts", "WhateverXe.kext", "Contents", "MacOS", "WhateverXe")),
            Label = "备份回退",
            AffectedFiles = manifest.FileCount,
            Message = $"已从备份恢复整个 OC 目录（{manifest.FileCount} 个文件全部 SHA-256 复核通过）。\n使用的备份: {backupDir}"
        };
    }

    public static InstallOutcome ApplyGeneratedSerialsLocally(HardwareProfile profile, string targetOcPathOrRoot, string backupRootDir)
    {
        EnsureGate(profile);
        string ocDir = OcPaths.ResolveOcDirectory(targetOcPathOrRoot);
        PlistHelper.LoadXml(Path.Combine(ocDir, "config.plist"));
        string backupDir = BackupService.CreateBackup(ocDir, backupRootDir);
        var s = SerialGenerator.GenerateMacBookPro16_2();
        PlistHelper.WriteGeneratedSerials(Path.Combine(ocDir, "config.plist"), s);
        // Verify back
        var doc = PlistHelper.LoadXml(Path.Combine(ocDir, "config.plist"));
        var gen = PlistHelper.ChildValue(PlistHelper.ChildValue(PlistHelper.RootDict(doc), "PlatformInfo")!, "Generic")!;
        if (PlistHelper.GetString(gen, "MLB") != s.MLB || PlistHelper.GetString(gen, "SystemSerialNumber") != s.Serial)
            throw new IOException("序列号写入回读校验失败（可从自动备份恢复）");
        return new InstallOutcome
        {
            BackupDir = backupDir,
            Label = "本地生成 SMBIOS 序列号",
            AffectedFiles = 1,
            Message = $"已仅在本机 config.plist 写入新序列号（未访问任何网络），写前备份: {backupDir}\nMLB = {s.MLB}\nSystemSerialNumber = {s.Serial}\nSystemUUID = {s.UUID}\nROM = {Convert.ToHexString(s.ROM)}"
        };
    }
}
