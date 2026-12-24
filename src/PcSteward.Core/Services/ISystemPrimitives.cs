using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;
using PcSteward.Core.Security;

namespace PcSteward.Core.Services;

public sealed record CommandExecutionResult(int ExitCode, string StandardOutput, string StandardError);

public interface ISystemCommandRunner
{
    Task<CommandExecutionResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);
}

public sealed class WindowsSystemCommandRunner : ISystemCommandRunner
{
    private static readonly HashSet<string> AllowedSystemBinaries = new(StringComparer.OrdinalIgnoreCase)
    {
        "pnputil.exe",
        "powercfg.exe"
    };

    /// <summary>
    /// Resolves an allowlisted Windows system tool strictly from System32 to prevent
    /// binary search-order hijacking (CWE-427).
    /// </summary>
    public static string ResolveTrustedSystemBinaryPath(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName.Any(char.IsControl) || fileName.Contains("..", StringComparison.Ordinal))
        {
            throw new SecurityPolicyViolationException(
                "SEC-PROC-001",
                $"Executable path '{fileName}' contains disallowed control characters or traversal.");
        }

        string trimmed = fileName.Trim();
        string baseName = Path.GetFileName(trimmed);
        if (!AllowedSystemBinaries.Contains(baseName))
        {
            throw new SecurityPolicyViolationException(
                "SEC-PROC-002",
                $"Executable '{fileName}' is not on PC Steward's allowlist of trusted Windows system utilities.");
        }

        string system32Path = Path.Combine(Environment.SystemDirectory, baseName);

        // If caller supplied a rooted path, ensure it points strictly to System32
        if (Path.IsPathRooted(trimmed))
        {
            string fullSupplied = Path.GetFullPath(trimmed);
            if (!fullSupplied.Equals(Path.GetFullPath(system32Path), StringComparison.OrdinalIgnoreCase))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-PROC-003",
                    $"Executable '{fullSupplied}' must reside in Windows System32 ('{system32Path}').");
            }
        }
        else if (!trimmed.Equals(baseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityPolicyViolationException(
                "SEC-PROC-003",
                $"Relative subdirectory executable paths ('{fileName}') are not permitted.");
        }

        return system32Path;
    }

    public async Task<CommandExecutionResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        string resolvedExe = ResolveTrustedSystemBinaryPath(fileName);

        var startInfo = new ProcessStartInfo
        {
            FileName = resolvedExe,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (string arg in arguments)
        {
            if (arg is null || arg.Contains('\0'))
            {
                throw new SecurityPolicyViolationException(
                    "SEC-PROC-004",
                    "Command argument contains a null or NUL byte.");
            }

            startInfo.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(cts.Token);

        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Best effort cleanup on timeout/cancel
            }

            throw;
        }

        string stdout = await stdoutTask.ConfigureAwait(false);
        string stderr = await stderrTask.ConfigureAwait(false);
        return new CommandExecutionResult(process.ExitCode, stdout, stderr);
    }
}

public sealed record RegistryReadResult(bool Exists, RegistryValueKind Kind, object? Value);

public interface IRegistryAccessor
{
    RegistryReadResult ReadValue(RegistryHive hive, string subKeyPath, string valueName);
    IReadOnlyDictionary<string, object?> EnumerateValues(RegistryHive hive, string subKeyPath);
    void WriteValue(RegistryHive hive, string subKeyPath, string valueName, object value, RegistryValueKind kind);
    void DeleteValueIfExists(RegistryHive hive, string subKeyPath, string valueName);
}

public sealed class WindowsRegistryAccessor : IRegistryAccessor
{
    public RegistryReadResult ReadValue(RegistryHive hive, string subKeyPath, string valueName)
    {
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
        using RegistryKey? subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
        if (subKey is null)
        {
            return new RegistryReadResult(false, RegistryValueKind.Unknown, null);
        }

        object? value = subKey.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null)
        {
            return new RegistryReadResult(false, RegistryValueKind.Unknown, null);
        }

        RegistryValueKind kind = subKey.GetValueKind(valueName);
        return new RegistryReadResult(true, kind, value);
    }

    public IReadOnlyDictionary<string, object?> EnumerateValues(RegistryHive hive, string subKeyPath)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
        using RegistryKey? subKey = baseKey.OpenSubKey(subKeyPath, writable: false);
        if (subKey is null)
        {
            return result;
        }

        foreach (string name in subKey.GetValueNames())
        {
            result[name] = subKey.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        return result;
    }

    public void WriteValue(RegistryHive hive, string subKeyPath, string valueName, object value, RegistryValueKind kind)
    {
        SecurityPolicyGuard.EnsureRegistryWriteAllowed(subKeyPath, valueName);

        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
        using RegistryKey subKey = baseKey.CreateSubKey(subKeyPath, writable: true);
        subKey.SetValue(valueName, value, kind);
    }

    public void DeleteValueIfExists(RegistryHive hive, string subKeyPath, string valueName)
    {
        SecurityPolicyGuard.EnsureRegistryWriteAllowed(subKeyPath, valueName);

        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
        using RegistryKey? subKey = baseKey.OpenSubKey(subKeyPath, writable: true);
        if (subKey is not null &&
            subKey.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not null)
        {
            subKey.DeleteValue(valueName, throwOnMissingValue: false);
        }
    }
}

