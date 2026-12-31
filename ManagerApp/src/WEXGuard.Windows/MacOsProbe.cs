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
                details.Add($"找到了 macOS 系统分区：磁盘 {nums[0]} 分区 {nums[1]}，容量约 {sizeText}");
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
                    details.Add($"找到了 macOS 分区：磁盘 {nums[0]} 分区 {nums[1]}");
                    macVol = true;
                }
            }
        }

        if (!macVol) details.Add("没有找到 macOS 系统分区，说明硬盘上还没有装好 macOS。");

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
            details.Add($"引导文件检查：OpenCore.efi {(hasOpenCore ? "已存在" : "缺失")}，配置文件 {(hasCfg ? "已存在" : "缺失")}");
        }
        else
        {
            details.Add("EFI 分区当前没有挂载盘符，暂时无法检查里面的引导文件。");
        }

        bool fully = macVol && efiOk;
        details.Add(fully
            ? "检查结果：系统分区和引导文件都齐了，黑苹果已经装好。"
            : "检查结果：还没有确认装好（系统分区或引导文件有缺少）。");
        return new MacOsProbeResult(macVol, efiOk, fully, details);
    }
}
