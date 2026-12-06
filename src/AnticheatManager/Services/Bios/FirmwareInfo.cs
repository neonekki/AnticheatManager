using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Management.Infrastructure;
using Microsoft.Win32;

namespace AnticheatManager.Services.Bios;

public enum CpuVendor
{
    Unknown,
    Intel,
    Amd
}

/// <summary>
/// Board identity plus the CPU vendor, so firmware setting names can be shown the way the
/// user's platform actually spells them (SVM on AMD, Intel VT-x on Intel).
/// </summary>
public sealed record BoardInfo(
    string Vendor,
    string Board,
    string BiosVersion,
    CpuVendor CpuVendor = CpuVendor.Unknown,
    string CpuName = "");

public static class FirmwareInfo
{
    private static readonly Lazy<(CpuVendor Vendor, string Name)> Cpu = new(QueryCpu);

    // Board identity (vendor/board/BIOS version) is fixed for the lifetime of the process,
    // so cache it instead of re-querying WMI on every refresh.
    private static readonly Lazy<BoardInfo> Board = new(QueryBoardInfo);

    public static BoardInfo GetBoardInfo() => Board.Value;

    private static BoardInfo QueryBoardInfo()
    {
        var vendor = "";
        var board = "";
        var bios = "";

        try
        {
            using var session = CimSession.Create(null);

            var system = session.QueryInstances(@"root\CIMV2", "WQL", "SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
            vendor = system?.CimInstanceProperties["Manufacturer"]?.Value?.ToString()?.Trim() ?? "";

            var baseBoard = session.QueryInstances(@"root\CIMV2", "WQL", "SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
            board = baseBoard?.CimInstanceProperties["Product"]?.Value?.ToString()?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(vendor))
            {
                vendor = baseBoard?.CimInstanceProperties["Manufacturer"]?.Value?.ToString()?.Trim() ?? "";
            }

            var biosInstance = session.QueryInstances(@"root\CIMV2", "WQL", "SELECT SMBIOSBIOSVersion FROM Win32_BIOS").FirstOrDefault();
            bios = biosInstance?.CimInstanceProperties["SMBIOSBIOSVersion"]?.Value?.ToString()?.Trim() ?? "";
        }
        catch
        {
            // Identity is informational only.
        }

        var cpu = Cpu.Value;
        return new BoardInfo(vendor, board, bios, cpu.Vendor, cpu.Name);
    }

    /// <summary>CPU vendor reported by firmware/SMBIOS, cached for the process lifetime.</summary>
    public static CpuVendor DetectCpuVendor() => Cpu.Value.Vendor;

    public static string GetCpuName() => Cpu.Value.Name;

    public static string PlatformName => DetectCpuVendor() switch
    {
        CpuVendor.Intel => "Intel",
        CpuVendor.Amd => "AMD",
        _ => "Unknown CPU"
    };

    public static string VirtualizationLabel => DetectCpuVendor() switch
    {
        CpuVendor.Intel => "Intel VT-x",
        CpuVendor.Amd => "SVM",
        _ => "SVM / Intel VT-x"
    };

    public static string IommuLabel => DetectCpuVendor() switch
    {
        CpuVendor.Intel => "Intel VT-d",
        CpuVendor.Amd => "IOMMU",
        _ => "IOMMU / Intel VT-d"
    };

    public static string NxLabel => DetectCpuVendor() switch
    {
        CpuVendor.Intel => "XD",
        CpuVendor.Amd => "NX",
        _ => "NX / XD"
    };

    private static (CpuVendor Vendor, string Name) QueryCpu()
    {
        try
        {
            using var session = CimSession.Create(null);
            var instance = session
                .QueryInstances(@"root\CIMV2", "WQL", "SELECT Manufacturer, Name FROM Win32_Processor")
                .FirstOrDefault();

            var manufacturer = instance?.CimInstanceProperties["Manufacturer"]?.Value?.ToString()?.Trim() ?? "";
            var name = instance?.CimInstanceProperties["Name"]?.Value?.ToString()?.Trim() ?? "";

            return (CpuVendorFrom(manufacturer, name), name);
        }
        catch
        {
            return (CpuVendor.Unknown, "");
        }
    }

    private static CpuVendor CpuVendorFrom(string manufacturer, string name)
    {
        var haystack = $"{manufacturer} {name}";

        if (haystack.Contains("intel", StringComparison.OrdinalIgnoreCase))
        {
            return CpuVendor.Intel;
        }

        if (haystack.Contains("amd", StringComparison.OrdinalIgnoreCase)
            || haystack.Contains("ryzen", StringComparison.OrdinalIgnoreCase)
            || haystack.Contains("threadripper", StringComparison.OrdinalIgnoreCase)
            || haystack.Contains("epyc", StringComparison.OrdinalIgnoreCase))
        {
            return CpuVendor.Amd;
        }

        return CpuVendor.Unknown;
    }

    public static string DetectVendor()
    {
        var info = GetBoardInfo();
        var haystack = $"{info.Vendor} {info.Board}".ToLowerInvariant();

        if (haystack.Contains("lenovo")) return "Lenovo";
        if (haystack.Contains("dell")) return "Dell";
        if (haystack.Contains("hewlett") || haystack.Contains("hp") || haystack.Contains("hp inc")) return "HP";
        if (haystack.Contains("asus") || haystack.Contains("asustek")) return "ASUS";
        if (haystack.Contains("msi") || haystack.Contains("micro-star")) return "MSI";
        if (haystack.Contains("gigabyte")) return "Gigabyte";
        if (haystack.Contains("asrock")) return "ASRock";

        return "Unknown";
    }

    public static string? GetSecureBootText()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (key?.GetValue("UEFISecureBootEnabled") is int value)
            {
                return value != 0 ? "On" : "Off";
            }
        }
        catch
        {
            // Fall through to the firmware variable.
        }

