namespace AnticheatManager.Models;

public sealed class AppSettings
{
    /// <summary>
    /// VALSEC = "Valorant Security". Only matters for flagged Valorant accounts: when Vanguard
    /// demands extra virtualization security (VBS, HVCI, IOMMU, SVM/VT-x, NX), set this ON so
    /// the Valorant preset turns it on. Otherwise OFF = max FPS / lowest overhead (Vanguard
    /// still runs either way).
    /// </summary>
    public bool ValorantSecurityOn { get; set; }

    /// <summary>When false, firmware/BIOS writes are skipped entirely and only Windows settings are changed.</summary>
    public bool AttemptBiosWrites { get; set; } = true;
}
