using System.Security.Cryptography;
using System.Text.Json;

namespace WEXGuard.Core;

public sealed record ManifestEntry(string RelativePath, string Sha256, long Length);
public sealed class BackupManifest
{
    public string CreatedLocal { get; set; } = "";
    public int FileCount { get; set; }
    public List<ManifestEntry> Entries { get; set; } = new();
}

public static class BackupService
{
    public static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToUpperInvariant();
    }

    public static void CopyDirectory(string srcDir, string dstDir)
    {
        Directory.CreateDirectory(dstDir);
        foreach (var f in Directory.GetFiles(srcDir))
            File.Copy(f, Path.Combine(dstDir, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(srcDir))
            CopyDirectory(d, Path.Combine(dstDir, Path.GetFileName(d)));
    }

    public static List<ManifestEntry> BuildManifest(string rootDir)
    {
        var entries = new List<ManifestEntry>();
        foreach (var f in Directory.GetFiles(rootDir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
        {
            string rel = Path.GetRelativePath(rootDir, f).Replace('\\', '/');
            entries.Add(new ManifestEntry(rel, Sha256File(f), new FileInfo(f).Length));
        }
        return entries;
    }

    public static BackupManifest BuildManifestFor(string rootDir)
    {
        var entries = BuildManifest(rootDir);
        return new BackupManifest { CreatedLocal = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), FileCount = entries.Count, Entries = entries };
    }

    public static void VerifyAgainstManifest(string rootDir, BackupManifest manifest)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in manifest.Entries)
        {
            seen.Add(e.RelativePath.Replace('\\', '/'));
            string full = Path.Combine(rootDir, e.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) throw new IOException($"清单文件缺失: {e.RelativePath}");
            string h = Sha256File(full);
            if (!string.Equals(h, e.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"文件哈希校验不一致（可能已损坏）: {e.RelativePath}");
        }
        var actual = BuildManifest(rootDir);
        foreach (var a in actual)
            if (!seen.Contains(a.RelativePath))
                throw new IOException($"目录多出清单外文件: {a.RelativePath}");
    }

    public static string CreateBackup(string sourceOcDir, string backupRootDir)
    {
        if (!Directory.Exists(sourceOcDir)) throw new DirectoryNotFoundException(sourceOcDir);
        Directory.CreateDirectory(backupRootDir);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string candidate = Path.Combine(backupRootDir, $"OC-{stamp}");
        int i = 1;
        while (Directory.Exists(candidate))
        {
            candidate = Path.Combine(backupRootDir, $"OC-{stamp}-{i}");
            i++;
        }
        string ocCopy = Path.Combine(candidate, "OC");
        CopyDirectory(sourceOcDir, ocCopy);
        var entries = BuildManifest(sourceOcDir);
        VerifyAgainstManifest(ocCopy, new BackupManifest { Entries = entries });
        var manifest = new BackupManifest { CreatedLocal = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), FileCount = entries.Count, Entries = entries };
        File.WriteAllText(Path.Combine(candidate, "manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        return candidate;
    }

    public static void RestoreBackupToOc(string backupDir, string targetOcDir)
    {
        string manifestPath = Path.Combine(backupDir, "manifest.json");
        string backupOc = Path.Combine(backupDir, "OC");
        if (!File.Exists(manifestPath) || !Directory.Exists(backupOc))
            throw new InvalidDataException($"不是有效的备份目录（缺少 manifest.json 或 OC 子目录）: {backupDir}");
        var manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifestPath))!;
        VerifyAgainstManifest(backupOc, manifest);

        string parent = Path.GetDirectoryName(targetOcDir)!;
        string staged = Path.Combine(parent, ".OC-restoring-" + Guid.NewGuid().ToString("N")[..8]);
        CopyDirectory(backupOc, staged);
        VerifyAgainstManifest(staged, manifest);

        string prev = Path.Combine(parent, ".OC-before-restore-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.Move(targetOcDir, prev);
        try
        {
            Directory.Move(staged, targetOcDir);
            VerifyAgainstManifest(targetOcDir, manifest);
        }
        catch
        {
            if (!Directory.Exists(targetOcDir) && Directory.Exists(prev))
                Directory.Move(prev, targetOcDir);
            throw;
        }
        try { Directory.Delete(prev, true); } catch { /* keep previous dir if filesystem refuses delete */ }
    }
}