/// <summary>
/// Lossless, culture-invariant serialization and restoration for Windows registry values
/// across DWord, QWord, String, ExpandString, Binary, and MultiString value kinds.
/// </summary>
internal static class RegistryValueCodec
{
    public static string Serialize(object? value, RegistryValueKind kind)
    {
        if (value is null)
        {
            return string.Empty;
        }

        return kind switch
        {
            RegistryValueKind.DWord => Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            RegistryValueKind.QWord => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            RegistryValueKind.Binary when value is byte[] bytes => Convert.ToBase64String(bytes),
            RegistryValueKind.MultiString when value is string[] arr => JsonSerializer.Serialize(arr),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }

    public static object Deserialize(string? serialized, RegistryValueKind kind)
    {
        return kind switch
        {
            RegistryValueKind.DWord => int.TryParse(serialized, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv) ? iv : 0,
            RegistryValueKind.QWord => long.TryParse(serialized, NumberStyles.Integer, CultureInfo.InvariantCulture, out long lv) ? lv : 0L,
            RegistryValueKind.Binary => string.IsNullOrEmpty(serialized) ? Array.Empty<byte>() : Convert.FromBase64String(serialized),
            RegistryValueKind.MultiString => string.IsNullOrEmpty(serialized)
                ? Array.Empty<string>()
                : JsonSerializer.Deserialize<string[]>(serialized) ?? Array.Empty<string>(),
            _ => serialized ?? string.Empty
        };
    }
}

public interface IElevationService
{
    bool IsElevated { get; }
    bool TryRelaunchElevated(string? arguments = null);
}

public sealed class WindowsElevationService : IElevationService
{
    private static readonly char[] DisallowedElevationArgChars = ['&', '|', ';', '<', '>', '`', '$', '\r', '\n', '\0'];

    public bool IsElevated
    {
        get
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public bool TryRelaunchElevated(string? arguments = null)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return false;
        }

        string safeArgs = arguments?.Trim() ?? string.Empty;
        if (safeArgs.Length > 256 ||
            safeArgs.Any(char.IsControl) ||
            safeArgs.IndexOfAny(DisallowedElevationArgChars) >= 0)
        {
            throw new SecurityPolicyViolationException(
                "SEC-ELEV-001",
                "Elevated relaunch arguments contain disallowed characters or exceed maximum length.");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = safeArgs,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(startInfo);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // User declined UAC prompt
            return false;
        }
    }
}

public sealed record RestorePointResult(bool Created, string Message);

public interface IRestorePointService
{
    Task<RestorePointResult> TryCreateRestorePointAsync(string description, CancellationToken cancellationToken = default);
}

public sealed class WindowsRestorePointService : IRestorePointService
{
    private readonly IElevationService _elevationService;

    public WindowsRestorePointService(IElevationService elevationService)
    {
        _elevationService = elevationService;
    }

    public Task<RestorePointResult> TryCreateRestorePointAsync(string description, CancellationToken cancellationToken = default)
    {
        if (!_elevationService.IsElevated)
        {
            return Task.FromResult(new RestorePointResult(
                false,
                "Skipped restore point: standard-user session (individual setting snapshots still recorded in transaction journal)."));
        }

        return Task.Run(() =>
        {
            try
            {
                var info = new RestorePointInfo
                {
                    dwEventType = 100, // BEGIN_SYSTEM_CHANGE
                    dwRestorePtType = 12, // MODIFY_SETTINGS
                    llSequenceNumber = 0,
                    szDescription = description.Length > 250 ? description[..250] : description
                };

                bool ok = SRSetRestorePointW(ref info, out StateMgrStatus status);
                if (ok && status.nStatus == 0)
                {
                    return new RestorePointResult(true, $"Windows System Restore Point created (#{status.llSequenceNumber}).");
                }

                return new RestorePointResult(
                    false,
                    $"Windows System Restore Point was not created (code {status.nStatus}; System Protection may be disabled or throttled to one restore point per 24 hours). Individual setting backups remain active.");
            }
            catch (Exception ex)
            {
                return new RestorePointResult(
                    false,
                    $"Restore point unavailable ({ex.Message}). Individual setting backups remain active.");
            }
        }, cancellationToken);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RestorePointInfo
    {
        public int dwEventType;
        public int dwRestorePtType;
        public long llSequenceNumber;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szDescription;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StateMgrStatus
    {
        public int nStatus;
        public long llSequenceNumber;
    }

    [DllImport("srclient.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SRSetRestorePointW(ref RestorePointInfo pRestorePtSpec, out StateMgrStatus pSMgrStatus);
}
