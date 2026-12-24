using System.Diagnostics;
using System.Globalization;
using PcSteward.Core.Models;
using PcSteward.Core.Security;
using PcSteward.Core.Services;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PcSteward.App.Services;

public sealed record CliLaunchOptions(
    string? InitialPage,
    AppThemePreference? ThemeOverride,
    string? VerifyReportPath);

public static class UiHelpers
{
    public static string FormatBytes(long bytes)
    {
        if (bytes < 0)
        {
            return "-" + WindowsStorageAnalyzerService.FormatBytes(Math.Abs(bytes));
        }

        return WindowsStorageAnalyzerService.FormatBytes(bytes);
    }

    public static string FormatVram(long bytes)
    {
        if (bytes <= 0)
        {
            return "Shared / System-managed";
        }

        return FormatBytes(bytes);
    }

    public static string FormatLinkSpeed(long? bitsPerSecond)
    {
        if (bitsPerSecond is null or <= 0)
        {
            return "Not reported";
        }

        double bps = bitsPerSecond.Value;
        if (bps >= 1_000_000_000.0)
        {
            return $"{bps / 1_000_000_000.0:0.##} Gbps";
        }

        if (bps >= 1_000_000.0)
        {
            return $"{bps / 1_000_000.0:0.#} Mbps";
        }

        return $"{bps / 1_000.0:0.#} Kbps";
    }

    public static string FormatTimestampLocal(DateTimeOffset utc)
    {
        return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
    }

    public static string FormatDateShort(DateTime? dt)
    {
        return dt is null ? "Unknown" : dt.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static bool TryOpenVerifiedOfficialUrl(string? url, out string errorMessage)
    {
        errorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(url))
        {
            errorMessage = "No official source URL is available for this item.";
            return false;
        }

        try
        {
            SecurityPolicyGuard.EnsureOfficialDriverUrl(url);
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public static async Task<string?> PickOpenFileAsync(nint hwnd, params string[] extensions)
    {
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.Downloads
        };

        foreach (string ext in extensions)
        {
            picker.FileTypeFilter.Add(ext.StartsWith('.') ? ext : "." + ext);
        }

        InitializeWithWindow.Initialize(picker, hwnd);
        StorageFile? file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickSaveFileAsync(
        nint hwnd,
        string suggestedFileName,
        string fileTypeLabel,
        string extension)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = suggestedFileName
        };

        string ext = extension.StartsWith('.') ? extension : "." + extension;
        picker.FileTypeChoices.Add(fileTypeLabel, new List<string> { ext });

        InitializeWithWindow.Initialize(picker, hwnd);
        StorageFile? file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickFolderAsync(nint hwnd)
    {
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        picker.FileTypeFilter.Add("*");

        InitializeWithWindow.Initialize(picker, hwnd);
        StorageFolder? folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public static CliLaunchOptions ParseCliArguments(string[] args)
    {
        string? initialPage = null;
        AppThemePreference? themeOverride = null;
        string? verifyReportPath = null;

        for (int i = 0; i < args.Length; i++)
        {
            string current = args[i].Trim();
            if (current.Equals("--page", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                initialPage = args[++i].Trim().ToLowerInvariant();
            }
            else if (current.StartsWith("--page=", StringComparison.OrdinalIgnoreCase))
            {
                initialPage = current["--page=".Length..].Trim().ToLowerInvariant();
            }
            else if (current.Equals("--theme", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                themeOverride = ParseTheme(args[++i]);
            }
            else if (current.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase))
            {
                themeOverride = ParseTheme(current["--theme=".Length..]);
            }
            else if (current.Equals("--verify-and-exit", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                verifyReportPath = args[++i].Trim();
            }
            else if (current.StartsWith("--verify-and-exit=", StringComparison.OrdinalIgnoreCase))
            {
                verifyReportPath = current["--verify-and-exit=".Length..].Trim();
            }
        }

        return new CliLaunchOptions(initialPage, themeOverride, verifyReportPath);
    }

    /// <summary>
    /// Validates a CLI-supplied verification report path so --verify-and-exit can only write
    /// a local .json file outside OS system directories and PC Steward's own journal folder.
    /// </summary>
    public static bool TryValidateSafeReportPath(string? rawPath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath) || rawPath.Any(char.IsControl))
        {
            return false;
        }

        string trimmed = rawPath.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        if (trimmed.IndexOf(':', startIndex: Math.Min(trimmed.Length, 2)) >= 0)
        {
            return false;
        }

        string candidate;
        try
        {
            candidate = Path.GetFullPath(trimmed);
        }
        catch
        {
            return false;
        }

        if (!Path.GetExtension(candidate).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (candidate.StartsWith(@"\\", StringComparison.Ordinal) ||
            candidate.IndexOf(':', startIndex: Math.Min(candidate.Length, 2)) >= 0)
        {
            return false;
        }

        string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] blockedRoots =
        [
            Environment.SystemDirectory,
            string.IsNullOrWhiteSpace(windowsDir) ? string.Empty : Path.Combine(windowsDir, "SysWOW64"),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            string.IsNullOrWhiteSpace(localAppData) ? string.Empty : Path.Combine(localAppData, "PcSteward")
        ];

        foreach (string root in blockedRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            string fullRoot = Path.GetFullPath(root);
            string prefix = fullRoot.EndsWith(Path.DirectorySeparatorChar) ? fullRoot : fullRoot + Path.DirectorySeparatorChar;
            if (candidate.Equals(fullRoot, StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (File.Exists(candidate) && (File.GetAttributes(candidate) & System.IO.FileAttributes.ReparsePoint) != 0)
        {
            return false;
        }

        string? parent = Path.GetDirectoryName(candidate);
        if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent) &&
            (File.GetAttributes(parent) & System.IO.FileAttributes.ReparsePoint) != 0)
        {
            return false;
        }

        fullPath = candidate;
        return true;
    }

    private static AppThemePreference? ParseTheme(string value)
    {
        return value.Trim().ToLowerInvariant() switch
        {
            "light" => AppThemePreference.Light,
            "dark" => AppThemePreference.Dark,
            "system" => AppThemePreference.System,
            _ => null
        };
    }
}
