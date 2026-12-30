namespace WEXGuard.Core;

public static class OcPaths
{
    public static string ResolveOcDirectory(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath)) throw new ArgumentException("EFI/OC 路径不能为空");
        string full = Path.GetFullPath(inputPath.Trim().TrimEnd('"'));
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException($"路径不存在: {full}");

        // Case 1: already OC folder containing OpenCore.efi and config.plist
        if (File.Exists(Path.Combine(full, "OpenCore.efi")) && File.Exists(Path.Combine(full, "config.plist")))
            return full;

        // Case 2: mount root (e.g. S:\ or /Volumes/EFI) with EFI/OC
        string efiOc = Path.Combine(full, "EFI", "OC");
        if (File.Exists(Path.Combine(efiOc, "OpenCore.efi")))
            return efiOc;

        // Case 3: EFI folder itself
        string oc = Path.Combine(full, "OC");
        if (File.Exists(Path.Combine(oc, "OpenCore.efi")))
            return oc;

        throw new DirectoryNotFoundException($"拒绝写入：未在 {full} 找到 EFI/OC/OpenCore.efi（请先正确挂载 ESP 或选择 EFI/OC 目录）");
    }

    public static string DefaultBackupRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            if (Directory.Exists(@"D:\桌面")) return @"D:\桌面\OC-Backups";
            if (Directory.Exists(@"D:\")) return @"D:\OC-Backups";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "OC-Backups");
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop", "OC-Backups");
    }
}
