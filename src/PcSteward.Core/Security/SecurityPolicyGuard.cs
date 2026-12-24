using System.Text.RegularExpressions;

namespace PcSteward.Core.Security;

public sealed class SecurityPolicyViolationException : InvalidOperationException
{
    public string PolicyRule { get; }

    public SecurityPolicyViolationException(string policyRule, string message)
        : base($"[Security Policy {policyRule}] {message}")
    {
        PolicyRule = policyRule;
    }
}

/// <summary>
/// Central non-negotiable security invariant enforcer.
/// Prevents PC Steward from weakening Windows security protections, touching personal
/// user files, contacting unverified third-party driver websites, or forcing firmware flashes.
/// </summary>
public static class SecurityPolicyGuard
{
    private static readonly Regex MultiBackslashRegex = new(@"\\{2,}", RegexOptions.Compiled);
    private static readonly Regex ControlSetAliasRegex = new(@"^SYSTEM\\ControlSet\d+\\", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex InfClassFirmwareRegex = new(@"^\s*Class\s*=\s*""?(Firmware|SystemFirmware|BIOS|UEFI)""?\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex InfCatalogDirectiveRegex = new(@"^\s*CatalogFile(?:\.(?:NTamd64|NTx86|NTarm64|NTia64|NT))?\s*=\s*""?([^""\r\n;]+)""?\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SafeCatalogFileNameRegex = new(@"^[A-Za-z0-9][A-Za-z0-9_\-\.]*\.cat$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex PerUserProtectedServicePrefixRegex = new(@"^(WebThreatDefUserSvc|SecurityHealthService)_[0-9A-Fa-f]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private const string FirmwareDeviceClassGuid = "f2e7dd72-6468-4e36-b6f1-6488f42c1b52";
    private const long MaxInfInspectionBytes = 10L * 1024 * 1024; // 10 MB safety cap

    /// <summary>
    /// Security and core OS services that PC Steward must NEVER disable, stop, or modify.
    /// </summary>
    public static readonly IReadOnlySet<string> ProtectedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend",
        "MDCoreSvc",
        "SecurityHealthService",
        "Sense",
        "WdNisSvc",
        "WdNisDrv",
        "WdBoot",
        "WdFilter",
        "WebThreatDefSvc",
        "WebThreatDefUserSvc",
        "mpssvc",
        "BFE",
        "wuauserv",
        "UsoSvc",
        "WaaSMedicSvc",
        "TrustedInstaller",
        "CryptSvc",
        "EventLog",
        "RpcSs",
        "DcomLaunch",
        "SamSs",
        "Winmgmt",
        "BDESVC",
        "wscsvc",
        "BITS",
        "DoSvc",
        "Appinfo",
        "SgrmBroker",
        "SgrmAgent",
        "TBS",
        "VaultSvc",
        "KeyIso",
        "LSM",
        "PlugPlay",
        "Power",
        "ProfSvc",
        "Schedule",
        "Dhcp",
        "Dnscache",
        "nsi"
    };

    /// <summary>
    /// Registry subkey prefixes protecting Windows Defender, Firewall, SmartScreen,
    /// Windows Update, UAC, BitLocker, LSA, and Core Isolation (HVCI). Writes are strictly prohibited.
    /// </summary>
    public static readonly IReadOnlyList<string> ProtectedRegistryPrefixes =
    [
        @"SOFTWARE\Microsoft\Windows Defender",
        @"SOFTWARE\Policies\Microsoft\Windows Defender",
        @"SOFTWARE\Policies\Microsoft\Windows Defender Security Center",
        @"SOFTWARE\Policies\Microsoft\Windows Defender SmartScreen",
        @"SOFTWARE\Policies\Microsoft\FVE",
        @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\AppHost",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SmartScreenEnabled",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Attachments",
        @"SOFTWARE\Policies\Microsoft\Windows\System",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
        @"SYSTEM\CurrentControlSet\Services\WinDefend",
        @"SYSTEM\CurrentControlSet\Services\MDCoreSvc",
        @"SYSTEM\CurrentControlSet\Services\WdNisSvc",
        @"SYSTEM\CurrentControlSet\Services\WdBoot",
        @"SYSTEM\CurrentControlSet\Services\WdFilter",
        @"SYSTEM\CurrentControlSet\Services\Sense",
        @"SYSTEM\CurrentControlSet\Services\SecurityHealthService",
        @"SYSTEM\CurrentControlSet\Services\WebThreatDefSvc",
        @"SYSTEM\CurrentControlSet\Services\mpssvc",
        @"SYSTEM\CurrentControlSet\Services\BFE",
        @"SYSTEM\CurrentControlSet\Services\wuauserv",
        @"SYSTEM\CurrentControlSet\Services\UsoSvc",
        @"SYSTEM\CurrentControlSet\Services\WaaSMedicSvc",
        @"SYSTEM\CurrentControlSet\Services\BDESVC",
        @"SYSTEM\CurrentControlSet\Services\wscsvc",
        @"SYSTEM\CurrentControlSet\Services\TrustedInstaller",
        @"SYSTEM\CurrentControlSet\Services\EventLog",
        @"SYSTEM\CurrentControlSet\Services\CryptSvc",
        @"SYSTEM\CurrentControlSet\Services\Appinfo",
        @"SYSTEM\CurrentControlSet\Services\SgrmBroker",
        @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy",
        @"SYSTEM\CurrentControlSet\Control\DeviceGuard",
        @"SYSTEM\CurrentControlSet\Control\Lsa"
    ];

    /// <summary>
    /// Registry value names controlling core Windows security features that must never be altered.
    /// </summary>
    public static readonly IReadOnlySet<string> ProtectedRegistryValueNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "DisableAntiSpyware",
        "DisableRealtimeMonitoring",
        "DisableBehaviorMonitoring",
        "DisableOnAccessProtection",
        "DisableScanOnRealtimeEnable",
        "DisableIOAVProtection",
        "DisableScriptScanning",
        "TamperProtection",
        "EnableSmartScreen",
        "SmartScreenEnabled",
        "EnableWebContentEvaluation",
        "EnableLUA",
        "ConsentPromptBehaviorAdmin",
        "PromptOnSecureDesktop",
        "NoAutoUpdate",
        "AUOptions",
        "DisableWindowsUpdateAccess",
        "EnableFirewall",
        "EnableVirtualizationBasedSecurity",
        "HypervisorEnforcedCodeIntegrity",
        "RunAsPPL",
        "SecurityHealth"
    };

    /// <summary>
    /// Strict allowlist of documented, reversible Windows registry subkeys that PC Steward is
    /// permitted to modify. Any write targeting an unlisted registry subkey is rejected.
    /// </summary>
    public static readonly IReadOnlySet<string> AllowedRegistryWriteSubKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy",
        @"Software\Microsoft\DirectX\UserGpuPreferences",
        @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications",
        @"Software\Microsoft\Windows\CurrentVersion\GameDVR",
        @"System\GameConfigStore",
        @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization",
        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        @"Software\Microsoft\GameBar",
        @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
        @"SYSTEM\CurrentControlSet\Control\FileSystem",
        @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
        @"Software\Microsoft\Windows\CurrentVersion\Privacy",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
        @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
        @"Software\Microsoft\Siuf\Rules",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32"
    };

