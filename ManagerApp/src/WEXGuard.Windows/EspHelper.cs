using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using WEXGuard.Core;

namespace WEXGuard.Manager.Windows;

public static class EspHelper
{
    public static List<string> FindMountedEspRoots()
    {
        var roots = new List<string>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                string r = d.RootDirectory.FullName;
                if (File.Exists(Path.Combine(r, "EFI", "OC", "OpenCore.efi")) || File.Exists(Path.Combine(r, "EFI", "BOOT", "BOOTx64.efi")))
                    roots.Add(r);
            }
            catch { }
        }
        return roots.OrderByDescending(r => File.Exists(Path.Combine(r, "EFI", "OC", "OpenCore.efi"))).ToList();
    }

    private static string RunDiskpart(string scriptText)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "wex-dp-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        File.WriteAllText(tmp, scriptText, Encoding.ASCII);
        try
        {
            var psi = new ProcessStartInfo("diskpart.exe", $"/s \"{tmp}\"")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var p = Process.Start(psi)!;
            string outS = p.StandardOutput.ReadToEnd() + "\n" + p.StandardError.ReadToEnd();
            p.WaitForExit(20000);
            return outS;
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public static (bool Ok, string RootPath, string Message) MountEspTemporarily()
    {
        // Prefer already-mounted root
        var already = FindMountedEspRoots();
        if (already.Count > 0) return (true, already[0], $"EFI 分区已挂载在 {already[0]}");

        // Find candidate drive letters Z..E
        var freeLetters = new List<char>();
        for (char c = 'Z'; c >= 'E'; c--)
            if (!Directory.Exists(c + ":\\")) freeLetters.Add(c);
        if (freeLetters.Count == 0) return (false, "", "没有可用的空闲盘符（E–Z 均被占用）");
        char letter = freeLetters[0];

        string listOut = RunDiskpart("list disk\r\n");
        var diskNums = Regex.Matches(listOut, @"磁盘\s+(\d+)|Disk\s+(\d+)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Distinct().ToList();

        foreach (var dnum in diskNums)
        {
            string volsOut = RunDiskpart($"select disk {dnum}\r\nlist partition\r\n");
            // Match GPT EFI partitions: type "系统" or "System" with size (usually 100MB-1GB)
            var partNums = new List<string>();
            foreach (var line in volsOut.Split('\n'))
            {
                {
                    var m = Regex.Match(line.Trim(), @"^(?:分区|Partition)\s+(\d+)\s+.*(?:系统|System)", RegexOptions.IgnoreCase);
                    if (m.Success) partNums.Add(m.Groups[1].Value);
                }
            }
            foreach (var pn in partNums)
            {
                string assignOut = RunDiskpart($"select disk {dnum}\r\nselect partition {pn}\r\nassign letter={letter}\r\n");
                string root = letter + @":\";
                string targetOc = Path.Combine(root, "EFI", "OC");
                if (File.Exists(Path.Combine(targetOc, "OpenCore.efi")) || File.Exists(Path.Combine(root, "EFI", "BOOT", "BOOTx64.efi")))
                    return (true, root, $"已挂载 EFI 分区到 {letter}:（用完后可在程序内点击“卸载挂载盘符”）");
                // Not the OC/ESP volume — unassign cleanly and keep trying
                RunDiskpart($"select disk {dnum}\r\nselect partition {pn}\r\nremove letter={letter} noerr\r\n");
            }
        }
        return (false, "", "未找到含 EFI\\OC 或 EFI\\BOOT 的系统 EFI 分区（请确认机器已装好 OpenCore，或手动在 DiskGenius/终端挂载后填写盘符）");
    }

    public static (bool Ok, string Message) UnmountLetter(string rootPath)
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(rootPath)) ?? "";
            if (!Regex.IsMatch(root, @"^[A-Za-z]:\\$")) return (false, "只能卸载盘符根路径（如 Z:\\），当前输入: " + rootPath);
            // Never unmount C:
            if (root.StartsWith("C:", StringComparison.OrdinalIgnoreCase)) return (false, "拒绝卸载系统盘 C:");
            var psi = new ProcessStartInfo("mountvol.exe", $"{root} /d") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            using var p = Process.Start(psi)!;
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            return (p.ExitCode == 0, p.ExitCode == 0 ? $"已安全卸载盘符 {root}" : $"mountvol 返回码 {p.ExitCode}: {o}");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
