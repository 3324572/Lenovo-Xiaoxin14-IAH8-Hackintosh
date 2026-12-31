using System.Xml.Linq;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WEXGuard.Core;

/// <summary>
/// Downloads the EFI release zip (and SHA256SUMS.txt) from a GitHub Release and deploys it
/// to the local ESP — strictly gated by model + motherboard product fingerprint.
/// Board serial number (unique per physical unit) is intentionally NOT locked, so a replacement
/// motherboard of the exact same model LNVNB161216 still works. Serial numbers on the target
/// config.plist are preserved (or generated locally if placeholders are present).
/// </summary>
public static class GitHubEfiDeployService
{
    public const string EfiZipAssetName = "Lenovo-Xiaoxin14-IAH8-EFI-v1.0.0.zip";
    public const string SumsAssetName = "SHA256SUMS.txt";
    // Set default repo URL here once the GitHub owner is known (GUI also allows editing/saving it).
    public const string DefaultGithubInput = "https://github.com/替换为你的GitHub用户名/Lenovo-Xiaoxin14-IAH8-Hackintosh/releases/tag/v1.0.0";

    public static (string ZipUrl, string SumsUrl) ResolveAssetUrls(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) throw new ArgumentException("请填写 GitHub 仓库 / Release 地址");
        string u = input.Trim().TrimEnd('/');
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri))
            throw new ArgumentException("地址不是合法 URL: " + input);
        bool isLoopbackHttp = uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
        if (uri.Scheme != Uri.UriSchemeHttps && !isLoopbackHttp)
            throw new ArgumentException("出于安全考虑，只允许 https:// 地址（本机 127.0.0.1 测试除外）");
        if (u.Contains("替换为你的GitHub用户名", StringComparison.Ordinal))
            throw new ArgumentException("请先把下载地址中的 GitHub 用户名占位文字改成实际的 GitHub 用户名（或粘贴完整的 Release / EFI zip 链接）");

        if (u.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            int slash = u.LastIndexOf('/');
            string baseUrl = u[..slash];
            return (u, baseUrl + "/" + SumsAssetName);
        }
        if (u.Contains("/releases/tag/", StringComparison.OrdinalIgnoreCase))
        {
            string baseUrl = Regex.Replace(u, "/releases/tag/", "/releases/download/", RegexOptions.IgnoreCase);
            return (baseUrl + "/" + EfiZipAssetName, baseUrl + "/" + SumsAssetName);
        }
        return (u + "/" + EfiZipAssetName, u + "/" + SumsAssetName);
    }

    public static string ParseExpectedSha256FromSums(string sumsText, string assetFileName)
    {
        foreach (var line in sumsText.Split('\n'))
        {
            string t = line.Trim();
            if (t.Length < 67) continue;
            var m = Regex.Match(t, @"^([0-9a-fA-F]{64})\s+\*?(.+?)\s*$");
            if (!m.Success) continue;
            string name = m.Groups[2].Value.Trim().Replace('\\', '/');
            if (name.Equals(assetFileName, StringComparison.OrdinalIgnoreCase) || name.EndsWith("/" + assetFileName, StringComparison.OrdinalIgnoreCase))
                return m.Groups[1].Value.ToUpperInvariant();
        }
        throw new InvalidDataException($"SHA256SUMS.txt 中找不到 {assetFileName} 对应的 SHA-256 记录，已拒绝下载安装（防掉包保护）");
    }

    public sealed class PostDeployOptions
    {
        /// 隐藏辅助启动项（Misc/Boot/HideAuxiliary = true）：Recovery / Reset NVRAM / 工具项默认收起
        public bool HideAuxiliary { get; set; }
        /// 去掉菜单里的 OpenCore 版本号（Misc/Security/ExposeSensitiveData 清除 0x04 位）
        public bool HideVersionText { get; set; }
        /// 是否把包内 BOOTx64.efi 写入 EFI/BOOT（这会让固件默认引导转到 OpenCore，默认不做）
        public bool UpdateBootx64 { get; set; }
        public bool AnyMenuChange => HideAuxiliary || HideVersionText;
    }

    public const int ExposeSensitiveDataVersionBit = 0x04;

    /// 只改可选菜单项。未勾选的项一律不动（保证"不选就不弄"）。
    public static List<string> ApplyMenuOptions(string configPath, PostDeployOptions opts)
    {
        var changes = new List<string>();
        if (!opts.AnyMenuChange) return changes;
        var doc = PlistHelper.LoadXml(configPath);
        var root = PlistHelper.RootDict(doc);
        var misc = PlistHelper.EnsureDict(root, "Misc");

        if (opts.HideAuxiliary)
        {
            var boot = PlistHelper.EnsureDict(misc, "Boot");
            var node = PlistHelper.ChildValue(boot, "HideAuxiliary");
            bool current = node != null && node.Name.LocalName == "true";
            if (current)
            {
                changes.Add("HideAuxiliary 原本已是 true，未改动");
            }
            else
            {
                if (node != null) node.ReplaceWith(new XElement("true"));
                else
                {
                    boot.Add(new XElement("key", "HideAuxiliary"));
                    boot.Add(new XElement("true"));
                }
                changes.Add("已隐藏辅助启动项（Misc/Boot/HideAuxiliary = true，启动时按空格可临时展开 Recovery / Reset NVRAM）");
            }
        }

        if (opts.HideVersionText)
        {
            var security = PlistHelper.EnsureDict(misc, "Security");
            var node = PlistHelper.ChildValue(security, "ExposeSensitiveData");
            int current = 6;
            if (node != null && node.Name.LocalName == "integer" && int.TryParse(node.Value.Trim(), out int v)) current = v;
            int updated = current & ~ExposeSensitiveDataVersionBit;
            if (updated == current)
            {
                changes.Add($"ExposeSensitiveData 已是 {current}（不含 0x04 版本位），未改动");
            }
            else
            {
                if (node != null) node.ReplaceWith(new XElement("integer", updated.ToString()));
                else
                {
                    security.Add(new XElement("key", "ExposeSensitiveData"));
                    security.Add(new XElement("integer", updated.ToString()));
                }
                changes.Add($"已去掉菜单版本号（Misc/Security/ExposeSensitiveData {current} → {updated}，仅清除 0x04 版本位，其它位保持原样）");
            }
        }

        doc.Save(configPath, SaveOptions.None);
        _ = PlistHelper.LoadXml(configPath); // 写后可解析校验
        return changes;
    }

    private static void EnsureGate(HardwareProfile profile)
    {
        var g = HardwareGate.EvaluateWindows(profile);
        if (!g.Allowed)
            throw new HardwareMismatchException("主板/机型强校验未通过，已拒绝下载与部署（目标磁盘零改动）：\n- " + string.Join("\n- ", g.Failures));
    }

    private static void EnsureNotWindowsSystemDrive(string ocDir)
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Path.GetPathRoot(ocDir) ?? "";
        if (root.StartsWith("C:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("拒绝把 EFI 写入 Windows 系统盘 C: 盘根目录（目标应为独立的 EFI 分区盘符，如 S:\\ 或 U:\\）");
    }

    public static async Task<InstallOutcome> DownloadAndInstallFromGitHubAsync(
        HardwareProfile profile, string githubInput, string targetEspOrOcPath, string backupRootDir,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureGate(profile); // Gate BEFORE any network request or file write
        var (zipUrl, sumsUrl) = ResolveAssetUrls(githubInput);
        EnsureNotWindowsSystemDrive(OcPaths.ResolveOcDirectory(targetEspOrOcPath));

        string work = Path.Combine(Path.GetTempPath(), "wex-gh-efi-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(work);
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("WEXGuard-EfiAutoDownloader/1.0 (+model-locked)");

            progress?.Report("硬件校验通过。正在获取 Release 哈希清单: " + sumsUrl);
            string sumsText;
            using (var sr = await http.GetAsync(sumsUrl, ct))
            {
                if (!sr.IsSuccessStatusCode)
                    throw new HttpRequestException($"下载 {SumsAssetName} 失败（HTTP {(int)sr.StatusCode} {sr.StatusCode}）。请确认 Release 已发布且资产已上传完整，或改用“选择本地 EFI zip”离线部署。地址: {sumsUrl}");
                sumsText = await sr.Content.ReadAsStringAsync(ct);
            }
            string expectedSha = ParseExpectedSha256FromSums(sumsText, EfiZipAssetName);
            progress?.Report("哈希清单匹配记录: " + expectedSha[..16] + "…");

            string zipPath = Path.Combine(work, EfiZipAssetName);
            progress?.Report("正在从 GitHub 下载 EFI 压缩包: " + zipUrl);
            using (var zr = await http.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (!zr.IsSuccessStatusCode)
                    throw new HttpRequestException($"下载 EFI 压缩包失败（HTTP {(int)zr.StatusCode} {zr.StatusCode}）。请检查 Release 地址与文件名 {EfiZipAssetName}。地址: {zipUrl}");
                await using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await zr.Content.CopyToAsync(fs, ct);
            }
            long bytes = new FileInfo(zipPath).Length;
            string actualZipSha = BackupService.Sha256File(zipPath);
            if (!actualZipSha.Equals(expectedSha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"下载得到的 EFI 压缩包 SHA-256 与清单不符（期望 {expectedSha[..16]}…，实际 {actualZipSha[..16]}…），文件可能被篡改或下载不完整，已拒绝写入并删除临时包！");
            progress?.Report($"下载完成（{bytes / 1024.0 / 1024.0:F1} MB），SHA-256 与官方清单完全一致。开始安全部署…");

            var result = InstallFromEfiZip(profile, zipPath, targetEspOrOcPath, backupRootDir, expectedSha);
            result.Message = $"已从 GitHub 自动下载并通过 SHA256SUMS 完整性校验。\n\n{result.Message}\n下载地址: {zipUrl}";
            return result;
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    /// 部署成功后再就地收起辅助启动项：只改 HideAuxiliary，改前先备份 config.plist。
    public static List<string> ApplyHideAuxiliaryInPlace(string espRootOrOcPath, string? backupRootDir = null)
    {
        string ocDir = espRootOrOcPath.TrimEnd('\\', '/');
        if (!ocDir.EndsWith("OC", StringComparison.OrdinalIgnoreCase))
        {
            string a = Path.Combine(ocDir, "EFI", "OC");
            if (Directory.Exists(a)) ocDir = a;
        }
        string cfg = Path.Combine(ocDir, "config.plist");
        if (!File.Exists(cfg)) throw new FileNotFoundException("没有找到要修改的 config.plist: " + cfg);

        string backupDir = backupRootDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WEXGuardManager", "post-install-edits", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(backupDir);
        string bak = Path.Combine(backupDir, "config.plist.before-hideaux");
        File.Copy(cfg, bak, true);

        var changes = ApplyMenuOptions(cfg, new PostDeployOptions { HideAuxiliary = true, HideVersionText = false });
        changes.Add("改前备份: " + bak);
        return changes;
    }

    public sealed record DownloadResult(string ZipPath, string ZipSha256, long Bytes);

    /// 只下载 + 按 SHA256SUMS 校验，绝不写目标盘。是否安装由调用方/用户另行决定。
    public static async Task<DownloadResult> DownloadVerifyOnlyAsync(
        HardwareProfile profile, string githubInput, string destinationDir,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        EnsureGate(profile); // 连下载前也先验硬件，非本机直接拒绝
        var (zipUrl, sumsUrl) = ResolveAssetUrls(githubInput);
        Directory.CreateDirectory(destinationDir);
        string zipPath = Path.Combine(destinationDir, EfiZipAssetName);

        using var handler = new HttpClientHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("WEXGuard-EfiAutoDownloader/1.0 (+model-locked)");

        progress?.Report("正在获取 Release 校验清单: " + sumsUrl);
        string sumsText;
        using (var sr = await http.GetAsync(sumsUrl, ct))
        {
            if (!sr.IsSuccessStatusCode)
                throw new HttpRequestException($"下载 {SumsAssetName} 失败（HTTP {(int)sr.StatusCode}）。请确认 Release 已发布且资产完整，或改用本地 zip。地址: {sumsUrl}");
            sumsText = await sr.Content.ReadAsStringAsync(ct);
        }
        string expectedSha = ParseExpectedSha256FromSums(sumsText, EfiZipAssetName);

        progress?.Report("正在下载 EFI 压缩包: " + zipUrl);
        using (var zr = await http.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            if (!zr.IsSuccessStatusCode)
                throw new HttpRequestException($"下载 EFI 压缩包失败（HTTP {(int)zr.StatusCode}）。检查地址与文件名 {EfiZipAssetName}。地址: {zipUrl}");
            await using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await zr.Content.CopyToAsync(fs, ct);
        }

        string actual = BackupService.Sha256File(zipPath);
        if (!actual.Equals(expectedSha, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(zipPath); } catch { }
            throw new InvalidDataException($"下载包 SHA-256 与清单不符（期望 {expectedSha[..16]}…，实际 {actual[..16]}…），已删除下载文件，未写入任何分区！");
        }
        long bytes = new FileInfo(zipPath).Length;
        progress?.Report($"下载完成并通过校验：{zipPath}（{bytes / 1024.0 / 1024.0:F1} MB，SHA-256 {actual[..16]}…）。尚未安装，等你决定。");
        return new DownloadResult(zipPath, actual, bytes);
    }

    public static InstallOutcome InstallFromEfiZip(
        HardwareProfile profile, string zipPath, string targetEspOrOcPath, string backupRootDir, string? expectedZipSha256 = null,
        PostDeployOptions? options = null)
    {
        options ??= new PostDeployOptions();
        EnsureGate(profile); // Business-layer lock — non-target boards throw before touching target
        if (!File.Exists(zipPath)) throw new FileNotFoundException("找不到本地 EFI zip 文件", zipPath);
        if (expectedZipSha256 != null)
        {
            string zh = BackupService.Sha256File(zipPath);
            if (!zh.Equals(expectedZipSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"本地 EFI zip 的 SHA-256 与期望值不符，已拒绝安装（期望 {expectedZipSha256[..16]}…，实际 {zh[..16]}…）");
        }

        string targetOc = OcPaths.ResolveOcDirectory(targetEspOrOcPath);
        EnsureNotWindowsSystemDrive(targetOc);
        if (!File.Exists(Path.Combine(targetOc, "config.plist")))
            throw new FileNotFoundException("目标 EFI/OC 下缺少 config.plist（无法保留原有序列号），已拒绝覆盖", targetOc);
        string targetEfiDir = Path.GetDirectoryName(targetOc)!; // .../EFI
        string targetBootEfi = Path.Combine(targetEfiDir, "BOOT", "BOOTx64.efi");

        string tmp = Path.Combine(Path.GetTempPath(), "wex-efizip-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(tmp);
        try
        {
            SafeExtractZip(zipPath, tmp);
            string[] ocEfis = Directory.GetFiles(tmp, "OpenCore.efi", SearchOption.AllDirectories)
                .Where(p => string.Equals(Path.GetFileName(Path.GetDirectoryName(p)), "OC", StringComparison.OrdinalIgnoreCase)
                            && File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "config.plist")))
                .ToArray();
            if (ocEfis.Length != 1)
                throw new InvalidDataException($"压缩包结构不正确：应恰好包含一份 EFI/OC/OpenCore.efi + config.plist，实际匹配到 {ocEfis.Length} 处");
            string payloadOc = Path.GetDirectoryName(ocEfis[0])!;
            string payloadEfiRoot = Path.GetDirectoryName(payloadOc)!;

            string ocExe = Path.Combine(payloadOc, "OpenCore.efi");
            var ocFi = new FileInfo(ocExe);
            if (ocFi.Length < 100_000) throw new InvalidDataException($"OpenCore.efi 体积异常（仅 {ocFi.Length}B），疑似损坏");
            byte[] mz = new byte[2];
            using (var fs = File.OpenRead(ocExe)) { if (fs.Read(mz) != 2 || mz[0] != 0x4D || mz[1] != 0x5A) throw new InvalidDataException("OpenCore.efi 不是有效 PE/MZ 可执行文件"); }

            PlistHelper.ValidateWhateverXeForInstall(Path.Combine(payloadOc, "config.plist"));
            string payloadWex = FindWexKextUnder(payloadOc);
            InstallService.VerifyWexKext(payloadWex);

            // Full backup of target OC (+ previous BOOTx64.efi) BEFORE any modification
            string backupDir = BackupService.CreateBackup(targetOc, backupRootDir);
            string prevBootBackup = Path.Combine(backupDir, "BOOTx64.efi.before");
            bool hadPrevBoot = File.Exists(targetBootEfi);
            if (hadPrevBoot) File.Copy(targetBootEfi, prevBootBackup, true);

            // Stage new OC in the same parent directory as target OC
            string id = Guid.NewGuid().ToString("N")[..8];
            string stagedOc = Path.Combine(targetEfiDir, ".OC-dl-staging-" + id);
            string prevOc = Path.Combine(targetEfiDir, ".OC-before-dl-" + id);
            try
            {
                BackupService.CopyDirectory(payloadOc, stagedOc);

                // Carry over target PlatformInfo serials so iServices keep working (or generate local random if placeholders)
                string stagedConfig = Path.Combine(stagedOc, "config.plist");
                bool preserved = TryCopyTargetSerials(Path.Combine(targetOc, "config.plist"), stagedConfig);
                if (!preserved)
                {
                    PlistHelper.WriteGeneratedSerials(stagedConfig, SerialGenerator.GenerateMacBookPro16_2());
                }
                string stagedText = File.ReadAllText(stagedConfig);
                if (stagedText.Contains("REPLACE_YOUR_", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("部署后 config.plist 仍含 REPLACE_YOUR_* 占位序列号，已中止（未替换目标）");
                PlistHelper.ValidateWhateverXeForInstall(stagedConfig);
                var menuChanges = ApplyMenuOptions(stagedConfig, options);

                var manifest = BackupService.BuildManifestFor(stagedOc);
                BackupService.VerifyAgainstManifest(stagedOc, manifest);

                // Atomic-ish swap
                Directory.Move(targetOc, prevOc);
                try
                {
                    Directory.Move(stagedOc, targetOc);
                    // Update EFI/BOOT/BOOTx64.efi if provided in package
                    string payloadBoot = Path.Combine(payloadEfiRoot, "BOOT", "BOOTx64.efi");
                    if (options.UpdateBootx64 && File.Exists(payloadBoot))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(targetBootEfi)!);
                        string bootTmp = targetBootEfi + ".tmp-" + id;
                        File.Copy(payloadBoot, bootTmp, true);
                        File.Move(bootTmp, targetBootEfi, true);
                    }
                    // Full post-write verification on actual deployed OC
                    BackupService.VerifyAgainstManifest(targetOc, manifest);
                }
                catch
                {
                    // Automatic rollback to exact prior OC and BOOTx64.efi
                    if (Directory.Exists(targetOc)) { try { Directory.Delete(targetOc, true); } catch { } }
                    if (!Directory.Exists(targetOc) && Directory.Exists(prevOc)) Directory.Move(prevOc, targetOc);
                    if (hadPrevBoot && File.Exists(prevBootBackup)) File.Copy(prevBootBackup, targetBootEfi, true);
                    throw;
                }

                string finalWexSha = BackupService.Sha256File(Path.Combine(targetOc, "Kexts", "WhateverXe.kext", "Contents", "MacOS", "WhateverXe"));
                try { if (Directory.Exists(prevOc)) Directory.Delete(prevOc, true); } catch { }

                return new InstallOutcome
                {
                    BackupDir = backupDir,
                    BinarySha256 = finalWexSha,
                    Label = InstallService.KnownHashLabel(finalWexSha),
                    AffectedFiles = manifest.FileCount,
                    Message = $"整套 EFI 已成功部署到 {targetOc}（含 EFI/BOOT，若包内提供），共 {manifest.FileCount} 个 OC 文件全部 SHA-256 复核一致。\n" +
                              $"序列号处理: {(preserved ? "已原样保留你本机原有序列号（未覆盖、未上传）" : "目标原序列号为占位符，已自动在本机随机生成全新序列号")}。\n" +
                              $"内置 WhateverXe 驱动: {InstallService.KnownHashLabel(finalWexSha)}（{finalWexSha[..12]}…）\n" +
                              $"写前完整备份（含原 OC 和原 BOOTx64.efi）: {backupDir}\n" +
                              (menuChanges.Count > 0 ? "菜单选项处理:\n  - " + string.Join("\n  - ", menuChanges) + "\n" : "菜单选项: 未勾选任何改动，config.plist 的 HideAuxiliary / ExposeSensitiveData 保持原样。\n") +
                              (options.UpdateBootx64 ? "EFI/BOOT/BOOTx64.efi 已更新为包内引导器（重启后固件会走 OpenCore 菜单）。\n" : "EFI/BOOT/BOOTx64.efi 未改动（仅写入 EFI/OC，固件启动顺序需你自己决定）。\n") +
                              $"首次换整套 EFI 后建议重启时进 OpenCore 菜单运行一次 Reset NVRAM 再进系统。若启动异常，可用原备份一键恢复。"
                };
            }
            catch
            {
                try { if (Directory.Exists(stagedOc)) Directory.Delete(stagedOc, true); } catch { }
                throw;
            }
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    public static bool TryCopyTargetSerials(string targetConfigPath, string destConfigPath)
    {
        var tdoc = PlistHelper.LoadXml(targetConfigPath);
        var tgen = PlistHelper.ChildValue(PlistHelper.ChildValue(PlistHelper.RootDict(tdoc), "PlatformInfo")!, "Generic")!;
        string? mlb = PlistHelper.GetString(tgen, "MLB");
        string? sn = PlistHelper.GetString(tgen, "SystemSerialNumber");
        string? uuid = PlistHelper.GetString(tgen, "SystemUUID");
        byte[]? rom = null;
        var romNode = PlistHelper.ChildValue(tgen, "ROM");
        if (romNode != null && romNode.Name.LocalName == "data")
        {
            try { var b = Convert.FromBase64String(romNode.Value); if (b.Length == 6) rom = b; } catch { }
        }
        bool valid = !string.IsNullOrWhiteSpace(mlb) && !mlb.StartsWith("REPLACE_", StringComparison.OrdinalIgnoreCase)
                  && !string.IsNullOrWhiteSpace(sn) && !sn.StartsWith("REPLACE_", StringComparison.OrdinalIgnoreCase)
                  && !string.IsNullOrWhiteSpace(uuid) && !uuid.StartsWith("REPLACE_", StringComparison.OrdinalIgnoreCase)
                  && rom != null;
        if (!valid) return false;

        var ddoc = PlistHelper.LoadXml(destConfigPath);
        var dgen = PlistHelper.EnsureDict(PlistHelper.EnsureDict(PlistHelper.RootDict(ddoc), "PlatformInfo"), "Generic");
        PlistHelper.SetString(dgen, "MLB", mlb!);
        PlistHelper.SetString(dgen, "SystemSerialNumber", sn!);
        PlistHelper.SetString(dgen, "SystemUUID", uuid!);
        PlistHelper.SetData(dgen, "ROM", rom!);
        ddoc.Save(destConfigPath, SaveOptions.None);
        _ = PlistHelper.LoadXml(destConfigPath);
        return true;
    }

    public static void SafeExtractZip(string zipPath, string destDir)
    {
        Directory.CreateDirectory(destDir);
        string fullDest = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var za = ZipFile.OpenRead(zipPath);
        // Validate ALL entry paths before extracting anything
        foreach (var entry in za.Entries)
        {
            if (string.IsNullOrEmpty(entry.FullName)) continue;
            string target = Path.GetFullPath(Path.Combine(destDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"压缩包含路径穿越条目（zip-slip）: {entry.FullName}，已拒绝解压");
        }
        foreach (var entry in za.Entries)
        {
            string target = Path.GetFullPath(Path.Combine(destDir, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, true);
        }
    }

    private static string FindWexKextUnder(string ocDir)
    {
        string direct = Path.Combine(ocDir, "Kexts", "WhateverXe.kext");
        if (Directory.Exists(direct)) return direct;
        return InstallService.FindWexKextUnder(ocDir);
    }
}