    /// <summary>
    /// Official vendor HTTPS host allowlist for driver source verification.
    /// Third-party driver aggregator websites are rejected.
    /// </summary>
    public static readonly IReadOnlyList<string> AllowedOfficialVendorDomains =
    [
        "microsoft.com",
        "windowsupdate.com",
        "catalog.update.microsoft.com",
        "support.microsoft.com",
        "intel.com",
        "amd.com",
        "nvidia.com",
        "dell.com",
        "hp.com",
        "support.hp.com",
        "lenovo.com",
        "pcsupport.lenovo.com",
        "asus.com",
        "acer.com",
        "msi.com"
    ];

    public static readonly IReadOnlySet<string> BlockedFirmwareDeviceClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Firmware",
        "SystemFirmware",
        "BIOS",
        "UEFI"
    };

    /// <summary>
    /// Property names representing persistent hardware identifiers that PC Steward
    /// must never collect, store, or transmit.
    /// </summary>
    public static readonly IReadOnlySet<string> ProhibitedIdentifierPropertyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "SerialNumber",
        "UUID",
        "ProcessorId",
        "MACAddress",
        "IdentifyingNumber",
        "MachineGuid"
    };

    public static void EnsureServiceModificationAllowed(string serviceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        if (serviceName.Any(char.IsControl))
        {
            throw new SecurityPolicyViolationException(
                "SEC-SVC-002",
                "Service name contains invalid control characters.");
        }

        string trimmed = serviceName.Trim();
        if (ProtectedServices.Contains(trimmed) || PerUserProtectedServicePrefixRegex.IsMatch(trimmed))
        {
            throw new SecurityPolicyViolationException(
                "SEC-SVC-001",
                $"Service '{serviceName}' is a protected Windows security or core reliability service and cannot be modified by PC Steward.");
        }
    }

    /// <summary>
    /// Canonicalizes a registry subkey path for security policy inspection by normalizing slashes,
    /// collapsing repeated backslashes, trimming segment whitespace, and removing optional hive prefixes.
    /// </summary>
    public static string NormalizeRegistrySubKey(string subKeyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subKeyPath);

        if (subKeyPath.Any(char.IsControl))
        {
            throw new SecurityPolicyViolationException(
                "SEC-REG-004",
                "Registry path contains invalid control characters.");
        }

        string replaced = subKeyPath.Replace('/', '\\');
        string collapsed = MultiBackslashRegex.Replace(replaced, @"\").Trim().Trim('\\');

        // Trim whitespace around individual path segments to block padded bypass attempts
        string[] rawSegments = collapsed.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < rawSegments.Length; i++)
        {
            rawSegments[i] = rawSegments[i].Trim();
            if (rawSegments[i] is "." or "..")
            {
                throw new SecurityPolicyViolationException(
                    "SEC-REG-004",
                    $"Registry path '{subKeyPath}' contains disallowed traversal segments.");
            }
        }

        string normalized = string.Join('\\', rawSegments);

        // Strip optional hive prefix if a caller supplied an absolute registry path
        string[] hivePrefixes =
        [
            @"HKEY_LOCAL_MACHINE\",
            @"HKLM\",
            @"HKEY_CURRENT_USER\",
            @"HKCU\",
            @"HKEY_CLASSES_ROOT\",
            @"HKCR\",
            @"HKEY_USERS\",
            @"HKU\",
            @"HKEY_CURRENT_CONFIG\",
            @"HKCC\"
        ];

        foreach (string hivePrefix in hivePrefixes)
        {
            if (normalized.StartsWith(hivePrefix, StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized[hivePrefix.Length..];
                break;
            }
        }

        return normalized;
    }

    public static void EnsureRegistryWriteAllowed(string subKeyPath, string valueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subKeyPath);

        string normalized = NormalizeRegistrySubKey(subKeyPath);

        // Map ControlSet001/002/... and WOW6432Node aliases onto canonical security-check paths
        string securityCanonical = ControlSetAliasRegex.Replace(normalized, @"SYSTEM\CurrentControlSet\");
        string wowCanonical = securityCanonical.StartsWith(@"SOFTWARE\WOW6432Node\", StringComparison.OrdinalIgnoreCase)
            ? @"SOFTWARE\" + securityCanonical[@"SOFTWARE\WOW6432Node\".Length..]
            : securityCanonical;

        foreach (string prefix in ProtectedRegistryPrefixes)
        {
            if (MatchesRegistryPrefix(normalized, prefix) ||
                MatchesRegistryPrefix(securityCanonical, prefix) ||
                MatchesRegistryPrefix(wowCanonical, prefix))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-REG-001",
                    $"Registry path '{normalized}' is protected to preserve Windows Defender, Firewall, SmartScreen, Windows Update, UAC, BitLocker, or Core Isolation.");
            }
        }

        string trimmedValue = (valueName ?? string.Empty).Trim();
        if (trimmedValue.Any(char.IsControl))
        {
            throw new SecurityPolicyViolationException(
                "SEC-REG-004",
                "Registry value name contains invalid control characters.");
        }

        if (ProtectedRegistryValueNames.Contains(trimmedValue))
        {
            throw new SecurityPolicyViolationException(
                "SEC-REG-002",
                $"Registry value '{trimmedValue}' controls a core Windows security protection and cannot be modified.");
        }

        if (normalized.Contains(@"StartupApproved\", StringComparison.OrdinalIgnoreCase) &&
            (trimmedValue.Contains("SecurityHealth", StringComparison.OrdinalIgnoreCase) ||
             trimmedValue.Contains("WindowsDefender", StringComparison.OrdinalIgnoreCase) ||
             trimmedValue.Contains("MsMpEng", StringComparison.OrdinalIgnoreCase)))
        {
            throw new SecurityPolicyViolationException(
                "SEC-REG-002",
                $"Startup approval entry '{trimmedValue}' belongs to Windows Security and cannot be modified.");
        }

        // Reject raw non-canonical syntax (e.g. double backslashes or forward slashes) on write calls
        if (subKeyPath.Contains('/') || subKeyPath.Contains(@"\\", StringComparison.Ordinal))
        {
            throw new SecurityPolicyViolationException(
                "SEC-REG-004",
                $"Registry path '{subKeyPath}' must use clean single-backslash canonical syntax.");
        }

        // Enforce strict allowlist of documented, reversible registry subkeys
        if (!AllowedRegistryWriteSubKeys.Contains(normalized))
        {
            throw new SecurityPolicyViolationException(
                "SEC-REG-003",
                $"Registry path '{normalized}' is not on PC Steward's strict allowlist of documented, reversible optimization keys.");
        }
    }

    public static void EnsureOfficialDriverUrl(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        if (url.Any(char.IsControl) || url.Any(char.IsWhiteSpace))
        {
            throw new SecurityPolicyViolationException("SEC-NET-001", $"Invalid driver source URL containing whitespace or control characters: '{url}'.");
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            throw new SecurityPolicyViolationException("SEC-NET-001", $"Invalid driver source URL: '{url}'.");
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityPolicyViolationException("SEC-NET-002", $"Driver source URL must use HTTPS: '{url}'.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new SecurityPolicyViolationException("SEC-NET-005", $"Driver source URL must not contain embedded user credentials: '{url}'.");
        }

        if (!uri.IsDefaultPort)
        {
            throw new SecurityPolicyViolationException("SEC-NET-006", $"Driver source URL must use the standard HTTPS port (443): '{url}'.");
        }

        if (uri.HostNameType != UriHostNameType.Dns)
        {
            throw new SecurityPolicyViolationException("SEC-NET-003", $"Driver source URL must use an official DNS hostname, not an IP literal: '{url}'.");
        }

        string host = uri.Host.ToLowerInvariant();
        if (host.EndsWith('.') || !string.Equals(uri.Host, uri.IdnHost, StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityPolicyViolationException(
                "SEC-NET-004",
                $"Host '{host}' failed canonical DNS validation.");
        }

        bool allowed = AllowedOfficialVendorDomains.Any(domain =>
            host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));

        if (!allowed)
        {
            throw new SecurityPolicyViolationException(
                "SEC-NET-004",
                $"Host '{host}' is not on the verified official vendor allowlist. Third-party driver websites are blocked.");
        }
    }

    public static void EnsureNotFirmwareDriverClass(string? deviceClass, string? deviceName = null)
    {
        if (!string.IsNullOrWhiteSpace(deviceClass) && BlockedFirmwareDeviceClasses.Contains(deviceClass.Trim()))
        {
            throw new SecurityPolicyViolationException(
                "SEC-DRV-001",
                $"Device class '{deviceClass}' represents system firmware/BIOS. PC Steward never forces BIOS or firmware updates.");
        }

        if (!string.IsNullOrWhiteSpace(deviceName) &&
            (deviceName.Contains("System Firmware", StringComparison.OrdinalIgnoreCase) ||
             deviceName.Contains("UEFI Firmware", StringComparison.OrdinalIgnoreCase) ||
             deviceName.Contains("BIOS Update", StringComparison.OrdinalIgnoreCase) ||
             deviceName.Contains("UEFI Capsule", StringComparison.OrdinalIgnoreCase)))
        {
            throw new SecurityPolicyViolationException(
                "SEC-DRV-002",
                $"Device '{deviceName}' appears to be system firmware/BIOS. PC Steward never automates firmware flashes.");
        }
    }

    /// <summary>
    /// Inspects raw Windows .inf content to ensure the package does not declare a firmware/BIOS
    /// device class, GUID_DEVCLASS_FIRMWARE, or UEFI ESRT firmware resource hardware IDs.
    /// </summary>
    public static void EnsureInfContentIsNotFirmware(string infContent, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(infContent);
        string label = string.IsNullOrWhiteSpace(sourceName) ? "INF package" : sourceName;

        using var reader = new StringReader(infContent);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            int commentIdx = rawLine.IndexOf(';');
            string line = (commentIdx >= 0 ? rawLine[..commentIdx] : rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (InfClassFirmwareRegex.IsMatch(line))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-DRV-003",
                    $"'{label}' declares a firmware/BIOS device class inside the INF file ('{line}'). PC Steward never automates firmware flashes.");
            }

            if (line.Contains(FirmwareDeviceClassGuid, StringComparison.OrdinalIgnoreCase))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-DRV-004",
                    $"'{label}' references GUID_DEVCLASS_FIRMWARE ({{{FirmwareDeviceClassGuid}}}). PC Steward never automates UEFI/BIOS firmware updates.");
            }

            if (line.Contains(@"UEFI\RES_", StringComparison.OrdinalIgnoreCase))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-DRV-004",
                    $"'{label}' targets a UEFI ESRT firmware resource hardware ID. PC Steward never automates firmware flashes.");
            }
        }
    }

    /// <summary>
    /// Reads an .inf file from disk (supporting UTF-8 and UTF-16 encodings) and validates that
    /// its contents do not represent a firmware/BIOS capsule package.
    /// </summary>
    public static void EnsureInfFileIsNotFirmware(string infFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(infFilePath);

        var fi = new FileInfo(infFilePath);
        if (!fi.Exists)
        {
            throw new FileNotFoundException($"INF file not found: '{infFilePath}'.", infFilePath);
        }

        if (fi.Length > MaxInfInspectionBytes)
        {
            throw new SecurityPolicyViolationException(
                "SEC-DRV-005",
                $"INF file '{infFilePath}' exceeds maximum safe inspection size ({MaxInfInspectionBytes} bytes).");
        }

        using var reader = new StreamReader(infFilePath, detectEncodingFromByteOrderMarks: true);
        string content = reader.ReadToEnd();
        EnsureInfContentIsNotFirmware(content, Path.GetFileName(infFilePath));
    }

    /// <summary>
    /// Extracts safe, declared CatalogFile(.NT*) filenames from the [Version] section of a Windows .inf file.
    /// Rejects path traversal, directory separators, or non-.cat references.
    /// </summary>
    public static IReadOnlyList<string> ExtractDeclaredCatalogFiles(string infContent)
    {
        ArgumentNullException.ThrowIfNull(infContent);

        var catalogs = new List<string>();
        bool inVersionSection = false;

        using var reader = new StringReader(infContent);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            int commentIdx = rawLine.IndexOf(';');
            string line = (commentIdx >= 0 ? rawLine[..commentIdx] : rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inVersionSection = line.Equals("[Version]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inVersionSection)
            {
                continue;
            }

            Match m = InfCatalogDirectiveRegex.Match(line);
            if (!m.Success)
            {
                continue;
            }

            string candidate = m.Groups[1].Value.Trim();
            if (candidate.Contains('\\') ||
                candidate.Contains('/') ||
                candidate.Contains(':') ||
                candidate.Contains("..", StringComparison.Ordinal) ||
                !SafeCatalogFileNameRegex.IsMatch(candidate))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-DRV-006",
                    $"INF declares an unsafe or traversal CatalogFile reference: '{candidate}'.");
            }

            if (!catalogs.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                catalogs.Add(candidate);
            }
        }

        return catalogs;
    }

    /// <summary>
    /// Validates a local file path used for driver package verification, installation, or rollback.
    /// Blocks UNC paths, device/extended prefixes, alternate data streams, and reparse points.
    /// </summary>
    public static string ValidateLocalPackagePath(string path, string expectedExtension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        RejectUnsafeWindowsPathSyntax(path, "SEC-DRV-007");

        string fullPath = Path.GetFullPath(path);
        RejectUnsafeWindowsPathSyntax(fullPath, "SEC-DRV-007");

        string ext = Path.GetExtension(fullPath);
        if (!ext.Equals(expectedExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityPolicyViolationException(
                "SEC-DRV-007",
                $"Package file '{fullPath}' must have extension '{expectedExtension}'.");
        }

        if (File.Exists(fullPath) || Directory.Exists(fullPath))
        {
            if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
            {
                throw new SecurityPolicyViolationException(
                    "SEC-DRV-007",
                    $"Package path '{fullPath}' is a symbolic link or reparse point and is rejected.");
            }
        }

        string? parentDir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(parentDir) && Directory.Exists(parentDir))
        {
            if ((File.GetAttributes(parentDir) & FileAttributes.ReparsePoint) != 0)
            {
                throw new SecurityPolicyViolationException(
                    "SEC-DRV-007",
                    $"Package directory '{parentDir}' is a symbolic link or junction point and is rejected.");
            }
        }

        return fullPath;
    }

    /// <summary>
    /// Validates that a file path proposed for cleanup resides strictly inside an explicitly
    /// allowlisted temporary root, never touches personal or OS-critical folders, has no unsafe
    /// syntax (UNC/device/ADS), and does not traverse reparse points/symlinks/junctions anywhere
    /// along the path.
    /// </summary>
    public static void EnsureSafeCleanupPath(string candidatePath, IEnumerable<string> allowedRootDirectories)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(candidatePath);
        RejectUnsafeWindowsPathSyntax(candidatePath, "SEC-FS-004");

        string fullCandidate = Path.GetFullPath(candidatePath);
        RejectUnsafeWindowsPathSyntax(fullCandidate, "SEC-FS-004");

        string[] forbiddenRoots = GetForbiddenCleanupRoots();
        EnsurePathNotInsideForbiddenRoots(fullCandidate, forbiddenRoots);

        string? matchedRoot = null;
        foreach (string root in allowedRootDirectories)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            RejectUnsafeWindowsPathSyntax(root, "SEC-FS-004");
            string fullRoot = Path.GetFullPath(root);
            EnsurePathNotInsideForbiddenRoots(fullRoot, forbiddenRoots);

            string normalizedRoot = EnsureTrailingSeparator(fullRoot);
            if (fullCandidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) &&
                !fullCandidate.Equals(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                matchedRoot = fullRoot;
                break;
            }
        }

        if (matchedRoot is null)
        {
            throw new SecurityPolicyViolationException(
                "SEC-FS-002",
                $"Path '{fullCandidate}' is outside the explicitly allowlisted temporary directories.");
        }

        // Check matchedRoot, EVERY intermediate directory between matchedRoot and fullCandidate,
        // and fullCandidate itself for symbolic links / NTFS junctions / mount points.
        EnsureNoReparsePointsInHierarchy(matchedRoot, fullCandidate, forbiddenRoots);
    }

    public static bool IsSafePowerSchemeGuid(string guidText)
    {
        return !string.IsNullOrWhiteSpace(guidText) &&
               guidText.Length == 36 &&
               Guid.TryParseExact(guidText, "D", out Guid parsed) &&
               parsed != Guid.Empty;
    }

    private static bool MatchesRegistryPrefix(string normalizedPath, string prefix)
    {
        return normalizedPath.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
               normalizedPath.StartsWith(prefix + @"\", StringComparison.OrdinalIgnoreCase);
    }

    private static void RejectUnsafeWindowsPathSyntax(string path, string policyRule)
    {
        if (path.Any(char.IsControl))
        {
            throw new SecurityPolicyViolationException(policyRule, "Path contains invalid control characters.");
        }

        string trimmed = path.TrimStart();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            throw new SecurityPolicyViolationException(
                policyRule,
                $"UNC, device, or extended-length paths ('{path}') are not permitted.");
        }

        // Reject Alternate Data Streams (any colon after the drive letter index 1)
        int colonAfterDrive = path.IndexOf(':', startIndex: Math.Min(path.Length, 2));
        if (colonAfterDrive >= 0)
        {
            throw new SecurityPolicyViolationException(
                policyRule,
                $"Alternate Data Stream or invalid colon syntax detected in path '{path}'.");
        }
    }

    private static string[] GetForbiddenCleanupRoots()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        return
        [
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Favorites),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.SystemDirectory,
            string.IsNullOrWhiteSpace(windowsDir) ? string.Empty : Path.Combine(windowsDir, "SysWOW64"),
            string.IsNullOrWhiteSpace(userProfile) ? string.Empty : Path.Combine(userProfile, "Downloads"),
            string.IsNullOrWhiteSpace(userProfile) ? string.Empty : Path.Combine(userProfile, "OneDrive"),
            string.IsNullOrWhiteSpace(localAppData) ? string.Empty : Path.Combine(localAppData, "PcSteward")
        ];
    }

    private static void EnsurePathNotInsideForbiddenRoots(string fullPath, string[] forbiddenRoots)
    {
        foreach (string forbidden in forbiddenRoots)
        {
            if (string.IsNullOrWhiteSpace(forbidden))
            {
                continue;
            }

            string fullForbidden = Path.GetFullPath(forbidden);
            string normalizedForbidden = EnsureTrailingSeparator(fullForbidden);
            if (fullPath.Equals(fullForbidden, StringComparison.OrdinalIgnoreCase) ||
                fullPath.StartsWith(normalizedForbidden, StringComparison.OrdinalIgnoreCase))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-FS-001",
                    $"Path '{fullPath}' is inside a protected personal, system, or application-journal directory and cannot be deleted.");
            }
        }
    }

    private static void EnsureNoReparsePointsInHierarchy(string matchedRoot, string fullCandidate, string[] forbiddenRoots)
    {
        string normalizedRoot = EnsureTrailingSeparator(matchedRoot);
        string relative = fullCandidate[normalizedRoot.Length..];
        string[] segments = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

        // 1. Check matchedRoot itself
        CheckSinglePathReparseAndTarget(matchedRoot, matchedRoot, forbiddenRoots);

        // 2. Walk EVERY intermediate directory component down to fullCandidate
        string current = matchedRoot;
        foreach (string segment in segments)
        {
            current = Path.Combine(current, segment);
            CheckSinglePathReparseAndTarget(current, matchedRoot, forbiddenRoots);
        }
    }

    private static void CheckSinglePathReparseAndTarget(string path, string matchedRoot, string[] forbiddenRoots)
    {
        bool fileExists = File.Exists(path);
        bool dirExists = !fileExists && Directory.Exists(path);
        if (!fileExists && !dirExists)
        {
            return;
        }

        FileAttributes attrs = File.GetAttributes(path);
        if ((attrs & FileAttributes.ReparsePoint) != 0)
        {
            throw new SecurityPolicyViolationException(
                "SEC-FS-003",
                $"Path '{path}' is a symbolic link or junction point and is blocked for safety.");
        }

        FileSystemInfo fsi = dirExists ? new DirectoryInfo(path) : new FileInfo(path);
        FileSystemInfo? resolved = fsi.ResolveLinkTarget(returnFinalTarget: true);
        if (resolved is not null)
        {
            string resolvedFull = Path.GetFullPath(resolved.FullName);
            EnsurePathNotInsideForbiddenRoots(resolvedFull, forbiddenRoots);

            string normalizedRoot = EnsureTrailingSeparator(matchedRoot);
            if (!resolvedFull.Equals(matchedRoot, StringComparison.OrdinalIgnoreCase) &&
                !resolvedFull.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-FS-003",
                    $"Path '{path}' resolves outside the allowlisted temporary directory ('{resolvedFull}') and is blocked.");
            }
        }
    }

    private static string EnsureTrailingSeparator(string path)
    {
        return path.EndsWith(Path.DirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;
    }
}
