using System.Xml.Linq;

namespace WEXGuard.Core;

public static class PlistHelper
{
    public static XDocument LoadXml(string path)
    {
        var doc = XDocument.Load(path, LoadOptions.None);
        if (doc.Root == null || doc.Root.Name.LocalName != "plist")
            throw new InvalidDataException($"不是有效的 Apple plist 文件: {path}");
        return doc;
    }

    public static XElement RootDict(XDocument doc) =>
        doc.Root!.Elements("dict").FirstOrDefault() ?? throw new InvalidDataException("plist 根节点不是 dict");

    public static XElement? ChildValue(XElement dict, string key)
    {
        foreach (var el in dict.Elements())
        {
            if (el.Name.LocalName == "key" && el.Value == key)
                return el.ElementsAfterSelf().FirstOrDefault();
        }
        return null;
    }

    public static string? GetString(XElement dict, string key) =>
        ChildValue(dict, key) is XElement e && e.Name.LocalName == "string" ? e.Value : null;

    public static XElement EnsureDict(XElement parentDict, string key)
    {
        var existing = ChildValue(parentDict, key);
        if (existing != null && existing.Name.LocalName == "dict") return existing;
        var k = new XElement("key", key);
        var d = new XElement("dict");
        parentDict.Add(k);
        parentDict.Add(d);
        return d;
    }

    public static void SetString(XElement dict, string key, string value)
    {
        foreach (var el in dict.Elements())
        {
            if (el.Name.LocalName == "key" && el.Value == key)
            {
                var next = el.ElementsAfterSelf().FirstOrDefault();
                if (next != null) next.ReplaceWith(new XElement("string", value));
                else el.AddAfterSelf(new XElement("string", value));
                return;
            }
        }
        dict.Add(new XElement("key", key));
        dict.Add(new XElement("string", value));
    }

    public static void SetData(XElement dict, string key, byte[] data)
    {
        string b64 = Convert.ToBase64String(data);
        foreach (var el in dict.Elements())
        {
            if (el.Name.LocalName == "key" && el.Value == key)
            {
                var next = el.ElementsAfterSelf().FirstOrDefault();
                if (next != null) next.ReplaceWith(new XElement("data", b64));
                else el.AddAfterSelf(new XElement("data", b64));
                return;
            }
        }
        dict.Add(new XElement("key", key));
        dict.Add(new XElement("data", b64));
    }

    public static void ValidateWhateverXeForInstall(string configPlistPath)
    {
        if (!File.Exists(configPlistPath))
            throw new FileNotFoundException("目标 EFI/OC 下缺少 config.plist，已中止安装", configPlistPath);
        var doc = LoadXml(configPlistPath);
        var root = RootDict(doc);
        var kernel = ChildValue(root, "Kernel");
        var add = kernel != null ? ChildValue(kernel, "Add") : null;
        if (add == null || add.Name.LocalName != "array")
            throw new InvalidDataException("config.plist 中缺少 Kernel/Add 数组，已中止安装");

        bool wexEnabled = false;
        foreach (var d in add.Elements("dict"))
        {
            string bp = GetString(d, "BundlePath") ?? "";
            var en = ChildValue(d, "Enabled");
            bool enabled = en != null && en.Name.LocalName == "true";
            if (enabled && (bp.Contains("WhateverGreen.kext", StringComparison.OrdinalIgnoreCase) || bp.Contains("NootedGreen.kext", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"检测到冲突驱动 {bp} 处于启用状态（不能与 WhateverXe 同时启用），已拒绝安装");
            if (enabled && string.Equals(bp, "WhateverXe.kext", StringComparison.OrdinalIgnoreCase))
                wexEnabled = true;
        }
        if (!wexEnabled)
            throw new InvalidOperationException("目标 config.plist 的 Kernel/Add 中未启用 WhateverXe.kext，已拒绝写入以避免无显卡加速启动");
    }

    public static void WriteGeneratedSerials(string configPlistPath, SerialSet s)
    {
        var doc = LoadXml(configPlistPath);
        var root = RootDict(doc);
        var pi = EnsureDict(root, "PlatformInfo");
        var gen = EnsureDict(pi, "Generic");
        SetString(gen, "MLB", s.MLB);
        SetString(gen, "SystemSerialNumber", s.Serial);
        SetString(gen, "SystemUUID", s.UUID);
        SetData(gen, "ROM", s.ROM);
        doc.Save(configPlistPath, SaveOptions.None);
        _ = LoadXml(configPlistPath); // verify parseable after save
    }
}