        var firmware = ReadSecureBootVariable();
        return firmware switch
        {
            true => "On",
            false => "Off",
            _ => "Unknown"
        };
    }

    private const string SecureBootGuid = "{8be4df61-93ca-11d2-aa0d-00e098032b8c}";

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetFirmwareEnvironmentVariableEx(
        string lpName, string lpGuid, byte[] pBuffer, uint nSize, out uint pdwAttributes);

    private static bool? ReadSecureBootVariable()
    {
        try
        {
            var buffer = new byte[8];
            var size = GetFirmwareEnvironmentVariableEx("SecureBoot", SecureBootGuid, buffer, (uint)buffer.Length, out _);
            if (size == 0)
            {
                return null;
            }

            return buffer[0] != 0;
        }
        catch
        {
            return null;
        }
    }

    public static string? QueryProcessorVirtualizationFirmwareEnabled()
    {
        try
        {
            using var session = CimSession.Create(null);
            var instance = session
                .QueryInstances(@"root\CIMV2", "WQL", "SELECT VirtualizationFirmwareEnabled FROM Win32_Processor")
                .FirstOrDefault();

            return instance?.CimInstanceProperties["VirtualizationFirmwareEnabled"]?.Value switch
            {
                true => "On",
                false => "Off",
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    public static string? QueryDataExecutionPrevention()
    {
        try
        {
            using var session = CimSession.Create(null);
            var instance = session
                .QueryInstances(@"root\CIMV2", "WQL", "SELECT DataExecutionPrevention_Available FROM Win32_OperatingSystem")
                .FirstOrDefault();

            return instance?.CimInstanceProperties["DataExecutionPrevention_Available"]?.Value switch
            {
                true => "On",
                false => "Off",
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    public static string NormalizeToggle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "Unknown";
        }

        var value = raw.Trim();
        if (Regex.IsMatch(value, @"^(enabled|on|auto)$", RegexOptions.IgnoreCase)) return "On";
        if (Regex.IsMatch(value, @"^(disabled|off)$", RegexOptions.IgnoreCase)) return "Off";
        return value;
    }
}

public static class TextFileIo
{
    public static (string Text, Encoding Encoding) ReadWithEncoding(string path)
    {
        var bytes = File.ReadAllBytes(path);

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return (new UnicodeEncoding(false, true).GetString(bytes, 2, bytes.Length - 2), new UnicodeEncoding(false, true));
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return (new UnicodeEncoding(true, true).GetString(bytes, 2, bytes.Length - 2), new UnicodeEncoding(true, true));
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), new UTF8Encoding(true));
        }

        return (Encoding.UTF8.GetString(bytes), new UTF8Encoding(false));
    }

    public static void WriteText(string path, string text, Encoding encoding, bool appendBom)
    {
        var preamble = appendBom ? encoding.GetPreamble() : Array.Empty<byte>();
        var body = encoding.GetBytes(text);

        using var stream = File.Create(path);
        stream.Write(preamble);
        stream.Write(body);
    }

    public static string[] SplitLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    public static string JoinLines(IEnumerable<string> lines, string originalText)
    {
        var newline = originalText.Contains("\r\n") ? "\r\n" : "\n";
        return string.Join(newline, lines);
    }
}
