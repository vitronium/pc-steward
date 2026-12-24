using PcSteward.Core.Models;
using PcSteward.Core.Security;

namespace PcSteward.Core.Services;

/// <summary>
/// Verified official vendor driver portals covering the 10 supported hardware and OEM vendors.
/// Every URL is strictly validated against SecurityPolicyGuard's HTTPS vendor allowlist.
/// </summary>
public static class OfficialVendorCatalog
{
    public static readonly IReadOnlyList<VendorPortalInfo> SupportedVendors =
    [
        CreateVerified(
            "Intel",
            "https://www.intel.com/content/www/us/en/download-center/home.html",
            "Chipset, Wi-Fi, Ethernet, Integrated & Arc Graphics, Thunderbolt",
            "Match by exact PCI Device ID and Windows build. On OEM laptops, verify OEM customizations before replacing OEM-validated graphics or Wi-Fi drivers.",
            ["VEN_8086"],
            ["Intel"]),
        CreateVerified(
            "AMD",
            "https://www.amd.com/en/support/download/drivers.html",
            "Radeon Graphics, Ryzen Chipset, Integrated APU Drivers",
            "Match GPU architecture and Windows 10/11 64-bit build. Prefer WHQL-signed releases.",
            ["VEN_1002", "VEN_1022"],
            ["AMD", "Advanced Micro Devices"]),
        CreateVerified(
            "NVIDIA",
            "https://www.nvidia.com/en-us/drivers/",
            "GeForce / RTX / Workstation Graphics & Audio Drivers",
            "Verify Game Ready vs. Studio WHQL branch and exact GPU series.",
            ["VEN_10DE"],
            ["NVIDIA"]),
        CreateVerified(
            "Dell",
            "https://www.dell.com/support/home/en-us/products",
            "Dell Latitude, XPS, Inspiron, Precision, Alienware OEM Drivers",
            "Match by exact laptop model and Windows version; avoid unrequested BIOS flashes unless resolving a documented hardware bug or security advisory.",
            [],
            ["Dell", "Alienware"]),
        CreateVerified(
            "HP",
            "https://support.hp.com/us-en/drivers",
            "HP EliteBook, ProBook, Spectre, Envy, Pavilion, OMEN OEM Drivers",
            "Select exact product model and OS build on HP Support.",
            [],
            ["HP", "Hewlett-Packard", "Hewlett Packard", "OMEN"]),
        CreateVerified(
            "Lenovo",
            "https://pcsupport.lenovo.com/us/en/products",
            "Lenovo ThinkPad, ThinkBook, IdeaPad, Yoga, Legion OEM Drivers",
            "Prefer WHQL OEM packages matching your exact machine type.",
            [],
            ["Lenovo", "ThinkPad", "IdeaPad", "Yoga", "Legion"]),
        CreateVerified(
            "ASUS",
            "https://www.asus.com/support/download-center/",
            "ASUS ZenBook, VivoBook, ExpertBook, ROG, TUF & Motherboards",
            "Match exact laptop/motherboard revision and Windows 10/11 64-bit.",
            [],
            ["ASUS", "ASUSTeK"]),
        CreateVerified(
            "Acer",
            "https://www.acer.com/us-en/support/drivers-and-manuals",
            "Acer Swift, Aspire, TravelMate, Predator, Nitro OEM Drivers",
            "Match exact model series and OS build.",
            [],
            ["Acer", "Predator"]),
        CreateVerified(
            "MSI",
            "https://www.msi.com/support/download",
            "MSI Prestige, Summit, Stealth, Katana, Raider & Motherboards",
            "Verify exact laptop/board SKU and avoid forced firmware flashes.",
            [],
            ["MSI", "Micro-Star"]),
        CreateVerified(
            "Microsoft Surface",
            "https://support.microsoft.com/en-us/surface/download-drivers-and-firmware-for-surface-09bb2e09-2a4b-cb69-0951-078a7739e120",
            "Official Microsoft Surface MSI Driver Packages",
            "Surface devices receive vetted drivers through Windows Update and official Microsoft Surface MSI packs.",
            [],
            ["Surface"])
    ];

    public static VendorPortalInfo? MatchVendor(
        IEnumerable<string> hardwareIds,
        string? driverManufacturer,
        string? systemManufacturer,
        string? systemModel)
    {
        // 1. Match silicon vendor via PCI/ACPI hardware IDs first for GPUs, Wi-Fi, Chipset
        foreach (string hwid in hardwareIds)
        {
            foreach (VendorPortalInfo vendor in SupportedVendors)
            {
                if (vendor.PciVendorIds.Any(vid => hwid.Contains(vid, StringComparison.OrdinalIgnoreCase)))
                {
                    return vendor;
                }
            }
        }

        // 2. Match Surface specifically if system model indicates Surface
        if (!string.IsNullOrWhiteSpace(systemModel) &&
            systemModel.Contains("Surface", StringComparison.OrdinalIgnoreCase))
        {
            return SupportedVendors.First(v => v.VendorName == "Microsoft Surface");
        }

        // 3. Match by device manufacturer string
        if (!string.IsNullOrWhiteSpace(driverManufacturer))
        {
            foreach (VendorPortalInfo vendor in SupportedVendors)
            {
                if (vendor.SystemManufacturerKeywords.Any(kw =>
                    driverManufacturer.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                {
                    return vendor;
                }
            }
        }

        // 4. Match OEM laptop/system manufacturer for OEM-integrated devices
        if (!string.IsNullOrWhiteSpace(systemManufacturer))
        {
            foreach (VendorPortalInfo vendor in SupportedVendors)
            {
                if (vendor.SystemManufacturerKeywords.Any(kw =>
                    systemManufacturer.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                {
                    return vendor;
                }
            }
        }

        return null;
    }

    private static VendorPortalInfo CreateVerified(
        string vendorName,
        string portalUrl,
        string supportScope,
        string verificationNote,
        IReadOnlyList<string> pciVendorIds,
        IReadOnlyList<string> manufacturerKeywords)
    {
        SecurityPolicyGuard.EnsureOfficialDriverUrl(portalUrl);
        return new VendorPortalInfo(
            vendorName,
            portalUrl,
            supportScope,
            verificationNote,
            pciVendorIds,
            manufacturerKeywords);
    }
}
