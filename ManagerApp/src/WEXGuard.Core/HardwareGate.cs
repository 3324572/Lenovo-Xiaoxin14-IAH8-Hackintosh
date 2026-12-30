namespace WEXGuard.Core;

public static class HardwareGate
{
    public const string ExpectedModel = "83BF";
    public const string ExpectedBoard = "LNVNB161216";
    public const string ExpectedCpuToken = "i5-12450H";
    public const string ExpectedGpuPair = "8086:46a3";

    public static bool HasExpectedGpu(IEnumerable<string> ids)
    {
        foreach (var raw in ids ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string s = raw.Replace(" ", "").ToLowerInvariant();
            if (s.Contains("8086:46a3") || s.Contains("ven_8086&dev_46a3")) return true;
        }
        return false;
    }

    public static GateResult EvaluateWindows(HardwareProfile p)
    {
        var passed = new List<string>();
        var failed = new List<string>();

        if ((p.Manufacturer ?? "").ToUpperInvariant().Contains("LENOVO"))
            passed.Add("制造商 LENOVO 匹配");
        else
            failed.Add($"制造商不是联想（当前: {p.Manufacturer}）");

        bool modelOk = string.Equals((p.Model ?? "").Trim(), ExpectedModel, StringComparison.OrdinalIgnoreCase)
                    || string.Equals((p.SystemProductName ?? "").Trim(), ExpectedModel, StringComparison.OrdinalIgnoreCase);
        if (modelOk) passed.Add("机型代号 83BF（小新14 IAH8）匹配");
        else failed.Add($"机型代号不是 83BF（Model={p.Model}, SystemProductName={p.SystemProductName}）");

        if ((p.CpuName ?? "").ToLowerInvariant().Contains(ExpectedCpuToken.ToLowerInvariant()))
            passed.Add("CPU 为 i5-12450H");
        else
            failed.Add($"CPU 不是 i5-12450H（当前: {p.CpuName}）");

        if (HasExpectedGpu(p.GpuPciIds))
            passed.Add("核显 PCI ID 8086:46A3（UHD 48EU）匹配");
        else
            failed.Add($"未找到核显 8086:46A3（当前 PCI: {string.Join(", ", p.GpuPciIds ?? new List<string>())}）");

        if (!string.IsNullOrWhiteSpace(p.BoardProduct) && p.BoardProduct.Contains(ExpectedBoard, StringComparison.OrdinalIgnoreCase))
            passed.Add("主板料号 LNVNB161216 匹配");
        else
            failed.Add($"主板料号不是 LNVNB161216 或未读取到（当前: {(string.IsNullOrWhiteSpace(p.BoardProduct) ? "空" : p.BoardProduct)}）——主板料号必须明确匹配，拒绝跳过");

        return new GateResult(failed.Count == 0, passed, failed);
    }

    public static GateResult EvaluateMac(MacHardwareProfile p)
    {
        var passed = new List<string>();
        var failed = new List<string>();
        if ((p.CpuBrand ?? "").ToLowerInvariant().Contains(ExpectedCpuToken.ToLowerInvariant()))
            passed.Add("CPU Brand String 为 i5-12450H");
        else
            failed.Add($"CPU 不是 i5-12450H（当前: {p.CpuBrand}）");

        bool gpu = (p.PciVendorDevicePairs ?? new List<string>()).Any(x =>
            x.Replace("0x", "").Replace(" ", "").ToLowerInvariant() == ExpectedGpuPair);
        if (gpu) passed.Add("GPU PCI 8086:46A3 匹配（不依赖被 spoof 的 hw.model）");
        else failed.Add("未匹配到 PCI 8086:46A3 核显（hw.model 因伪装为 MacBookPro16,2 不作为识别依据）");

        return new GateResult(failed.Count == 0, passed, failed);
    }
}
