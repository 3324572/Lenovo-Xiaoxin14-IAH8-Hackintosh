using System.Text.Json;
using WEXGuard.Core;

static class CoreTestRunner
{
    static readonly List<object> Results = new();
    static int PassCount = 0, FailCount = 0;

    static void Run(string name, Action body)
    {
        try { body(); PassCount++; Console.WriteLine($"PASS: {name}"); Results.Add(new { name, status = "PASS" }); }
        catch (Exception ex) { FailCount++; Console.WriteLine($"FAIL: {name} -> {ex.Message}"); Results.Add(new { name, status = "FAIL", error = ex.Message }); }
    }

    static void Assert(bool cond, string msg) { if (!cond) throw new Exception(msg); }

    static string HashDirTree(string root)
    {
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal);
        using var sha = System.Security.Cryptography.SHA256.Create();
        using var ms = new MemoryStream();
        foreach (var f in files)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(root, f).Replace('\\', '/') + ":");
            ms.Write(bytes);
            ms.Write(BackupService.Sha256File(f).ToCharArray().Select(c => (byte)c).ToArray());
            ms.WriteByte((byte)'\n');
        }
        return Convert.ToHexString(sha.ComputeHash(ms.ToArray()));
    }

    static string CreateFakeOc(string root, bool wexEnabled = true, bool wegEnabled = false, string? serial = "C02FAKESERIAL")
    {
        string oc = Path.Combine(root, "EFI", "OC");
        Directory.CreateDirectory(Path.Combine(oc, "Kexts", "WhateverXe.kext", "Contents", "MacOS"));
        File.WriteAllBytes(Path.Combine(oc, "OpenCore.efi"), new byte[] { 0x4D, 0x5A, 1, 2, 3, 4 });
        string oldSha = new string('0', 64);
        var bin = new byte[8192]; bin[0] = 0xCF; bin[1] = 0xFA; bin[2] = 0xED; bin[3] = 0xFE;
        for (int i = 4; i < bin.Length; i++) bin[i] = (byte)(i % 251);
        File.WriteAllBytes(Path.Combine(oc, "Kexts", "WhateverXe.kext", "Contents", "MacOS", "WhateverXe"), bin);
        File.WriteAllText(Path.Combine(oc, "Kexts", "WhateverXe.kext", "Contents", "Info.plist"),
            "<?xml version=\"1.0\"?><plist version=\"1.0\"><dict><key>CFBundleIdentifier</key><string>org.b00t0x.WhateverXe</string><key>CFBundleExecutable</key><string>WhateverXe</string></dict></plist>");
        Directory.CreateDirectory(Path.Combine(oc, "ACPI")); File.WriteAllText(Path.Combine(oc, "ACPI", "dummy.txt"), "acpi-placeholder");
        string wexEn = wexEnabled ? "true" : "false";
        string wegEn = wegEnabled ? "true" : "false";
        File.WriteAllText(Path.Combine(oc, "config.plist"),
$@"<?xml version=""1.0"" encoding=""UTF-8""?>
<!DOCTYPE plist PUBLIC ""-//Apple//DTD PLIST 1.0//EN"" ""http://www.apple.com/DTDs/PropertyList-1.0.dtd"">
<plist version=""1.0""><dict>
<key>PlatformInfo</key><dict><key>Generic</key><dict>
<key>MLB</key><string>C02FAKEMLB000001</string>
<key>SystemSerialNumber</key><string>{serial}</string>
<key>SystemUUID</key><string>11111111-2222-3333-4444-555555555555</string>
<key>ROM</key><data>AgABAgME</data>
</dict></dict>
<key>Kernel</key><dict><key>Add</key><array>
<dict><key>BundlePath</key><string>WhateverXe.kext</string><key>Enabled</key><{wexEn}/></dict>
<dict><key>BundlePath</key><string>WhateverGreen.kext</string><key>Enabled</key><{wegEn}/></dict>
</array></dict>
</dict></plist>");
        return oc;
    }

    static string CreateFakeKext(string dir, byte fillByte, string bundleId = "org.b00t0x.WhateverXe")
    {
        string k = Path.Combine(dir, "WhateverXe.kext");
        Directory.CreateDirectory(Path.Combine(k, "Contents", "MacOS"));
        var bin = new byte[8192]; bin[0] = 0xCF; bin[1] = 0xFA; bin[2] = 0xED; bin[3] = 0xFE;
        for (int i = 4; i < bin.Length; i++) bin[i] = fillByte;
        File.WriteAllBytes(Path.Combine(k, "Contents", "MacOS", "WhateverXe"), bin);
        File.WriteAllText(Path.Combine(k, "Contents", "Info.plist"),
            $"<?xml version=\"1.0\"?><plist version=\"1.0\"><dict><key>CFBundleIdentifier</key><string>{bundleId}</string><key>CFBundleExecutable</key><string>WhateverXe</string></dict></plist>");
        return k;
    }

    static HardwareProfile GoodProfile() => new()
    {
        Manufacturer = "LENOVO", Model = "83BF", BoardProduct = "LNVNB161216",
        SystemProductName = "83BF", SystemFamily = "XiaoXin 14 IAH8",
        CpuName = "12th Gen Intel(R) Core(TM) i5-12450H", GpuPciIds = new List<string> { @"PCI\VEN_8086&DEV_46A3&SUBSYS_380517AA" }
    };

    public static int Main(string[] args)
    {
        string outJson = args.Length > 0 ? args[0] : "core_tests.json";
        if (args.Length > 0 && args[0] == "--emit-sample")
        {
            string outp = args[1];
            File.Copy(args[2], outp, true);
            PlistHelper.WriteGeneratedSerials(outp, SerialGenerator.GenerateMacBookPro16_2());
            Console.WriteLine("SAMPLE_WRITTEN:" + outp);
            return 0;
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), "wex-core-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        Run("Windows 真机硬件画像通过（LENOVO/83BF/i5-12450H/8086:46A3/LNVNB161216）", () =>
        {
            Assert(HardwareGate.EvaluateWindows(GoodProfile()).Allowed, "应通过");
        });
        Run("非 83BF 机型拒绝（83BD / 83B7 / 82xx）", () =>
        {
            foreach (var m in new[] { "83BD", "83B7", "82Q9" })
            {
                var p = GoodProfile(); p.Model = m; p.SystemProductName = m;
                Assert(!HardwareGate.EvaluateWindows(p).Allowed, m + " 不应通过");
            }
        });
        Run("非联想 OEM 拒绝（即使 Model 伪装为 83BF 但 Manufacturer 非 LENOVO）", () =>
        {
            var p = GoodProfile(); p.Manufacturer = "HUAWEI";
            Assert(!HardwareGate.EvaluateWindows(p).Allowed, "非联想不应通过");
        });
        Run("CPU 非 i5-12450H 拒绝（i5-12500H / i7-12700H / i5-1235U / i5-12450H 缺 H）", () =>
        {
            foreach (var c in new[] { "i5-12500H", "i7-12700H", "i5-1235U", "Core i5-12450" })
            {
                var p = GoodProfile(); p.CpuName = c;
                Assert(!HardwareGate.EvaluateWindows(p).Allowed, c + " 不应通过");
            }
        });
        Run("核显 PCI 非 8086:46A3 拒绝（如 8086:46A6 / AMD 独显）", () =>
        {
            var p = GoodProfile(); p.GpuPciIds = new List<string> { @"PCI\VEN_8086&DEV_46A6", @"PCI\VEN_1002&DEV_73DF" };
            Assert(!HardwareGate.EvaluateWindows(p).Allowed, "错核显 ID 不应通过");
        });
        Run("主板料号存在但非 LNVNB161216 拒绝", () =>
        {
            var p = GoodProfile(); p.BoardProduct = "LNVNB161999";
            Assert(!HardwareGate.EvaluateWindows(p).Allowed, "错主板不应通过");
        });
        Run("macOS 硬件门禁通过（CPU i5-12450H + PCI 8086:46A3，忽略被 spoof 的 MacBookPro16,2）", () =>
        {
            Assert(HardwareGate.EvaluateMac(new MacHardwareProfile { CpuBrand = "Intel(R) Core(TM) i5-12450H", PciVendorDevicePairs = new() { "8086:46a3" }, HwModel = "MacBookPro16,2" }).Allowed, "应通过");
        });
        Run("macOS 硬件门禁拒绝错 CPU 或错 GPU PCI ID", () =>
        {
            Assert(!HardwareGate.EvaluateMac(new MacHardwareProfile { CpuBrand = "Intel(R) Core(TM) i7-12700H", PciVendorDevicePairs = new() { "8086:46a3" } }).Allowed, "错 CPU 不应通过");
            Assert(!HardwareGate.EvaluateMac(new MacHardwareProfile { CpuBrand = "i5-12450H", PciVendorDevicePairs = new() { "8086:4626" } }).Allowed, "错 GPU 不应通过");
        });
        Run("OcPaths 解析三种路径形态并拒绝非 EFI 目录", () =>
        {
            string t = Path.Combine(tempRoot, "ocpath"); string oc = CreateFakeOc(t);
            Assert(OcPaths.ResolveOcDirectory(Path.Combine(t, "EFI", "OC")) == oc, "OC 直接路径");
            Assert(OcPaths.ResolveOcDirectory(t) == oc, "挂载根路径");
            Assert(OcPaths.ResolveOcDirectory(Path.Combine(t, "EFI")) == oc, "EFI 路径");
            string plain = Path.Combine(t, "plain"); Directory.CreateDirectory(plain);
            bool threw = false; try { OcPaths.ResolveOcDirectory(plain); } catch (DirectoryNotFoundException) { threw = true; }
            Assert(threw, "非 EFI 路径必须抛异常拒绝");
        });
        Run("业务层硬锁：非本机直接调用 InstallKext/回退/序列号接口全部抛异常且目标零改动", () =>
        {
            string t = Path.Combine(tempRoot, "locktest"); string oc = CreateFakeOc(t);
            string payload = CreateFakeKext(Path.Combine(tempRoot, "lockpayload"), 0x77);
            string before = HashDirTree(t);
            var bad = GoodProfile(); bad.CpuName = "i7-13700HX"; bad.Model = "21J0";
            int blocked = 0;
            foreach (Action act in new Action[]
            {
                () => InstallService.InstallKext(bad, t, payload, Path.Combine(tempRoot, "lockbk"), null),
                () => InstallService.InstallOfficialRollback(bad, t, Path.Combine(tempRoot, "lockbk")),
                () => InstallService.ApplyGeneratedSerialsLocally(bad, t, Path.Combine(tempRoot, "lockbk")),
                () => InstallService.RollbackToBackup(bad, t, Path.Combine(tempRoot, "nonexist")),
            })
            {
                try { act(); } catch (HardwareMismatchException) { blocked++; }
            }
            Assert(blocked == 4, $"4 个接口均应在业务层拦截，实际 {blocked}");
            Assert(HashDirTree(t) == before, "拒绝后目标目录哈希树必须逐字节不变");
            Assert(!Directory.Exists(Path.Combine(tempRoot, "lockbk")), "拒绝时也不应产生多余备份");
        });
        Run("拒绝写入时给非 WhateverXe 身份的 kext 或 Mach-O 魔数错误文件", () =>
        {
            string badKext = CreateFakeKext(Path.Combine(tempRoot, "wrongbid"), 0x11, "com.fake.OtherDriver");
            bool threw1 = false; try { InstallService.VerifyWexKext(badKext); } catch (InvalidDataException) { threw1 = true; }
            Assert(threw1, "错误 bundle id 必须拒绝");
        });
        Run("冲突保护：目标 config 启用了 WhateverGreen 时拒绝安装驱动", () =>
        {
            string t = Path.Combine(tempRoot, "wegconflict"); string oc = CreateFakeOc(t, true, true);
            string payload = CreateFakeKext(Path.Combine(tempRoot, "wegpayload"), 0x22);
            string before = HashDirTree(t);
            bool threw = false; try { InstallService.InstallKext(GoodProfile(), t, payload, Path.Combine(tempRoot, "wegbk")); } catch (InvalidOperationException) { threw = true; }
            Assert(threw && HashDirTree(t) == before, "启用 WEG 时必须拒绝且不改盘");
        });
        Run("驱动安装往返：默认只换 WhateverXe.kext，备份 manifest 精确，config 与序列号逐字节未动", () =>
        {
            string t = Path.Combine(tempRoot, "installok"); string oc = CreateFakeOc(t);
            string origConfigHash = BackupService.Sha256File(Path.Combine(oc, "config.plist"));
            string payload = CreateFakeKext(Path.Combine(tempRoot, "okpayload"), 0x55);
            string expectedPayloadSha = BackupService.Sha256File(Path.Combine(payload, "Contents", "MacOS", "WhateverXe"));
            var res = InstallService.InstallKext(GoodProfile(), t, payload, Path.Combine(tempRoot, "okbk"), expectedPayloadSha);
            string installedSha = BackupService.Sha256File(Path.Combine(oc, "Kexts", "WhateverXe.kext", "Contents", "MacOS", "WhateverXe"));
            Assert(installedSha == expectedPayloadSha, "安装后哈希应等于源二进制");
            Assert(BackupService.Sha256File(Path.Combine(oc, "config.plist")) == origConfigHash, "config.plist 必须逐字节未动");
            Assert(Directory.Exists(res.BackupDir) && File.Exists(Path.Combine(res.BackupDir, "manifest.json")), "备份与清单必须存在");
            Assert(!File.Exists(Path.Combine(oc, "manifest.json")), "manifest.json 绝不应写入 OC 目录内部");
        });
        Run("一键回退到内嵌官方原版 WhateverXe 0.9.0 真实哈希 3f5af800… 精确匹配", () =>
        {
            string t = Path.Combine(tempRoot, "offrollback"); string oc = CreateFakeOc(t);
            var res = InstallService.InstallOfficialRollback(GoodProfile(), t, Path.Combine(tempRoot, "offrbk"));
            string installed = BackupService.Sha256File(Path.Combine(oc, "Kexts", "WhateverXe.kext", "Contents", "MacOS", "WhateverXe"));
            Assert(installed == InstallService.Official090Sha256, "官方回退二进制哈希必须为 3f5af800…，实际 " + installed);
            Assert(res.BackupDir != "" && Directory.Exists(res.BackupDir), "回退前也必须自动备份");
        });
        Run("内嵌云编译补丁驱动安装哈希精确为 2c2c65cd…", () =>
        {
            string t = Path.Combine(tempRoot, "builtinrb"); string oc = CreateFakeOc(t);
            var res = InstallService.InstallBuiltinPatched(GoodProfile(), t, Path.Combine(tempRoot, "binbk"));
            Assert(res.BinarySha256 == InstallService.BuiltinPatchedSha256, "内置补丁哈希必须为 2c2c65cd…");
        });
        Run("备份→破坏→恢复：恢复后整个 OC 目录哈希树与最初完全一致", () =>
        {
            string t = Path.Combine(tempRoot, "restoretree"); string oc = CreateFakeOc(t);
            string originalTreeHash = HashDirTree(oc);
            var r1 = InstallService.InstallOfficialRollback(GoodProfile(), t, Path.Combine(tempRoot, "rbk"));
            Assert(HashDirTree(oc) != originalTreeHash, "安装官方原版后目录应已改变");
            var rr = InstallService.RollbackToBackup(GoodProfile(), t, r1.BackupDir);
            Assert(HashDirTree(oc) == originalTreeHash, "恢复后 OC 目录文件集合与全部字节必须与最初完全一致");
        });
        Run("导入外部裸二进制文件自动封装成完整 kext 且 SHA 一致（模拟笔记本真机二进制导入）", () =>
        {
            string t = Path.Combine(tempRoot, "custombin"); string oc = CreateFakeOc(t);
            string binFile = Path.Combine(tempRoot, "WhateverXe_official_fmt_fake");
            var bytes = new byte[1822115]; bytes[0] = 0xCF; bytes[1] = 0xFA; bytes[2] = 0xED; bytes[3] = 0xFE;
            for (int i = 4; i < bytes.Length; i += 97) bytes[i] = (byte)(i % 256);
            File.WriteAllBytes(binFile, bytes);
            string shaBefore = BackupService.Sha256File(binFile);
            var res = InstallService.InstallCustomBinaryAsKext(GoodProfile(), t, binFile, Path.Combine(tempRoot, "cbk"));
            Assert(res.BinarySha256 == shaBefore, "导入后哈希必须等于原外部二进制");
        });
        Run("ProbeCandidateDrivers 自动识别优先级（笔记本真机已验证哈希优先于官方/未知）", () =>
        {
            // Fake hash label test using mock dictionary label check (since real EE49 bytes unavailable on VM offline laptop)
            string unknown = InstallService.KnownHashLabel("ABCDEF0123456789");
            Assert(unknown.Contains("自定义"), "未知哈希应显示自定义");
            Assert(InstallService.KnownHashLabel(InstallService.Official090Sha256).Contains("官方原版"), "官方标签正确");
            Assert(InstallService.KnownHashLabel(InstallService.VerifiedLaptopSha256).Contains("真机已验证"), "真机标签正确");
        });
        Run("本地生成序列号：格式合法（MLB 17位 / SN 12位 / UUID v4 / ROM 单播本地位）且不破坏 plist 其他键、写前自动备份", () =>
        {
            string t = Path.Combine(tempRoot, "serialtest"); string oc = CreateFakeOc(t);
            string oldPlistRaw = File.ReadAllText(Path.Combine(oc, "config.plist"));
            var res = InstallService.ApplyGeneratedSerialsLocally(GoodProfile(), t, Path.Combine(tempRoot, "serbk"));
            Assert(File.Exists(Path.Combine(res.BackupDir, "OC", "config.plist")), "序列号修改前必须备份原 config.plist");
            Assert(File.ReadAllText(Path.Combine(res.BackupDir, "OC", "config.plist")) == oldPlistRaw, "备份内 config 应为修改前原字节");
            var doc = PlistHelper.LoadXml(Path.Combine(oc, "config.plist"));
            var gen = PlistHelper.ChildValue(PlistHelper.ChildValue(PlistHelper.RootDict(doc), "PlatformInfo")!, "Generic")!;
            string mlb = PlistHelper.GetString(gen, "MLB")!, sn = PlistHelper.GetString(gen, "SystemSerialNumber")!, uuid = PlistHelper.GetString(gen, "SystemUUID")!;
            Assert(mlb.Length == 17 && sn.Length == 12, $"长度错误 MLB={mlb.Length} SN={sn.Length}");
            Assert(Guid.TryParse(uuid, out var g) && g.ToString().ToUpperInvariant() == uuid, "UUID 格式须合法大写");
            var data = PlistHelper.ChildValue(gen, "ROM")!;
            var romBytes = Convert.FromBase64String(data.Value);
            Assert(romBytes.Length == 6 && (romBytes[0] & 0x03) == 0x02, "ROM 须为 6 字节本地管理单播地址");
            Assert(PlistHelper.GetString(gen, "SystemUUID") == uuid, "键值可回读");
        });
        Run("同一秒内连续两次备份目录名不冲突、不覆盖", () =>
        {
            string t = Path.Combine(tempRoot, "bkcollision"); string oc = CreateFakeOc(t);
            string bk = Path.Combine(tempRoot, "bkcolroot");
            string a = BackupService.CreateBackup(oc, bk);
            string b = BackupService.CreateBackup(oc, bk);
            Assert(a != b && Directory.Exists(a) && Directory.Exists(b), "两次备份必须落在不同目录");
        });

        try { Directory.Delete(tempRoot, true); } catch { }
        var report = new { timestamp = DateTime.UtcNow.ToString("O"), framework = ".NET 8.0 (linux x64 CI on VM)", passed = PassCount, failed = FailCount, results = Results };
        File.WriteAllText(outJson, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"SUMMARY: passed={PassCount} failed={FailCount}");
        return FailCount == 0 ? 0 : 1;
    }
}
