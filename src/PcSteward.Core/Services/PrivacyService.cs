using Microsoft.Win32;
using PcSteward.Core.Models;

namespace PcSteward.Core.Services;

public interface IPrivacyService
{
    IReadOnlyList<PrivacySettingItem> GetPrivacySettings();
    Task<OptimizationApplyResult> SetPrivacyControlAsync(
        string settingId,
        bool enablePrivacyProtection,
        bool userConfirmed,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages documented, user-level, reversible Windows privacy controls without
/// breaking Windows Update, Defender, SmartScreen, or sign-in features.
/// </summary>
public sealed class WindowsPrivacyService : IPrivacyService
{
    internal sealed record PrivacyRule(
        string Id,
        string Title,
        string Category,
        string Description,
        RegistryHive Hive,
        string SubKeyPath,
        string ValueName,
        int PrivacyOnValue,
        int WindowsDefaultValue,
        string RiskNote,
        string DocumentationUrl,
        string SupportedWindowsVersions);

    internal static readonly IReadOnlyList<PrivacyRule> Rules =
    [
        new(
            "privacy-advertising-id",
            "Disable Windows Advertising ID",
            "Personalization & Ads",
            "Prevents apps from using the per-user Windows advertising ID to personalize ads across apps.",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled",
            PrivacyOnValue: 0,
            WindowsDefaultValue: 1,
            "No impact on Windows Update, Defender, or app stability.",
            "https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services",
            "Windows 10 & Windows 11"),
        new(
            "privacy-tailored-experiences",
            "Disable Tailored Experiences with Diagnostic Data",
            "Diagnostics & Recommendations",
            "Stops Windows from using diagnostic data to offer personalized tips, ads, and recommendations.",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Privacy",
            "TailoredExperiencesWithDiagnosticDataEnabled",
            PrivacyOnValue: 0,
            WindowsDefaultValue: 1,
            "Safe user-level preference; does not affect security diagnostics or updates.",
            "https://learn.microsoft.com/en-us/windows/privacy/configure-windows-diagnostic-data-in-your-organization",
            "Windows 10 & Windows 11"),
        new(
            "privacy-start-launch-tracking",
            "Disable Start Menu App Launch Tracking",
            "Shell & Activity",
            "Stops Windows from tracking app launches to customize Start and search result ordering.",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "Start_TrackProgs",
            PrivacyOnValue: 0,
            WindowsDefaultValue: 1,
            "Start menu will no longer populate the 'Most used' app list.",
            "https://learn.microsoft.com/en-us/windows/privacy/manage-windows-2004-endpoints",
            "Windows 10 & Windows 11"),
        new(
            "privacy-content-delivery-tips",
            "Disable Windows Tips & Suggested Content in Settings",
            "Personalization & Ads",
            "Turns off promotional tips and suggested content banners inside the Windows Settings app.",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SubscribedContent-338393Enabled",
            PrivacyOnValue: 0,
            WindowsDefaultValue: 1,
            "Pure UI preference; fully reversible.",
            "https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services",
            "Windows 10 & Windows 11"),
        new(
            "privacy-start-suggestions",
            "Disable Start Menu App Suggestions",
            "Personalization & Ads",
            "Disables occasional promoted app suggestions in the Start menu.",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SystemPaneSuggestionsEnabled",
            PrivacyOnValue: 0,
            WindowsDefaultValue: 1,
            "Pure UI preference; does not remove installed Microsoft Store apps.",
            "https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services",
            "Windows 10 & Windows 11"),
        new(
            "privacy-lockscreen-tips",
            "Disable Lock Screen Tips and Fun Facts",
            "Personalization & Ads",
            "Prevents Windows from displaying tips and promotional overlays on the lock screen.",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "RotatingLockScreenOverlayEnabled",
            PrivacyOnValue: 0,
            WindowsDefaultValue: 1,
            "Pure UI preference; lock screen wallpaper continues working normally.",
            "https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services",
            "Windows 10 & Windows 11"),
        new(
            "privacy-feedback-frequency",
            "Silence Windows Feedback Prompts",
            "Diagnostics & Recommendations",
            "Sets Windows Feedback Hub prompt frequency to Never (NumberOfSIUFInPeriod = 0).",
            RegistryHive.CurrentUser,
            @"Software\Microsoft\Siuf\Rules",
            "NumberOfSIUFInPeriod",
            PrivacyOnValue: 0,
            WindowsDefaultValue: 1,
            "Stops popup feedback surveys; you can still open Feedback Hub manually.",
            "https://learn.microsoft.com/en-us/windows/privacy/configure-windows-diagnostic-data-in-your-organization",
            "Windows 10 & Windows 11")
    ];

    private readonly IRegistryAccessor _registry;
    private readonly ITransactionJournalService _journal;

    public WindowsPrivacyService(IRegistryAccessor registry, ITransactionJournalService journal)
    {
        _registry = registry;
        _journal = journal;
    }

    public IReadOnlyList<PrivacySettingItem> GetPrivacySettings()
    {
        var items = new List<PrivacySettingItem>(Rules.Count);
        foreach (PrivacyRule rule in Rules)
        {
            RegistryReadResult current = _registry.ReadValue(rule.Hive, rule.SubKeyPath, rule.ValueName);
            bool privacyOn = current.Exists && current.Value is int v && v == rule.PrivacyOnValue;
            string currentDisplay = !current.Exists
                ? "Not explicitly set (Windows default)"
                : $"{current.Value} ({(privacyOn ? "Privacy-preserving" : "Windows default")})";

            items.Add(new PrivacySettingItem(
                rule.Id,
                rule.Title,
                rule.Category,
                rule.Description,
                $@"HKCU\{rule.SubKeyPath}\{rule.ValueName}",
                privacyOn,
                currentDisplay,
                $"{rule.PrivacyOnValue} (Disabled / Privacy-preserving)",
                rule.RiskNote,
                rule.DocumentationUrl,
                RequiresElevation: false,
                rule.SupportedWindowsVersions));
        }

        return items;
    }

    public async Task<OptimizationApplyResult> SetPrivacyControlAsync(
        string settingId,
        bool enablePrivacyProtection,
        bool userConfirmed,
        CancellationToken cancellationToken = default)
    {
        if (!userConfirmed)
        {
            return new OptimizationApplyResult(false, false, "Explicit user confirmation is required before changing privacy settings.", null);
        }

        PrivacyRule? rule = Rules.FirstOrDefault(r => r.Id.Equals(settingId, StringComparison.OrdinalIgnoreCase));
        if (rule is null)
        {
            return new OptimizationApplyResult(false, false, $"Unknown privacy setting '{settingId}'.", null);
        }

        RegistryReadResult existing = _registry.ReadValue(rule.Hive, rule.SubKeyPath, rule.ValueName);
        int targetVal = enablePrivacyProtection ? rule.PrivacyOnValue : rule.WindowsDefaultValue;

        var snap = new RegistrySnapshot(
            rule.Hive.ToString(),
            rule.SubKeyPath,
            rule.ValueName,
            existing.Exists,
            existing.Exists ? existing.Kind.ToString() : null,
            existing.Exists ? RegistryValueCodec.Serialize(existing.Value, existing.Kind) : null,
            RegistryValueKind.DWord.ToString(),
            RegistryValueCodec.Serialize(targetVal, RegistryValueKind.DWord));

        _registry.WriteValue(rule.Hive, rule.SubKeyPath, rule.ValueName, targetVal, RegistryValueKind.DWord);

        TransactionJournalEntry entry;
        try
        {
            entry = await _journal.AppendAsync(new TransactionJournalEntry(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                rule.Id,
                $"{(enablePrivacyProtection ? "Apply" : "Restore default")}: {rule.Title}",
                OptimizationCategory.Privacy,
                TransactionActionType.PrivacyChange,
                TransactionStatus.Applied,
                IsReversible: true,
                ElevationUsed: false,
                Description: $"Set HKCU\\{rule.SubKeyPath}\\{rule.ValueName} to {targetVal} (previous: {(existing.Exists ? existing.Value : "not set")}).",
                RegistrySnapshots: [snap],
                StartupSnapshots: [],
                PowerPlanSnapshot: null,
                DriverBackupRecord: null,
                CleanupBytesFreed: null,
                CleanupFilesRemoved: null,
                RestorePointAttempted: false,
                RestorePointMessage: null,
                RolledBackAtUtc: null,
                IntegritySha256: string.Empty), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Revert registry write if journal persistence failed so no unjournaled mutation remains
            try
            {
                if (!existing.Exists)
                {
                    _registry.DeleteValueIfExists(rule.Hive, rule.SubKeyPath, rule.ValueName);
                }
                else
                {
                    object restored = RegistryValueCodec.Deserialize(snap.OriginalValueSerialized, existing.Kind);
                    _registry.WriteValue(rule.Hive, rule.SubKeyPath, rule.ValueName, restored, existing.Kind);
                }
            }
            catch
            {
            }

            throw;
        }

        return new OptimizationApplyResult(
            true,
            false,
            $"Updated '{rule.Title}'. Original registry state saved in Optimization History.",
            entry);
    }
}
