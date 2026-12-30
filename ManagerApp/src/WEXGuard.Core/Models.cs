namespace WEXGuard.Core;

public sealed class HardwareProfile
{
    public string Manufacturer { get; set; } = "";
    public string Model { get; set; } = "";
    public string BoardProduct { get; set; } = "";
    public string BoardManufacturer { get; set; } = "";
    public string SystemProductName { get; set; } = "";
    public string SystemFamily { get; set; } = "";
    public string SystemSku { get; set; } = "";
    public string CpuName { get; set; } = "";
    public List<string> GpuPciIds { get; set; } = new();
}

public sealed class MacHardwareProfile
{
    public string CpuBrand { get; set; } = "";
    public List<string> PciVendorDevicePairs { get; set; } = new(); // format "8086:46A3" lowercase ok
    public string HwModel { get; set; } = ""; // MacBookPro16,2 is spoofed and intentionally NOT trusted
}

public sealed record GateResult(bool Allowed, List<string> Passed, List<string> Failures);

public sealed class HardwareMismatchException : Exception
{
    public HardwareMismatchException(string message) : base(message) { }
}

public sealed class InstallOutcome
{
    public string BackupDir { get; set; } = "";
    public string BinarySha256 { get; set; } = "";
    public string Label { get; set; } = "";
    public string Message { get; set; } = "";
    public int AffectedFiles { get; set; }
}

public sealed class SerialSet
{
    public string MLB { get; set; } = "";
    public string Serial { get; set; } = "";
    public string UUID { get; set; } = "";
    public byte[] ROM { get; set; } = Array.Empty<byte>();
}
