using Microsoft.Win32;
using PcSteward.Core.Models;
using PcSteward.Core.Security;
using PcSteward.Core.Services;

namespace PcSteward.Core.Tests;

internal sealed class InMemoryRegistryAccessor : IRegistryAccessor
{
    private readonly Dictionary<(RegistryHive Hive, string SubKey, string ValueName), (RegistryValueKind Kind, object Value)> _store = new(
        new KeyComparer());

    public void Seed(RegistryHive hive, string subKey, string valueName, object value, RegistryValueKind kind)
    {
        _store[(hive, subKey, valueName)] = (kind, value);
    }

    public RegistryReadResult ReadValue(RegistryHive hive, string subKeyPath, string valueName)
    {
        if (_store.TryGetValue((hive, subKeyPath, valueName), out var entry))
        {
            return new RegistryReadResult(true, entry.Kind, entry.Value);
        }

        return new RegistryReadResult(false, RegistryValueKind.Unknown, null);
    }

    public IReadOnlyDictionary<string, object?> EnumerateValues(RegistryHive hive, string subKeyPath)
    {
        var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in _store)
        {
            if (kv.Key.Hive == hive && kv.Key.SubKey.Equals(subKeyPath, StringComparison.OrdinalIgnoreCase))
            {
                dict[kv.Key.ValueName] = kv.Value.Value;
            }
        }
        return dict;
    }

    public void WriteValue(RegistryHive hive, string subKeyPath, string valueName, object value, RegistryValueKind kind)
    {
        SecurityPolicyGuard.EnsureRegistryWriteAllowed(subKeyPath, valueName);
        _store[(hive, subKeyPath, valueName)] = (kind, value);
    }

    public void DeleteValueIfExists(RegistryHive hive, string subKeyPath, string valueName)
    {
        SecurityPolicyGuard.EnsureRegistryWriteAllowed(subKeyPath, valueName);
        _store.Remove((hive, subKeyPath, valueName));
    }

    private sealed class KeyComparer : IEqualityComparer<(RegistryHive Hive, string SubKey, string ValueName)>
    {
        public bool Equals((RegistryHive Hive, string SubKey, string ValueName) x, (RegistryHive Hive, string SubKey, string ValueName) y) =>
            x.Hive == y.Hive &&
            string.Equals(x.SubKey, y.SubKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.ValueName, y.ValueName, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((RegistryHive Hive, string SubKey, string ValueName) obj) =>
            HashCode.Combine(
                obj.Hive,
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.SubKey),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ValueName));
    }
}

internal sealed class FakeCommandRunner : ISystemCommandRunner
{
    public List<(string FileName, string[] Args)> RecordedCalls { get; } = [];
    public Func<string, string[], CommandExecutionResult>? Handler { get; set; }

    public Task<CommandExecutionResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        string[] argArray = arguments.ToArray();
        RecordedCalls.Add((fileName, argArray));
        CommandExecutionResult res = Handler?.Invoke(fileName, argArray) ?? new CommandExecutionResult(0, string.Empty, string.Empty);
        return Task.FromResult(res);
    }
}

internal sealed class FakeElevationService : IElevationService
{
    public bool IsElevated { get; set; }
    public bool TryRelaunchElevated(string? arguments = null) => false;
}

internal sealed class FakeRestorePointService : IRestorePointService
{
    public int Calls { get; private set; }

    public Task<RestorePointResult> TryCreateRestorePointAsync(string description, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(new RestorePointResult(true, $"Simulated restore point for {description}"));
    }
}

internal sealed class FakeWindowsUpdateDriverQuery : IWindowsUpdateDriverQuery
{
    public IReadOnlyList<WindowsUpdateDriverCandidate> Candidates { get; set; } = [];

    public Task<IReadOnlyList<WindowsUpdateDriverCandidate>> QueryAvailableDriverUpdatesAsync(
        bool allowOnlineSearch,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Candidates);
}

internal static class TestProfiles
{
    public static HardwareProfile CreateLaptopWin11Profile(bool hasDiscreteGpu = true, bool hasSsd = true)
    {
        var gpus = new List<GpuInfo>
        {
            new("Intel(R) Iris(R) Xe Graphics", "Intel Corporation", "31.0.101.5333", new DateTime(2024, 3, 1), 1073741824, "OK", true, "Enabled (HwSchMode = 2)")
        };
        if (hasDiscreteGpu)
        {
            gpus.Add(new("NVIDIA GeForce RTX 4060 Laptop GPU", "NVIDIA", "32.0.15.6094", new DateTime(2024, 8, 14), 8589934592, "OK", false, "Enabled (HwSchMode = 2)"));
        }

        var storage = new List<StorageDeviceInfo>
        {
            new("NVMe System Drive", "Samsung PM9A1", hasSsd ? "SSD" : "HDD", hasSsd ? "NVMe" : "SATA", 512L * 1024 * 1024 * 1024, "Healthy", 4, 38, "Healthy", hasSsd)
        };

        return new HardwareProfile(
            DateTimeOffset.UtcNow,
            DeviceFormFactor.Laptop,
            new OperatingSystemInfo("Microsoft Windows 11 Pro", "10.0.22631", 22631, "23H2", "X64", true, "Fully Supported (Windows 11)", "Primary platform.", DateTimeOffset.UtcNow.AddHours(-2)),
            new CpuInfo("Intel Core Ultra 7 155H", "GenuineIntel", 16, 22, 4800, 2200, "X64"),
            gpus,
            new MemorySummary(16L * 1024 * 1024 * 1024, 9L * 1024 * 1024 * 1024, 2, 2, "2 modules detected (typically dual-channel)", []),
            new MotherboardInfo("Lenovo", "ThinkPad T14 Gen 5", "Lenovo", "21ML", "N47ET19W", "2024-09-10"),
            storage,
            [new NetworkAdapterInfo("Intel(R) Wi-Fi 6E AX211", "Intel", "802.11ax", 1_200_000_000, "Connected", true, true)],
            [new DisplayInfo(@"\\.\DISPLAY1", "Built-in Laptop Display", 1920, 1200, 60, 120, true, 32)],
            new BatteryInfo(true, "Primary Li-Ion Battery", "OK", 84, true, 57000, 52000, 8.8, 42, "Good condition"),
            []);
    }
}
