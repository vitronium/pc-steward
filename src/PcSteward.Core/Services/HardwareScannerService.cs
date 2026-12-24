using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PcSteward.Core.Models;

namespace PcSteward.Core.Services;

public interface IHardwareScannerService
{
    Task<HardwareProfile> ScanAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Strictly read-only local hardware scanner.
/// Does not query or store serial numbers, SMBIOS UUIDs, processor IDs, or MAC addresses,
/// and performs zero network calls.
/// </summary>
public sealed class WindowsHardwareScannerService : IHardwareScannerService
{
    private readonly IRegistryAccessor _registry;

    public WindowsHardwareScannerService(IRegistryAccessor registry)
    {
        _registry = registry;
    }

    public Task<HardwareProfile> ScanAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() => ScanInternal(cancellationToken), cancellationToken);
    }

    private HardwareProfile ScanInternal(CancellationToken cancellationToken)
    {
        var notes = new List<string>();
        OperatingSystemInfo os = ReadOperatingSystemInfo();
        cancellationToken.ThrowIfCancellationRequested();

        CpuInfo cpu = ReadCpuInfo();
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<GpuInfo> gpus = ReadGpuInfos();
        cancellationToken.ThrowIfCancellationRequested();

        MemorySummary memory = ReadMemorySummary();
        cancellationToken.ThrowIfCancellationRequested();

        (MotherboardInfo motherboard, DeviceFormFactor formFactor) = ReadMotherboardAndFormFactor();
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<StorageDeviceInfo> storage = ReadStorageDevices(notes);
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<NetworkAdapterInfo> network = ReadNetworkAdapters();
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<DisplayInfo> displays = ReadDisplays();
        cancellationToken.ThrowIfCancellationRequested();

        BatteryInfo battery = ReadBatteryInfo();
        if (battery.IsPresent && formFactor == DeviceFormFactor.Unknown)
        {
            formFactor = DeviceFormFactor.Laptop;
        }

        // Actionable, honest hardware diagnostic notes (no fake scores)
        if (displays.Any(d => d.IsRunningBelowMaxRefreshRate))
        {
            foreach (DisplayInfo d in displays.Where(x => x.IsRunningBelowMaxRefreshRate))
            {
                notes.Add($"Display '{d.FriendlyName}' is running at {d.CurrentRefreshRateHz} Hz, below its maximum supported {d.MaxSupportedRefreshRateHz} Hz at {d.CurrentWidth}x{d.CurrentHeight}.");
            }
        }

        if (memory.Modules.Count == 1 && (memory.TotalSlots ?? 0) >= 2)
        {
            notes.Add("Memory appears to be running in single-channel configuration (1 of multiple slots populated). Adding a matching DIMM can improve memory bandwidth.");
        }

        if (battery.IsPresent && battery.WearPercent is >= 25.0)
        {
            notes.Add($"Battery full-charge capacity has degraded by {battery.WearPercent:F1}% relative to design capacity.");
        }

        if (!os.IsWindows11)
        {
            notes.Add($"Running {os.Caption} (Build {os.BuildNumber}). PC Steward runs in assessed Windows 10 compatibility mode; Windows 11-only controls are marked accordingly.");
        }

        return new HardwareProfile(
            DateTimeOffset.UtcNow,
            formFactor,
            os,
            cpu,
            gpus,
            memory,
            motherboard,
            storage,
            network,
            displays,
            battery,
            notes);
    }

    private OperatingSystemInfo ReadOperatingSystemInfo()
    {
        string caption = "Microsoft Windows";
        string version = Environment.OSVersion.Version.ToString();
        int buildNumber = Environment.OSVersion.Version.Build;
        string architecture = RuntimeInformation.OSArchitecture.ToString();
        DateTimeOffset? lastBoot = null;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Caption, Version, BuildNumber, OSArchitecture, LastBootUpTime FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                caption = obj["Caption"]?.ToString()?.Trim() ?? caption;
                version = obj["Version"]?.ToString()?.Trim() ?? version;
                if (int.TryParse(obj["BuildNumber"]?.ToString(), out int b))
                {
                    buildNumber = b;
                }
                architecture = obj["OSArchitecture"]?.ToString()?.Trim() ?? architecture;
                string? bootRaw = obj["LastBootUpTime"]?.ToString();
                if (!string.IsNullOrWhiteSpace(bootRaw))
                {
                    DateTime bootDt = ManagementDateTimeConverter.ToDateTime(bootRaw);
                    lastBoot = new DateTimeOffset(bootDt.ToUniversalTime(), TimeSpan.Zero);
                }
                break;
            }
        }
        catch
        {
            // Fall back cleanly to Environment values
        }

        RegistryReadResult dispVer = _registry.ReadValue(
            RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion",
            "DisplayVersion");
        string displayVersion = dispVer.Value?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(displayVersion))
        {
            RegistryReadResult releaseId = _registry.ReadValue(
                RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion",
                "ReleaseId");
            displayVersion = releaseId.Value?.ToString() ?? "Unknown";
        }

        bool isWin11 = buildNumber >= 22000;
        string compatStatus;
        string compatNotes;

        if (isWin11)
        {
            compatStatus = "Fully Supported (Windows 11)";
            compatNotes = "Primary target platform. All Fluent 2 UI and Windows 11 optimization checks are active.";
        }
        else if (buildNumber >= 19041)
        {
            compatStatus = "Supported (Assessed Windows 10 Compatibility)";
            compatNotes = "Windows 10 2004–22H2 detected. Core scanning, drivers, startup, storage, power, and privacy controls work; Windows 11-specific settings (e.g., Efficiency Mode nuances) are safely gated.";
        }
        else
        {
            compatStatus = "Limited Compatibility (Older Windows 10 Build)";
            compatNotes = "Build is older than Windows 10 2004 (19041). Read-only scanning works; some newer configuration checks may be unavailable.";
        }

        return new OperatingSystemInfo(
            caption,
            version,
            buildNumber,
            displayVersion,
            architecture,
            isWin11,
            compatStatus,
            compatNotes,
            lastBoot);
    }

    private static CpuInfo ReadCpuInfo()
    {
        string name = "Unknown Processor";
        string manufacturer = "Unknown";
        int cores = Environment.ProcessorCount;
        int logical = Environment.ProcessorCount;
        int maxClock = 0;
        int currentClock = 0;

        try
        {
            // Explicitly omit ProcessorId to preserve hardware privacy
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, CurrentClockSpeed FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                name = obj["Name"]?.ToString()?.Trim() ?? name;
                manufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? manufacturer;
                cores = Convert.ToInt32(obj["NumberOfCores"] ?? cores);
                logical = Convert.ToInt32(obj["NumberOfLogicalProcessors"] ?? logical);
                maxClock = Convert.ToInt32(obj["MaxClockSpeed"] ?? 0);
                currentClock = Convert.ToInt32(obj["CurrentClockSpeed"] ?? 0);
                break;
            }
        }
        catch
        {
            // Keep safe defaults
        }

        return new CpuInfo(
            name,
            manufacturer,
            cores,
            logical,
            maxClock,
            currentClock,
            RuntimeInformation.OSArchitecture.ToString());
    }

    private IReadOnlyList<GpuInfo> ReadGpuInfos()
    {
        var list = new List<GpuInfo>();
        string hagsStatus = ReadHagsStatus();
        Dictionary<string, long> dxgiVramByName = ReadDxgiDedicatedMemoryByAdapterName();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, AdapterCompatibility, DriverVersion, DriverDate, AdapterRAM, Status FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? "Display Adapter";
                string compat = obj["AdapterCompatibility"]?.ToString()?.Trim() ?? "Unknown";
                string driverVer = obj["DriverVersion"]?.ToString()?.Trim() ?? "Unknown";
                DateTime? driverDate = ParseWmiDate(obj["DriverDate"]?.ToString());
                long ramBytes = 0;
                if (dxgiVramByName.TryGetValue(name, out long dxgiBytes) && dxgiBytes > 0)
                {
                    // Prefer 64-bit DXGI DedicatedVideoMemory (avoids Win32_VideoController uint32 4 GB overflow)
                    ramBytes = dxgiBytes;
                }
                else if (obj["AdapterRAM"] is not null)
                {
                    ramBytes = Convert.ToInt64(obj["AdapterRAM"], System.Globalization.CultureInfo.InvariantCulture);
                }

                string status = obj["Status"]?.ToString()?.Trim() ?? "OK";
                bool integrated = (name.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
                                   !name.Contains("Arc", StringComparison.OrdinalIgnoreCase)) ||
                                  name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("Radeon 740M", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("Radeon 760M", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("Radeon 780M", StringComparison.OrdinalIgnoreCase) ||
                                  (name.Contains("Vega", StringComparison.OrdinalIgnoreCase) && ramBytes <= 2L * 1024 * 1024 * 1024);

                list.Add(new GpuInfo(name, compat, driverVer, driverDate, ramBytes, status, integrated, hagsStatus));
            }
        }
        catch
        {
            // Ignore WMI query errors
        }

        return list;
    }

    private static Dictionary<string, long> ReadDxgiDedicatedMemoryByAdapterName()
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            Guid iidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
            int hr = CreateDXGIFactory1(ref iidFactory1, out IntPtr factoryPtr);
            if (hr != 0 || factoryPtr == IntPtr.Zero)
            {
                return map;
            }

            try
            {
                // IDXGIAdapter1::EnumAdapters1 is vtable slot 12 on IDXGIFactory1
                IntPtr vtable = Marshal.ReadIntPtr(factoryPtr);
                IntPtr enumAdapters1Ptr = Marshal.ReadIntPtr(vtable, 12 * IntPtr.Size);
                var enumAdapters1 = Marshal.GetDelegateForFunctionPointer<EnumAdapters1Delegate>(enumAdapters1Ptr);

                uint index = 0;
                while (enumAdapters1(factoryPtr, index, out IntPtr adapterPtr) == 0 && adapterPtr != IntPtr.Zero)
                {
                    try
                    {
                        IntPtr adapterVtable = Marshal.ReadIntPtr(adapterPtr);
                        // IDXGIAdapter1::GetDesc1 is vtable slot 10
                        IntPtr getDesc1Ptr = Marshal.ReadIntPtr(adapterVtable, 10 * IntPtr.Size);
                        var getDesc1 = Marshal.GetDelegateForFunctionPointer<GetDesc1Delegate>(getDesc1Ptr);

                        if (getDesc1(adapterPtr, out DXGI_ADAPTER_DESC1 desc) == 0 &&
                            !string.IsNullOrWhiteSpace(desc.Description))
                        {
                            long dedicated = (long)desc.DedicatedVideoMemory.ToUInt64();
                            if (dedicated > 0)
                            {
                                map[desc.Description.Trim()] = dedicated;
                            }
                        }
                    }
                    finally
                    {
                        Marshal.Release(adapterPtr);
                    }
                    index++;
                }
            }
            finally
            {
                Marshal.Release(factoryPtr);
            }
        }
        catch
        {
            // Safe fallback to WMI AdapterRAM
        }

        return map;
    }

    private string ReadHagsStatus()
    {
        RegistryReadResult reg = _registry.ReadValue(
            RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
            "HwSchMode");
        if (!reg.Exists || reg.Value is null)
        {
            return "System default (not explicitly configured)";
        }

        return Convert.ToInt32(reg.Value) switch
        {
            2 => "Enabled (HwSchMode = 2)",
            1 => "Disabled (HwSchMode = 1)",
            _ => $"Custom ({reg.Value})"
        };
    }

    private static MemorySummary ReadMemorySummary()
    {
        long totalBytes = 0;
        long availableBytes = 0;

        var memStatus = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref memStatus))
        {
            totalBytes = (long)memStatus.ullTotalPhys;
            availableBytes = (long)memStatus.ullAvailPhys;
        }

        var modules = new List<MemoryModuleInfo>();
        try
        {
            // Explicitly omit SerialNumber and PartNumber
            using var searcher = new ManagementObjectSearcher(
                "SELECT BankLabel, DeviceLocator, Capacity, ConfiguredClockSpeed, SMBIOSMemoryType, FormFactor, Manufacturer FROM Win32_PhysicalMemory");
            foreach (ManagementObject obj in searcher.Get())
            {
                string bank = obj["BankLabel"]?.ToString()?.Trim() ?? "Slot";
                string locator = obj["DeviceLocator"]?.ToString()?.Trim() ?? "DIMM";
                long cap = obj["Capacity"] is not null ? Convert.ToInt64(obj["Capacity"]) : 0;
                int speed = obj["ConfiguredClockSpeed"] is not null ? Convert.ToInt32(obj["ConfiguredClockSpeed"]) : 0;
                int smbiosType = obj["SMBIOSMemoryType"] is not null ? Convert.ToInt32(obj["SMBIOSMemoryType"]) : 0;
                int formFactor = obj["FormFactor"] is not null ? Convert.ToInt32(obj["FormFactor"]) : 0;
                string mfg = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown";

                modules.Add(new MemoryModuleInfo(
                    bank,
                    locator,
                    cap,
                    speed,
                    MapMemoryType(smbiosType),
                    MapMemoryFormFactor(formFactor),
                    mfg));
            }
        }
        catch
        {
            // Safe fallback
        }

        int? totalSlots = null;
        try
        {
            using var arrSearcher = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");
            int sum = 0;
            foreach (ManagementObject obj in arrSearcher.Get())
            {
                if (obj["MemoryDevices"] is not null)
                {
                    sum += Convert.ToInt32(obj["MemoryDevices"]);
                }
            }
            if (sum > 0)
            {
                totalSlots = sum;
            }
        }
        catch
        {
            // Optional metadata
        }

        string channelEstimate = modules.Count switch
        {
            0 => "Unable to inspect physical DIMM slots (may be soldered or virtualized)",
            1 => "Single module detected (likely single-channel unless soldered dual-channel LPDDR)",
            2 => "2 modules detected (typically dual-channel)",
            4 => "4 modules detected (typically dual-channel or quad-channel)",
            _ => $"{modules.Count} memory modules detected"
        };

        return new MemorySummary(totalBytes, availableBytes, modules.Count, totalSlots, channelEstimate, modules);
    }

    private static (MotherboardInfo Motherboard, DeviceFormFactor FormFactor) ReadMotherboardAndFormFactor()
    {
        string sysMfg = "Unknown";
        string sysModel = "Unknown";
        string boardMfg = "Unknown";
        string boardProduct = "Unknown";
        string biosVer = "Unknown";
        string biosDate = "Unknown";
        DeviceFormFactor formFactor = DeviceFormFactor.Unknown;

        try
        {
            using var csSearcher = new ManagementObjectSearcher(
                "SELECT Manufacturer, Model, PCSystemType FROM Win32_ComputerSystem");
            foreach (ManagementObject obj in csSearcher.Get())
            {
                sysMfg = obj["Manufacturer"]?.ToString()?.Trim() ?? sysMfg;
                sysModel = obj["Model"]?.ToString()?.Trim() ?? sysModel;
                if (obj["PCSystemType"] is not null)
                {
                    int pcType = Convert.ToInt32(obj["PCSystemType"]);
                    formFactor = pcType switch
                    {
                        2 => DeviceFormFactor.Laptop,
                        8 => DeviceFormFactor.Tablet,
                        1 => DeviceFormFactor.Desktop,
                        3 => DeviceFormFactor.Workstation,
                        _ => DeviceFormFactor.Unknown
                    };
                }
                break;
            }
        }
        catch
        {
        }

        if (formFactor == DeviceFormFactor.Unknown)
        {
            try
            {
                using var encSearcher = new ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure");
                foreach (ManagementObject obj in encSearcher.Get())
                {
                    if (obj["ChassisTypes"] is ushort[] types && types.Length > 0)
                    {
                        formFactor = types[0] switch
                        {
                            8 or 9 or 10 or 14 or 31 or 32 => DeviceFormFactor.Laptop,
                            30 => DeviceFormFactor.Tablet,
                            3 or 4 or 5 or 6 or 7 or 13 or 15 or 16 => DeviceFormFactor.Desktop,
                            _ => DeviceFormFactor.Unknown
                        };
                    }
                    break;
                }
            }
            catch
            {
            }
        }

        try
        {
            // Explicitly omit SerialNumber
            using var bbSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (ManagementObject obj in bbSearcher.Get())
            {
                boardMfg = obj["Manufacturer"]?.ToString()?.Trim() ?? boardMfg;
                boardProduct = obj["Product"]?.ToString()?.Trim() ?? boardProduct;
                break;
            }
        }
        catch
        {
        }

        try
        {
            // Explicitly omit SerialNumber
            using var biosSearcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
            foreach (ManagementObject obj in biosSearcher.Get())
            {
                biosVer = obj["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? biosVer;
                DateTime? dt = ParseWmiDate(obj["ReleaseDate"]?.ToString());
                biosDate = dt?.ToString("yyyy-MM-dd") ?? "Unknown";
                break;
            }
        }
        catch
        {
        }

        return (new MotherboardInfo(sysMfg, sysModel, boardMfg, boardProduct, biosVer, biosDate), formFactor);
    }

    private static IReadOnlyList<StorageDeviceInfo> ReadStorageDevices(List<string> notes)
    {
        var devices = new List<StorageDeviceInfo>();
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            scope.Connect();

            // Explicitly omit SerialNumber and UniqueId
            using var diskSearcher = new ManagementObjectSearcher(
                scope,
                new ObjectQuery("SELECT DeviceId, FriendlyName, Model, MediaType, BusType, Size, HealthStatus, OperationalStatus FROM MSFT_PhysicalDisk"));

            var reliabilityMap = new Dictionary<string, (int? Wear, int? Temp)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var relSearcher = new ManagementObjectSearcher(
                    scope,
                    new ObjectQuery("SELECT DeviceId, Wear, Temperature FROM MSFT_StorageReliabilityCounter"));
                foreach (ManagementObject rel in relSearcher.Get())
                {
                    string id = rel["DeviceId"]?.ToString() ?? string.Empty;
                    int? wear = rel["Wear"] is not null ? Convert.ToInt32(rel["Wear"]) : null;
                    int? temp = rel["Temperature"] is not null ? Convert.ToInt32(rel["Temperature"]) : null;
                    if (!string.IsNullOrEmpty(id))
                    {
                        reliabilityMap[id] = (wear, temp);
                    }
                }
            }
            catch
            {
                // Reliability counters may require elevation on some NVMe controllers
            }

            foreach (ManagementObject obj in diskSearcher.Get())
            {
                string id = obj["DeviceId"]?.ToString() ?? string.Empty;
                string friendly = obj["FriendlyName"]?.ToString()?.Trim() ?? "Storage Drive";
                string model = obj["Model"]?.ToString()?.Trim() ?? friendly;
                int mediaCode = obj["MediaType"] is not null ? Convert.ToInt32(obj["MediaType"]) : 0;
                int busCode = obj["BusType"] is not null ? Convert.ToInt32(obj["BusType"]) : 0;
                long size = obj["Size"] is not null ? Convert.ToInt64(obj["Size"]) : 0;
                int healthCode = obj["HealthStatus"] is not null ? Convert.ToInt32(obj["HealthStatus"]) : 5;

                string mediaType = mediaCode switch
                {
                    3 => "HDD",
                    4 => "SSD",
                    5 => "SCM",
                    _ => "Unspecified"
                };

                string busType = busCode switch
                {
                    17 => "NVMe",
                    11 => "SATA",
                    7 => "USB",
                    8 => "RAID",
                    10 => "SAS",
                    _ => "Other"
                };

                string health = healthCode switch
                {
                    0 => "Healthy",
                    1 => "Warning",
                    2 => "Unhealthy",
                    _ => "Unknown"
                };

                (int? wear, int? temp) = reliabilityMap.TryGetValue(id, out var rel) ? rel : (null, null);
                bool supportsTrim = mediaType == "SSD" || busType == "NVMe";

                if (health is "Warning" or "Unhealthy")
                {
                    notes.Add($"Storage drive '{friendly}' reports health status '{health}'. Back up important files promptly.");
                }

                devices.Add(new StorageDeviceInfo(
                    friendly,
                    model,
                    mediaType,
                    busType,
                    size,
                    health,
                    wear,
                    temp is > 0 and < 120 ? temp : null,
                    health,
                    supportsTrim));
            }
        }
        catch
        {
            // Fallback to Win32_DiskDrive (omitting SerialNumber)
            try
            {
                using var fallback = new ManagementObjectSearcher(
                    "SELECT Caption, Model, InterfaceType, MediaType, Size, Status FROM Win32_DiskDrive");
                foreach (ManagementObject obj in fallback.Get())
                {
                    string model = obj["Model"]?.ToString()?.Trim() ?? "Disk Drive";
                    string iface = obj["InterfaceType"]?.ToString()?.Trim() ?? "Unknown";
                    long size = obj["Size"] is not null ? Convert.ToInt64(obj["Size"]) : 0;
                    string status = obj["Status"]?.ToString()?.Trim() ?? "OK";
                    bool likelySsd = model.Contains("SSD", StringComparison.OrdinalIgnoreCase) ||
                                     model.Contains("NVMe", StringComparison.OrdinalIgnoreCase);

                    devices.Add(new StorageDeviceInfo(
                        model,
                        model,
                        likelySsd ? "SSD" : "Unspecified",
                        iface,
                        size,
                        status,
                        null,
                        null,
                        status,
                        likelySsd));
                }
            }
            catch
            {
            }
        }

        return devices;
    }

    private static IReadOnlyList<NetworkAdapterInfo> ReadNetworkAdapters()
    {
        var adapters = new List<NetworkAdapterInfo>();
        try
        {
            // Explicitly omit MACAddress and PNPDeviceID
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Manufacturer, AdapterType, Speed, NetConnectionStatus, PhysicalAdapter FROM Win32_NetworkAdapter WHERE PhysicalAdapter = TRUE");
            foreach (ManagementObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? "Network Adapter";
                string mfg = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown";
                string adapterType = obj["AdapterType"]?.ToString()?.Trim() ?? "Ethernet";
                long? speed = obj["Speed"] is not null ? Convert.ToInt64(obj["Speed"]) : null;
                int statusCode = obj["NetConnectionStatus"] is not null ? Convert.ToInt32(obj["NetConnectionStatus"]) : -1;
                bool isPhysical = obj["PhysicalAdapter"] is bool p && p;
                bool isWireless = name.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("Wireless", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("802.11", StringComparison.OrdinalIgnoreCase);

                string connStatus = statusCode switch
                {
                    2 => "Connected",
                    7 => "Media disconnected",
                    0 => "Disconnected",
                    1 => "Connecting",
                    _ => "Inactive / standby"
                };

                adapters.Add(new NetworkAdapterInfo(
                    name,
                    mfg,
                    adapterType,
                    speed is > 0 and < 1_000_000_000_000L ? speed : null,
                    connStatus,
                    isWireless,
                    isPhysical));
            }
        }
        catch
        {
        }

        return adapters;
    }

    private static IReadOnlyList<DisplayInfo> ReadDisplays()
    {
        var displays = new List<DisplayInfo>();
        try
        {
            uint devNum = 0;
            while (true)
            {
                var device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (!EnumDisplayDevicesW(null, devNum, ref device, 0))
                {
                    break;
                }

                devNum++;
                const int DISPLAY_DEVICE_ACTIVE = 0x1;
                const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;

                if ((device.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0)
                {
                    continue;
                }

                var currentMode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                if (!EnumDisplaySettingsExW(device.DeviceName, ENUM_CURRENT_SETTINGS, ref currentMode, 0))
                {
                    continue;
                }

                int maxHz = currentMode.dmDisplayFrequency;
                int modeIndex = 0;
                while (true)
                {
                    var probe = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                    if (!EnumDisplaySettingsExW(device.DeviceName, modeIndex, ref probe, 0))
                    {
                        break;
                    }

                    if (probe.dmPelsWidth == currentMode.dmPelsWidth &&
                        probe.dmPelsHeight == currentMode.dmPelsHeight &&
                        probe.dmDisplayFrequency > maxHz &&
                        probe.dmDisplayFrequency <= 540)
                    {
                        maxHz = probe.dmDisplayFrequency;
                    }
                    modeIndex++;
                }

                var monitorDev = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                string friendly = EnumDisplayDevicesW(device.DeviceName, 0, ref monitorDev, 0) &&
                                  !string.IsNullOrWhiteSpace(monitorDev.DeviceString)
                    ? monitorDev.DeviceString.Trim()
                    : device.DeviceString.Trim();

                displays.Add(new DisplayInfo(
                    device.DeviceName,
                    friendly,
                    currentMode.dmPelsWidth,
                    currentMode.dmPelsHeight,
                    currentMode.dmDisplayFrequency,
                    maxHz,
                    (device.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0,
                    currentMode.dmBitsPerPel));
            }
        }
        catch
        {
        }

        return displays;
    }

    public static BatteryInfo ReadBatteryInfo()
    {
        bool onAc = true;
        int? chargePct = null;
        bool hasBattery = false;

        if (GetSystemPowerStatus(out SystemPowerStatus powerStatus))
        {
            onAc = powerStatus.ACLineStatus == 1;
            hasBattery = (powerStatus.BatteryFlag & 128) == 0 && powerStatus.BatteryFlag != 255;
            if (powerStatus.BatteryLifePercent <= 100)
            {
                chargePct = powerStatus.BatteryLifePercent;
            }
        }

        string batteryName = "No battery detected (Desktop or AC-only system)";
        string status = "Not Present";

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Status, EstimatedChargeRemaining, BatteryStatus FROM Win32_Battery");
            foreach (ManagementObject obj in searcher.Get())
            {
                hasBattery = true;
                batteryName = obj["Name"]?.ToString()?.Trim() ?? "System Battery";
                status = obj["Status"]?.ToString()?.Trim() ?? "OK";
                if (obj["EstimatedChargeRemaining"] is not null)
                {
                    chargePct = Convert.ToInt32(obj["EstimatedChargeRemaining"]);
                }
                break;
            }
        }
        catch
        {
        }

        if (!hasBattery)
        {
            return new BatteryInfo(
                false,
                batteryName,
                "Not Present",
                null,
                true,
                null,
                null,
                null,
                null,
                "No internal battery detected. Battery wear tracking applies to laptops and tablets.");
        }

        uint? designCap = null;
        uint? fullChargeCap = null;
        uint? cycleCount = null;

        try
        {
            var wmiScope = new ManagementScope(@"\\.\root\wmi");
            wmiScope.Connect();

            using (var staticSearcher = new ManagementObjectSearcher(wmiScope, new ObjectQuery("SELECT DesignedCapacity FROM BatteryStaticData")))
            {
                foreach (ManagementObject obj in staticSearcher.Get())
                {
                    if (obj["DesignedCapacity"] is not null)
                    {
                        uint val = Convert.ToUInt32(obj["DesignedCapacity"]);
                        if (val > 0)
                        {
                            designCap = val;
                            break;
                        }
                    }
                }
            }

            using (var fullSearcher = new ManagementObjectSearcher(wmiScope, new ObjectQuery("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity")))
            {
                foreach (ManagementObject obj in fullSearcher.Get())
                {
                    if (obj["FullChargedCapacity"] is not null)
                    {
                        uint val = Convert.ToUInt32(obj["FullChargedCapacity"]);
                        if (val > 0)
                        {
                            fullChargeCap = val;
                            break;
                        }
                    }
                }
            }

            using (var cycleSearcher = new ManagementObjectSearcher(wmiScope, new ObjectQuery("SELECT CycleCount FROM BatteryCycleCount")))
            {
                foreach (ManagementObject obj in cycleSearcher.Get())
                {
                    if (obj["CycleCount"] is not null)
                    {
                        uint val = Convert.ToUInt32(obj["CycleCount"]);
                        if (val > 0)
                        {
                            cycleCount = val;
                            break;
                        }
                    }
                }
            }
        }
        catch
        {
            // root\wmi battery classes can require elevation or vendor ACPI support
        }

        // Standard-user fallback verified on Modern Standby laptops: powercfg /batteryreport /xml
        if (designCap is null || fullChargeCap is null)
        {
            (uint? xmlDesign, uint? xmlFull, uint? xmlCycles) = TryReadBatteryFromPowerCfgXml();
            designCap ??= xmlDesign;
            fullChargeCap ??= xmlFull;
            cycleCount ??= xmlCycles;
        }

        double? wearPercent = null;
        if (designCap is > 0 && fullChargeCap is > 0)
        {
            double healthRatio = Math.Clamp((double)fullChargeCap.Value / designCap.Value, 0.0, 1.0);
            wearPercent = Math.Round((1.0 - healthRatio) * 100.0, 1);
        }

        string assessment = wearPercent switch
        {
            null => "Battery present. Full-charge vs. design capacity telemetry was not exposed by firmware in this session.",
            < 10.0 => "Good condition — minimal capacity wear.",
            < 25.0 => "Normal wear — battery retains most of its original capacity.",
            < 40.0 => "Noticeable wear — shorter unplugged runtime expected.",
            _ => "Significant capacity degradation — consider battery calibration or OEM replacement."
        };

        return new BatteryInfo(
            true,
            batteryName,
            status,
            chargePct,
            onAc,
            designCap,
            fullChargeCap,
            wearPercent,
            cycleCount,
            assessment);
    }

    private static DateTime? ParseWmiDate(string? dmtfDate)
    {
        if (string.IsNullOrWhiteSpace(dmtfDate))
        {
            return null;
        }

        try
        {
            return ManagementDateTimeConverter.ToDateTime(dmtfDate);
        }
        catch
        {
            return null;
        }
    }

    private static string MapMemoryType(int code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => "RAM"
    };

    private static string MapMemoryFormFactor(int code) => code switch
    {
        8 => "DIMM",
        12 => "SODIMM",
        13 => "SRIMM",
        _ => "Module"
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);

    private const int ENUM_CURRENT_SETTINGS = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    private static (uint? DesignCap, uint? FullChargeCap, uint? CycleCount) TryReadBatteryFromPowerCfgXml()
    {
        string tempXml = Path.Combine(Path.GetTempPath(), $"pcsteward-bat-{Guid.NewGuid():N}.xml");
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/batteryreport");
            psi.ArgumentList.Add("/xml");
            psi.ArgumentList.Add("/output");
            psi.ArgumentList.Add(tempXml);

            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null)
            {
                return (null, null, null);
            }

            Task<string> stdoutDrain = proc.StandardOutput.ReadToEndAsync();
            Task<string> stderrDrain = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(10000))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                }
                return (null, null, null);
            }

            _ = Task.WaitAll([stdoutDrain, stderrDrain], 1000);
            if (proc.ExitCode != 0 || !File.Exists(tempXml) || (File.GetAttributes(tempXml) & FileAttributes.ReparsePoint) != 0)
            {
                return (null, null, null);
            }

            var xmlSettings = new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null
            };
            using var xmlReader = System.Xml.XmlReader.Create(tempXml, xmlSettings);
            var doc = System.Xml.Linq.XDocument.Load(xmlReader);
            // Only extract numeric capacity and cycle counts — never read SerialNumber or DeviceName identifiers
            System.Xml.Linq.XElement? bat = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Battery");
            if (bat is null)
            {
                return (null, null, null);
            }

            uint? ParseUInt(string localName)
            {
                string? raw = bat.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value;
                return uint.TryParse(raw, out uint v) && v > 0 ? v : null;
            }

            return (ParseUInt("DesignCapacity"), ParseUInt("FullChargeCapacity"), ParseUInt("CycleCount"));
        }
        catch
        {
            return (null, null, null);
        }
        finally
        {
            try
            {
                if (File.Exists(tempXml) && (File.GetAttributes(tempXml) & FileAttributes.ReparsePoint) == 0)
                {
                    File.Delete(tempXml);
                }
            }
            catch
            {
            }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr factory, uint adapterIndex, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Delegate(IntPtr adapter, out DXGI_ADAPTER_DESC1 desc);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsExW(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode, uint dwFlags);
}
