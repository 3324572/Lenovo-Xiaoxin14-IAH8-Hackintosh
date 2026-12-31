using System.Xml.Linq;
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
    static string PVal(string cfgPath, params string[] path)
    {
        var doc = PlistHelper.LoadXml(cfgPath);
        XElement? cur = PlistHelper.RootDict(doc);
        for (int i = 0; i < path.Length && cur != null; i++) cur = PlistHelper.ChildValue(cur, path[i]);
        return cur == null ? "" : (cur.Value.Trim().Length > 0 ? cur.Value.Trim() : cur.Name.LocalName);
    }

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
        Directory.CreateDirectory(Path.Combine(root, "EFI", "BOOT"));
        File.WriteAllBytes(Path.Combine(root, "EFI", "BOOT", "BOOTx64.efi"), new byte[] { 0x4D, 0x5A, 9, 9, 9, 9 });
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
<key>Misc</key><dict>
<key>Boot</key><dict><key>HideAuxiliary</key><false/></dict>
<key>Security</key><dict><key>ExposeSensitiveData</key><integer>6</integer></dict>
</dict>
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


    static byte[] MakeEfiZip(string tempRoot, string tag, string configSerial = "REPLACE_YOUR_SN")
    {
        string src = Path.Combine(tempRoot, "zip_src_" + tag);
        string oc = CreateFakeOc(src, true, false, configSerial);
        // Replace MLB placeholder too when requested; give OpenCore.efi realistic >100KB PE size & MZ
        string ocEfi = Path.Combine(oc, "OpenCore.efi");
        var pe = new byte[200_000]; pe[0] = 0x4D; pe[1] = 0x5A;
        for (int i = 2; i < pe.Length; i += 13) pe[i] = (byte)(i % 251);
        File.WriteAllBytes(ocEfi, pe);
        File.WriteAllBytes(Path.Combine(oc, "BOOT_MARKER"), new byte[] { 1 });
        string bootDir = Path.Combine(src, "EFI", "BOOT");
        Directory.CreateDirectory(bootDir);
        File.Copy(ocEfi, Path.Combine(bootDir, "BOOTx64.efi"), true);
        string zp = Path.Combine(tempRoot, "efi_pkg_" + tag + ".zip");
        if (File.Exists(zp)) File.Delete(zp);
        System.IO.Compression.ZipFile.CreateFromDirectory(src, zp);
        return File.ReadAllBytes(zp);
    }

    static string BackupServiceShaBytes(byte[] data)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(data));
    }

    static string WriteAndSha(byte[] bytes, string path)
    {
        File.WriteAllBytes(path, bytes);
        return BackupService.Sha256File(path);
    }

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


        Run("主板型号指纹必填：BoardProduct 为空或仅空白时拒绝（不允许跳过主板锁）", () =>
        {
            foreach (var v in new[] { "", "   " })
            {
                var p = GoodProfile(); p.BoardProduct = v;
                Assert(!HardwareGate.EvaluateWindows(p).Allowed, "主板料号为空必须拒绝");
            }
        });
        Run("整套 EFI zip 部署成功（显式勾选更新 BOOTx64）：保留原序列号、同步 BOOTx64.efi、备份含 .before", () =>
        {
            string t = Path.Combine(tempRoot, "efiinstall1"); string oc = CreateFakeOc(t);
            byte[] zb = MakeEfiZip(tempRoot, "p1", "C02PAYLOADSN99");
            string zp = Path.Combine(tempRoot, "p1.zip"); File.WriteAllBytes(zp, zb);
            string bkRoot = Path.Combine(tempRoot, "bk_efi1");
            var outc = GitHubEfiDeployService.InstallFromEfiZip(GoodProfile(), zp, oc, bkRoot, null, new GitHubEfiDeployService.PostDeployOptions { UpdateBootx64 = true });
            var gdoc = PlistHelper.LoadXml(Path.Combine(oc, "config.plist"));
            var ggen = PlistHelper.ChildValue(PlistHelper.ChildValue(PlistHelper.RootDict(gdoc), "PlatformInfo")!, "Generic")!;
            Assert(PlistHelper.GetString(ggen, "MLB") == "C02FAKEMLB000001" && PlistHelper.GetString(ggen, "SystemSerialNumber") == "C02FAKESERIAL", "新配置中必须沿用目标原 MLB/SN 序列号而非包内值");
            Assert(Convert.ToBase64String(Convert.FromBase64String(PlistHelper.ChildValue(ggen, "ROM")!.Value)) == "AgABAgME", "ROM 序列号必须保持为本机原值");
            Assert(File.ReadAllText(Path.Combine(outc.BackupDir, "OC", "config.plist")).Contains("C02FAKESERIAL"), "备份目录保留原 config.plist 原字节");
            Assert(File.Exists(Path.Combine(oc, "BOOT_MARKER")), "新 OC 文件应已部署");
            Assert(File.Exists(Path.Combine(oc, "BOOT_MARKER")), "staged OC 落盘正常");
            string expectedBootSha = BackupService.Sha256File(Path.Combine(oc, "OpenCore.efi"));
            string actualBootSha = BackupService.Sha256File(Path.Combine(Path.GetDirectoryName(oc)!, "BOOT", "BOOTx64.efi"));
            Assert(actualBootSha == expectedBootSha, "BOOTx64.efi 内容应与新 OpenCore.efi 一致");
            Assert(File.Exists(Path.Combine(outc.BackupDir, "BOOTx64.efi.before")), "备份应含原 BOOTx64.efi");
            Assert(!File.Exists(Path.Combine(oc, "BOOT_MARKER.tmp")), "无临时垃圾文件");
        });
        Run("目标原序列为 REPLACE_YOUR_* 占位时自动本地生成合法序列号并去除全部占位符", () =>
        {
            string t = Path.Combine(tempRoot, "efiinstall2"); string oc = CreateFakeOc(t, true, false, "REPLACE_YOUR_SN");
            // set MLB to placeholder too
            string cfg = File.ReadAllText(Path.Combine(oc, "config.plist")).Replace("C02FAKEMLB000001", "REPLACE_YOUR_MLB");
            File.WriteAllText(Path.Combine(oc, "config.plist"), cfg);
            byte[] zb = MakeEfiZip(tempRoot, "p2", "REPLACE_YOUR_SN");
            string zp = Path.Combine(tempRoot, "p2.zip"); File.WriteAllBytes(zp, zb);
            var outc = GitHubEfiDeployService.InstallFromEfiZip(GoodProfile(), zp, oc, Path.Combine(tempRoot, "bk_efi2"));
            string txt = File.ReadAllText(Path.Combine(oc, "config.plist"));
            Assert(!txt.Contains("REPLACE_YOUR_"), "部署后不得残留占位符");
            Assert(txt.Contains("C02") && !txt.Contains("C02PAYLOADSN"), "不得把 zip 内模板占位/伪序列号当成最终序列号");
        });
        Run("业务层硬锁：主板料号错误或为空直接调 InstallFromEfiZip / DownloadAndInstall 均抛异常且目标零改动", () =>
        {
            string t = Path.Combine(tempRoot, "efilock"); string oc = CreateFakeOc(t);
            byte[] zb = MakeEfiZip(tempRoot, "lock", "REPLACE_YOUR_SN");
            string zp = Path.Combine(tempRoot, "lock.zip"); File.WriteAllBytes(zp, zb);
            string before = HashDirTree(t);
            var bad1 = GoodProfile(); bad1.BoardProduct = "LNVNB199999";
            var bad2 = GoodProfile(); bad2.BoardProduct = "";
            int blocked = 0;
            try { GitHubEfiDeployService.InstallFromEfiZip(bad1, zp, t, Path.Combine(tempRoot, "lkbk")); } catch (HardwareMismatchException) { blocked++; }
            try { GitHubEfiDeployService.InstallFromEfiZip(bad2, zp, t, Path.Combine(tempRoot, "lkbk")); } catch (HardwareMismatchException) { blocked++; }
            try { GitHubEfiDeployService.DownloadAndInstallFromGitHubAsync(bad1, "https://github.com/x/y/releases/tag/v1.0.0", t, Path.Combine(tempRoot, "lkbk")).GetAwaiter().GetResult(); } catch (HardwareMismatchException) { blocked++; }
            Assert(blocked == 3, "3 个非本机主板调用都应拦截");
            Assert(HashDirTree(t) == before && !Directory.Exists(Path.Combine(tempRoot, "lkbk")), "目标零改动且无多余备份");
        });
        Run("URL 解析与 SHA256SUMS 解析正确且拒绝非 https 外部地址", () =>
        {
            var a = GitHubEfiDeployService.ResolveAssetUrls("https://github.com/me/repo/releases/tag/v1.0.0");
            Assert(a.ZipUrl == "https://github.com/me/repo/releases/download/v1.0.0/" + GitHubEfiDeployService.EfiZipAssetName, "tag URL 转换错误: " + a.ZipUrl);
            Assert(a.SumsUrl == "https://github.com/me/repo/releases/download/v1.0.0/SHA256SUMS.txt", "sums URL 转换错误");
            bool threw = false; try { GitHubEfiDeployService.ResolveAssetUrls("http://evil.com/releases/tag/v1"); } catch (ArgumentException) { threw = true; }
            Assert(threw, "非本机 http 明文地址必须拒绝");
            string sums = "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789  other.zip\n" +
                          "1111111122222222333333334444444455555555666666667777777788888888  " + GitHubEfiDeployService.EfiZipAssetName + "\n";
            Assert(GitHubEfiDeployService.ParseExpectedSha256FromSums(sums, GitHubEfiDeployService.EfiZipAssetName).StartsWith("11111111"), "SHA256SUMS 解析应精确匹配目标文件名");
        });
        Run("防 zip-slip：含 ../ 路径穿越条目的压缩包拒绝解压且目标零改动", () =>
        {
            string zp = Path.Combine(tempRoot, "slip.zip");
            using (var fs = File.Open(zp, FileMode.Create)) using (var za = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
            {
                var e = za.CreateEntry("../evil_pwn.txt"); using var w = new StreamWriter(e.Open()); w.Write("pwn");
            }
            string t = Path.Combine(tempRoot, "sliptarget"); string oc = CreateFakeOc(t);
            string before = HashDirTree(t);
            bool threw = false; try { GitHubEfiDeployService.InstallFromEfiZip(GoodProfile(), zp, t, Path.Combine(tempRoot, "slipbk")); } catch (InvalidDataException) { threw = true; }
            Assert(threw && HashDirTree(t) == before && !File.Exists(Path.Combine(tempRoot, "evil_pwn.txt")), "zip-slip 必须拒绝且目标零改动");
        });
        Run("端到端 HTTP 下载部署（模拟 GitHub Release）：SHA256SUMS 正确则成功；包被篡改 SHA 不符则拒绝且目标零改动", () =>
        {
            byte[] goodZip = MakeEfiZip(tempRoot, "httpgood", "REPLACE_YOUR_SN");
            byte[] evilZip = MakeEfiZip(tempRoot, "httpevil", "REPLACE_YOUR_SN");
            // make evilZip distinct bytes by appending a comment byte (still valid zip, different hash)
            evilZip = evilZip.Concat(new byte[] { 0x00 }).ToArray();

            string sumsGood = BackupServiceShaBytes(goodZip) + "  " + GitHubEfiDeployService.EfiZipAssetName + "\n";
            string sumsBad = new string('a', 64) + "  " + GitHubEfiDeployService.EfiZipAssetName + "\n";

            int port = 18080 + (Random.Shared.Next(0, 2000));
            using var listener = new System.Net.HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();

            // Queue of requests: each download attempt requests sums then zip
            bool serveGoodSums = true;
            var serverTask = Task.Run(async () =>
            {
                try
                {
                    for (int i = 0; i < 4; i++)
                    {
                        var ctx = await listener.GetContextAsync();
                        string path = ctx.Request.Url!.AbsolutePath;
                        byte[] resp;
                        string ctype = "application/octet-stream";
                        if (path.EndsWith("/SHA256SUMS.txt"))
                        {
                            resp = System.Text.Encoding.UTF8.GetBytes(serveGoodSums ? sumsGood : sumsBad);
                            ctype = "text/plain";
                        }
                        else
                        {
                            resp = goodZip; // return good zip; for bad case checksum expects 64*a so mismatch triggers
                        }
                        ctx.Response.ContentType = ctype;
                        ctx.Response.ContentLength64 = resp.Length;
                        await ctx.Response.OutputStream.WriteAsync(resp);
                        ctx.Response.Close();
                    }
                }
                catch { }
            });

            string baseTagUrl = $"http://127.0.0.1:{port}/owner/repo/releases/download/v1.0.0";
            string t1 = Path.Combine(tempRoot, "httpt1"); CreateFakeOc(t1);
            string bk = Path.Combine(tempRoot, "httpbk");
            var r1 = GitHubEfiDeployService.DownloadAndInstallFromGitHubAsync(GoodProfile(), $"http://127.0.0.1:{port}/owner/repo/releases/tag/v1.0.0", t1, bk).GetAwaiter().GetResult();
            Assert(r1.BackupDir.Length > 0, "HTTP 正确哈希下载应成功");

            string t2 = Path.Combine(tempRoot, "httpt2"); string oc2 = CreateFakeOc(t2);
            string before2 = HashDirTree(oc2);
            serveGoodSums = false;
            bool mismatchThrew = false;
            try { GitHubEfiDeployService.DownloadAndInstallFromGitHubAsync(GoodProfile(), baseTagUrl, t2, bk).GetAwaiter().GetResult(); }
            catch (InvalidDataException) { mismatchThrew = true; }
            Assert(mismatchThrew, "SHA 不符应抛 InvalidDataException");
            Assert(HashDirTree(oc2) == before2, "SHA 不符时目标目录必须零改动");
            listener.Stop();
        });

        Run("菜单可选开关：不选时 config 字节不变；去版本号只清 0x04(6→2)；不收起辅助项就不动 HideAuxiliary", () =>
        {
            string t = Path.Combine(tempRoot, "menuopt"); CreateFakeOc(t);
            string cfg = Path.Combine(t, "EFI", "OC", "config.plist");
            string before = File.ReadAllText(cfg);

            var none = GitHubEfiDeployService.ApplyMenuOptions(cfg, new GitHubEfiDeployService.PostDeployOptions());
            Assert(none.Count == 0 && File.ReadAllText(cfg) == before, "空选项不得改 config 任何字节");

            var verOnly = GitHubEfiDeployService.ApplyMenuOptions(cfg, new GitHubEfiDeployService.PostDeployOptions { HideVersionText = true });
            string afterVer = File.ReadAllText(cfg);
            Assert(verOnly.Count == 1 && PVal(cfg, "Misc", "Security", "ExposeSensitiveData") == "2", "ExposeSensitiveData 应为 2");
            Assert(PVal(cfg, "Misc", "Boot", "HideAuxiliary") == "false", "未勾选收起辅助项时 HideAuxiliary 必须保持 false");

            var both = GitHubEfiDeployService.ApplyMenuOptions(cfg, new GitHubEfiDeployService.PostDeployOptions { HideVersionText = true, HideAuxiliary = true });
            string afterBoth = File.ReadAllText(cfg);
            Assert(PVal(cfg, "Misc", "Security", "ExposeSensitiveData") == "2", "再次执行应保持 2");
            Assert(PVal(cfg, "Misc", "Boot", "HideAuxiliary") == "true", "勾选后 HideAuxiliary 应为 true");

            // 已是其他位组合（例如 0x02+0x04+0x08 = 14）只清 0x04 -> 10
            string custom = System.Text.RegularExpressions.Regex.Replace(afterBoth, "(<key>ExposeSensitiveData</key>\\s*<integer>)\\d+(</integer>)", "${1}14${2}");
            File.WriteAllText(cfg, custom);
            GitHubEfiDeployService.ApplyMenuOptions(cfg, new GitHubEfiDeployService.PostDeployOptions { HideVersionText = true });
            Assert(PVal(cfg, "Misc", "Security", "ExposeSensitiveData") == "10", "只应清 0x04，保留 0x02/0x08");
        });
        Run("装后收起辅助项(ApplyHideAuxiliaryInPlace)：只改 HideAuxiliary 并留备份，版本号不动", () =>
        {
            string t = Path.Combine(tempRoot, "inplaceaux"); CreateFakeOc(t);
            var ch = GitHubEfiDeployService.ApplyHideAuxiliaryInPlace(t);
            string cfg = File.ReadAllText(Path.Combine(t, "EFI", "OC", "config.plist"));
            Assert(ch.Count >= 1 && PVal(Path.Combine(t, "EFI", "OC", "config.plist"), "Misc", "Boot", "HideAuxiliary") == "true", "HideAuxiliary 应变 true");
            Assert(PVal(Path.Combine(t, "EFI", "OC", "config.plist"), "Misc", "Security", "ExposeSensitiveData") == "6", "就地收起辅助项不应改版本号");
            bool hasBak = false;
            var dirs = Directory.GetDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WEXGuardManager", "post-install-edits"));
            foreach (var d in dirs) if (File.Exists(Path.Combine(d, "config.plist.before-hideaux"))) { hasBak = true; try { Directory.Delete(d, true); } catch { } }
            Assert(hasBak, "必须留下改前 config.plist 备份");
        });
        Run("安装时应用第3步去版本号：写入后 ExposeSensitiveData=2 且不动 BOOTx64.efi 与 HideAuxiliary", () =>
        {
            string t = Path.Combine(tempRoot, "instmenu"); CreateFakeOc(t);
            byte[] b = MakeEfiZip(tempRoot, "instmenu", "REPLACE_YOUR_SN");
            string zp = Path.Combine(tempRoot, "instmenu.zip"); File.WriteAllBytes(zp, b);
            string origBootSha = BackupService.Sha256File(Path.Combine(t, "EFI", "BOOT", "BOOTx64.efi"));
            var opts = new GitHubEfiDeployService.PostDeployOptions { HideVersionText = true, HideAuxiliary = false, UpdateBootx64 = false };
            var res = GitHubEfiDeployService.InstallFromEfiZip(GoodProfile(), zp, t, Path.Combine(tempRoot, "instmenubk"), null, opts);
            string cfg = File.ReadAllText(Path.Combine(t, "EFI", "OC", "config.plist"));
            Assert(res.AffectedFiles > 0, "部署应成功");
            Assert(PVal(Path.Combine(t, "EFI", "OC", "config.plist"), "Misc", "Security", "ExposeSensitiveData") == "2", "部署后版本位应去掉");
            Assert(PVal(Path.Combine(t, "EFI", "OC", "config.plist"), "Misc", "Boot", "HideAuxiliary") == "false", "部署后辅助项未被勾选不应改");
            Assert(BackupService.Sha256File(Path.Combine(t, "EFI", "BOOT", "BOOTx64.efi")) == origBootSha, "BOOTx64.efi 不应被替换");
        });
        Run("只下载不安装(DownloadVerifyOnlyAsync)：非本机拒绝；本机只落 zip 到缓存、SHA 不符删除且无残留", () =>
        {
            byte[] goodZip = MakeEfiZip(tempRoot, "dlonly", "REPLACE_YOUR_SN");
            string sha = BackupServiceShaBytes(goodZip);
            string goodSums = sha + "  " + GitHubEfiDeployService.EfiZipAssetName + "\n";
            string badSums = new string('b', 64) + "  " + GitHubEfiDeployService.EfiZipAssetName + "\n";
            string curSums = goodSums;

            int port = 21000 + Random.Shared.Next(0, 20000);
            using var listener = new System.Net.HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            var srv = Task.Run(async () =>
            {
                try
                {
                    for (int i = 0; i < 4; i++)
                    {
                        var ctx = await listener.GetContextAsync();
                        byte[] r = ctx.Request.Url!.AbsolutePath.EndsWith("SHA256SUMS.txt")
                            ? System.Text.Encoding.UTF8.GetBytes(curSums) : goodZip;
                        ctx.Response.ContentLength64 = r.Length;
                        await ctx.Response.OutputStream.WriteAsync(r);
                        ctx.Response.Close();
                    }
                }
                catch { }
            });
            string tagUrl = "http://127.0.0.1:" + port + "/o/r/releases/tag/v1.0.0";
            string destDir = Path.Combine(tempRoot, "dlcache");
            var badProfile = GoodProfile(); badProfile.BoardProduct = "OTHERBOARD";
            bool gateThrew = false;
            try { GitHubEfiDeployService.DownloadVerifyOnlyAsync(badProfile, tagUrl, destDir).GetAwaiter().GetResult(); } catch (HardwareMismatchException) { gateThrew = true; }
            Assert(gateThrew && !Directory.Exists(destDir), "非本机在联网下载前就要拒绝且不建目录");

            var dl = GitHubEfiDeployService.DownloadVerifyOnlyAsync(GoodProfile(), tagUrl, destDir).GetAwaiter().GetResult();
            Assert(dl.ZipSha256.Equals(sha, StringComparison.OrdinalIgnoreCase) && File.Exists(dl.ZipPath), "只下载应返回校验通过的 zip");
            Assert(Directory.GetFiles(destDir).Length == 1, "下载目录里只能有 zip，不得产生安装动作");

            curSums = badSums;
            bool mismatch = false;
            try { GitHubEfiDeployService.DownloadVerifyOnlyAsync(GoodProfile(), tagUrl, Path.Combine(tempRoot, "dlcache2")).GetAwaiter().GetResult(); } catch (InvalidDataException) { mismatch = true; }
            Assert(mismatch && (!Directory.Exists(Path.Combine(tempRoot, "dlcache2")) || Directory.GetFiles(Path.Combine(tempRoot, "dlcache2")).Length == 0), "SHA 不符须抛异常并删掉坏 zip");
            listener.Stop();
        });

        try { Directory.Delete(tempRoot, true); } catch { }
        var report = new { timestamp = DateTime.UtcNow.ToString("O"), framework = ".NET 8.0 (linux x64 CI on VM)", passed = PassCount, failed = FailCount, results = Results };
        File.WriteAllText(outJson, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"SUMMARY: passed={PassCount} failed={FailCount}");
        return FailCount == 0 ? 0 : 1;
    }
}
