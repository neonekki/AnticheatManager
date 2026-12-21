namespace AnticheatManager.Services.Bios;

public static class BiosBackendResolver
{
    public static async Task<IBiosBackend> ResolveAsync(string toolDirectory, string workingDirectory, CancellationToken ct = default)
    {
        var reasons = new List<string>();

        try
        {
            var vendor = await Task.Run(FirmwareInfo.DetectVendor, ct);
            if (vendor is "Lenovo" or "HP" or "Dell")
            {
                var oem = new OemWmiBackend(vendor);
                if (await oem.IsSupportedAsync(ct))
                {
                    return oem;
                }

                reasons.Add($"{vendor} WMI provider unavailable");
            }
        }
        catch (Exception ex)
        {
            reasons.Add($"OEM WMI detection failed: {ex.Message}");
        }

        try
        {
            var scewin = new DynamicScewinBackend(toolDirectory, workingDirectory);
            if (await scewin.IsSupportedAsync(ct))
            {
                return scewin;
            }

            reasons.Add(File.Exists(Path.Combine(toolDirectory, "SCEWIN_64.exe"))
                ? "SCEWIN export failed (non-AMI firmware or NVRAM write-protected)"
                : "SCEWIN_64.exe not bundled");
        }
        catch (Exception ex)
        {
            reasons.Add($"SCEWIN detection failed: {ex.Message}");
        }

        return new ReadOnlyFallbackBackend(string.Join(". ", reasons) + ".");
    }
}
