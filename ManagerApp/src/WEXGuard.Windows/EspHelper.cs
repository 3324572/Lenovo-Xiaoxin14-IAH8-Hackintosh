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

    public sealed record EspPartitionInfo(int DiskNumber, int PartitionNumber, string TypeText, string SizeText, string RawLine);

    /// 仅枚举 GPT 的"系统/System"类型分区（也就是 EFI 系统分区），不做任何写入。
    public static List<EspPartitionInfo> ListEspPartitions()
    {
        var result = new List<EspPartitionInfo>();
        string listOut = RunDiskpart("list disk\r\n");
        var diskNums = Regex.Matches(listOut, @"磁盘\s+(\d+)|Disk\s+(\d+)", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : int.Parse(m.Groups[2].Value))
            .Distinct().OrderBy(x => x).ToList();

        foreach (var dnum in diskNums)
        {
            string partsOut = RunDiskpart($"select disk {dnum}\r\nlist partition\r\n");
            foreach (var line in partsOut.Split('\n'))
            {
                string t = line.Trim();
                var m = Regex.Match(t, @"^(?:分区|Partition)\s+(\d+)\s+(.*)$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                int pnum = int.Parse(m.Groups[1].Value);
                string rest = m.Groups[2].Value;
                bool isSystem = Regex.IsMatch(rest, @"系统|System", RegexOptions.IgnoreCase);
                if (!isSystem) continue;
                var sm = Regex.Match(rest, @"(\d+)\s*(KB|MB|GB)", RegexOptions.IgnoreCase);
                string size = sm.Success ? sm.Value.Replace(" ", "") : "?";
                string type = Regex.IsMatch(rest, @"系统|System", RegexOptions.IgnoreCase) ? "EFI 系统分区" : "未知";
                result.Add(new EspPartitionInfo(dnum, pnum, type, size, t));
            }
        }
        return result;
    }

    /// 按用户选定的 磁盘/分区 挂载 EFI 分区到空闲盘符，并确认里面确实是 EFI 分区。
    public static (bool Ok, string RootPath, string Message) MountEspByChoice(int diskNumber, int partitionNumber)
    {
        var taken = new HashSet<char>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try { if (d.Name.Length >= 1) taken.Add(char.ToUpperInvariant(d.Name[0])); } catch { }
        }
        char letter = '\0';
        for (char c = 'Z'; c >= 'E'; c--) { if (!taken.Contains(c)) { letter = c; break; } }
        if (letter == '\0') return (false, "", "没有可用空闲盘符（E–Z 全被占用），请先释放一个盘符");

        RunDiskpart($"select disk {diskNumber}\r\nselect partition {partitionNumber}\r\nremove letter={letter} noerr\r\n");
        string assignOut = RunDiskpart($"select disk {diskNumber}\r\nselect partition {partitionNumber}\r\nassign letter={letter}\r\n");
        string root = letter + @":\";
        if (!Directory.Exists(root))
            return (false, "", $"挂载失败，diskpart 输出: {assignOut.Trim()}");

        bool hasEfi = Directory.Exists(Path.Combine(root, "EFI"));
        if (!hasEfi)
        {
            RunDiskpart($"select disk {diskNumber}\r\nselect partition {partitionNumber}\r\nremove letter={letter} noerr\r\n");
            return (false, "", $"磁盘 {diskNumber} 分区 {partitionNumber} 挂载后没有 EFI 目录，已自动卸载（可能不是 EFI 分区）");
        }
        string oc = Path.Combine(root, "EFI", "OC");
        string win = Path.Combine(root, "EFI", "Microsoft", "Boot");
        string detail = Directory.Exists(win)
            ? "检测到 EFI/Microsoft/Boot（这是 Windows 的 EFI 分区）"
            : "未发现 Windows 引导目录，确认是你要写入的 EFI 分区";
        return (true, root, $"已把磁盘 {diskNumber} 分区 {partitionNumber} 挂载到 {letter}:；{detail}；EFI/OC 存在={Directory.Exists(oc)}");
    }
}
