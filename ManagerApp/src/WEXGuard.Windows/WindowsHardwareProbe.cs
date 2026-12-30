using System.Diagnostics;
using System.Management;
using WEXGuard.Core;

namespace WEXGuard.Manager.Windows;

public static class WindowsHardwareProbe
{
    private static string WmiSingle(string query, string prop)
    {
        try
        {
            using var s = new ManagementObjectSearcher(query);
            foreach (ManagementObject o in s.Get())
            {
                var v = o[prop]?.ToString();
                if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
            }
        }
        catch { }
        return "";
    }

    private static string PsCim(string script)
    {
        try
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command " + "\"" + script.Replace("\"", "\\\"") + "\"")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            string outS = p.StandardOutput.ReadToEnd();
            p.WaitForExit(12000);
            return outS.Trim();
        }
        catch { return ""; }
    }

    public static HardwareProfile Read()
    {
        var p = new HardwareProfile
        {
            Manufacturer = WmiSingle("SELECT Manufacturer FROM Win32_ComputerSystem", "Manufacturer"),
            Model = WmiSingle("SELECT Model FROM Win32_ComputerSystem", "Model"),
            BoardProduct = WmiSingle("SELECT Product FROM Win32_BaseBoard", "Product"),
            BoardManufacturer = WmiSingle("SELECT Manufacturer FROM Win32_BaseBoard", "Manufacturer"),
            CpuName = WmiSingle("SELECT Name FROM Win32_Processor", "Name"),
        };
        // root\wmi MS_SystemInformation (optional, wrapped safely)
        try
        {
            using var ms = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\wmi"), new ObjectQuery("SELECT SystemProductName, SystemFamily, SystemSKU FROM MS_SystemInformation"));
            foreach (ManagementObject o in ms.Get())
            {
                p.SystemProductName = o["SystemProductName"]?.ToString()?.Trim() ?? "";
                p.SystemFamily = o["SystemFamily"]?.ToString()?.Trim() ?? "";
                p.SystemSku = o["SystemSKU"]?.ToString()?.Trim() ?? "";
                break;
            }
        }
        catch { }

        // GPU PCI IDs: Win32_VideoController PNPDeviceID + full Win32_PnPEntity scan for VEN_8086&DEV_46A3
        var gpuIds = new List<string>();
        try
        {
            using var vs = new ManagementObjectSearcher("SELECT PNPDeviceID, Name FROM Win32_VideoController");
            foreach (ManagementObject o in vs.Get())
                if (o["PNPDeviceID"] != null) gpuIds.Add(o["PNPDeviceID"]!.ToString()!);
        }
        catch { }
        try
        {
            using var ps = new ManagementObjectSearcher("SELECT PNPDeviceID, Name FROM Win32_PnPEntity");
            foreach (ManagementObject o in ps.Get())
            {
                string id = o["PNPDeviceID"]?.ToString() ?? "";
                if (id.Contains("DEV_46A3", StringComparison.OrdinalIgnoreCase) || id.Contains("VEN_8086", StringComparison.OrdinalIgnoreCase))
                    gpuIds.Add(id);
            }
        }
        catch { }
        p.GpuPciIds = gpuIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (string.IsNullOrWhiteSpace(p.BoardProduct))
        {
            p.BoardProduct = PsCim("(Get-CimInstance Win32_BaseBoard).Product");
        }
        if (string.IsNullOrWhiteSpace(p.Manufacturer) || string.IsNullOrWhiteSpace(p.Model))
        {
            // PowerShell CIM fallback if WMI service/provider partially restricted
            string mfr = PsCim("(Get-CimInstance Win32_ComputerSystem).Manufacturer");
            string mdl = PsCim("(Get-CimInstance Win32_ComputerSystem).Model");
            if (string.IsNullOrWhiteSpace(p.Manufacturer)) p.Manufacturer = mfr;
            if (string.IsNullOrWhiteSpace(p.Model)) p.Model = mdl;
        }
        return p;
    }
}
