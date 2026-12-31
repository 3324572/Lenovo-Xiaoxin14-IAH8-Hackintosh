using System.Diagnostics;

namespace WEXGuard.Manager.Windows;

public sealed record MacOsProbeResult(
    bool MacVolumeFound,
    bool EfiDeployed,
    bool FullyInstalled,
    List<string> Details);

/// <summary>
/// 只做"读"，不碰磁盘。判断这台机器上到底有没有装好 macOS：
/// 1) 有没有 APFS(macOS) 分区 —— GPT 类型 GUID 7C3457EF-0000-11AA-AA11-00306543ECAC，或 MBR 类型 0xAF(HFS+)；
/// 2) EFI 分区里 OpenCore 是否已就位（OpenCore.efi + config.plist + BOOTx64.efi）。
/// 两条都成立才算"黑苹果已装好"。
/// </summary>
public static class MacOsProbe
{
    private const string ApfsGuid = "{7c3457ef-0000-11aa-aa11-00306543ecac}";

    private static string Ps(string script)
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -Command " + "\"" + script.Replace("\"", "\\\"") + "\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(20000);
            return o.Trim();
        }
        catch { return ""; }
    }

    public static MacOsProbeResult Check(string? espRoot)
    {
        var details = new List<string>();
        bool macVol = false;

        string apfs = Ps("Get-Partition | Where-Object { $_.GptType -eq '" + ApfsGuid + "' } | Select-Object -First 8 DiskNumber,PartitionNumber,Size | Format-Table -HideTableHeaders");
        foreach (var line in apfs.Split('\n'))
        {
            var t = line.Trim();
            if (t.Length == 0) continue;
            var nums = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (nums.Length >= 2)
            {
                long sizeBytes = 0;
                if (nums.Length >= 3) long.TryParse(nums[2], out sizeBytes);
                string sizeText = sizeBytes > 0 ? $"{sizeBytes / 1024.0 / 1024.0 / 1024.0:F0} GB" : "容量未知";
                details.Add($"检测到 APFS 分区：磁盘 {nums[0]} 分区 {nums[1]}（{sizeText}）");
                macVol = true;
            }
        }

        if (!macVol)
        {
            string mbr = Ps("Get-Partition | Where-Object { $_.MbrType -eq 175 } | Select-Object -First 8 DiskNumber,PartitionNumber,Size | Format-Table -HideTableHeaders");
            foreach (var line in mbr.Split('\n'))
            {
                var t = line.Trim();
                if (t.Length == 0) continue;
                var nums = t.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (nums.Length >= 2)
                {
                    details.Add($"检测到 HFS+/Apple 分区（MBR 0xAF）：磁盘 {nums[0]} 分区 {nums[1]}");
                    macVol = true;
                }
            }
        }

        if (!macVol) details.Add("没有检测到 APFS / HFS+ 卷 —— 这台机器上目前还没有装好的 macOS。");

        bool efiOk = false;
        if (!string.IsNullOrWhiteSpace(espRoot))
        {
            string oc = Path.Combine(espRoot!, "EFI", "OC");
            string openCore = Path.Combine(oc, "OpenCore.efi");
            string cfg = Path.Combine(oc, "config.plist");
            string boot = Path.Combine(espRoot!, "EFI", "BOOT", "BOOTx64.efi");
            bool hasOpenCore = File.Exists(openCore);
            bool hasCfg = File.Exists(cfg);
            bool hasBoot = File.Exists(boot);
            efiOk = hasOpenCore && hasCfg;
            details.Add($"EFI/OC/OpenCore.efi = {(hasOpenCore ? "有" : "缺")}；config.plist = {(hasCfg ? "有" : "缺")}；EFI/BOOT/BOOTx64.efi = {(hasBoot ? "有" : "缺（未改固件引导时属正常）")}");
        }
        else
        {
            details.Add("没有挂载 EFI 分区，无法核对 EFI/OC 是否就位。");
        }

        bool fully = macVol && efiOk;
        details.Add(fully
            ? "结论：macOS 卷存在且 EFI/OC 已就位 —— 判定黑苹果已装好。"
            : "结论：还不能判定黑苹果已装好（macOS 卷或 EFI/OC 至少缺一项）。");
        return new MacOsProbeResult(macVol, efiOk, fully, details);
    }
}
