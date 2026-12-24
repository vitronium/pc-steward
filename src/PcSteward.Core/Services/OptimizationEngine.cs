using Microsoft.Win32;
using PcSteward.Core.Models;

namespace PcSteward.Core.Services;

public interface IOptimizationEngine
{
    IReadOnlyList<OptimizationDefinition> GetCatalog();
    Task<IReadOnlyList<OptimizationEvaluation>> EvaluateAllAsync(
        HardwareProfile hardwareProfile,
        CancellationToken cancellationToken = default);
    Task<OptimizationApplyResult> ApplyAsync(
        string optimizationId,
        HardwareProfile hardwareProfile,
        bool userConfirmed,
        bool createRestorePointIfSupported = true,
        CancellationToken cancellationToken = default);
    Task<RollbackResult> RollbackTransactionAsync(
        string transactionId,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RollbackResult>> RollbackBatchAsync(
        IEnumerable<string> transactionIds,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Safe, evidence-based optimization engine.
/// Every optimization has an explicit preview, hardware/OS qualification check, exact pre-state
/// snapshot in the transaction journal, and a verified rollback path.
/// Zero placebo tweaks, zero RAM cleaners, zero security-weakening changes.
/// </summary>
public sealed class SafeOptimizationEngine : IOptimizationEngine
{
    private sealed record RegistrySpec(
        RegistryHive Hive,
        string SubKeyPath,
        string ValueName,
        object TargetValue,
        RegistryValueKind ValueKind,
        Func<RegistryReadResult, bool> IsAlreadyInTargetState);

    private sealed record OptimizationBlueprint(
        OptimizationDefinition Definition,
        Func<HardwareProfile, (bool Applicable, string Reason)> QualificationCheck,
        IReadOnlyList<RegistrySpec> RegistryChanges);

    private readonly IRegistryAccessor _registry;
    private readonly ITransactionJournalService _journal;
    private readonly IElevationService _elevation;
    private readonly IRestorePointService _restorePointService;
    private readonly IStartupManagerService _startupService;
    private readonly IPowerBatteryService _powerBatteryService;
    private readonly IDriverDiscoveryService _driverService;
    private readonly IReadOnlyList<OptimizationBlueprint> _blueprints;

    public SafeOptimizationEngine(
        IRegistryAccessor registry,
        ITransactionJournalService journal,
        IElevationService elevation,
        IRestorePointService restorePointService,
        IStartupManagerService startupService,
        IPowerBatteryService powerBatteryService,
        IDriverDiscoveryService driverService)
    {
        _registry = registry;
        _journal = journal;
        _elevation = elevation;
        _restorePointService = restorePointService;
        _startupService = startupService;
        _powerBatteryService = powerBatteryService;
        _driverService = driverService;
        _blueprints = BuildCatalog();
    }

    public IReadOnlyList<OptimizationDefinition> GetCatalog() =>
        _blueprints.Select(b => b.Definition).ToList();

    public Task<IReadOnlyList<OptimizationEvaluation>> EvaluateAllAsync(
        HardwareProfile hardwareProfile,
        CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<OptimizationEvaluation>>(() =>
        {
            var results = new List<OptimizationEvaluation>(_blueprints.Count);
            foreach (OptimizationBlueprint bp in _blueprints)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (bool applicable, string reason) = bp.QualificationCheck(hardwareProfile);

                var previews = new List<SettingChangePreview>();
                bool allOptimized = bp.RegistryChanges.Count > 0;
                foreach (RegistrySpec spec in bp.RegistryChanges)
                {
                    RegistryReadResult current = _registry.ReadValue(spec.Hive, spec.SubKeyPath, spec.ValueName);
                    bool inTarget = spec.IsAlreadyInTargetState(current);
                    if (!inTarget)
                    {
                        allOptimized = false;
                    }

                    previews.Add(new SettingChangePreview(
                        "Registry",
                        $@"{FormatHive(spec.Hive)}\{spec.SubKeyPath}",
                        spec.ValueName,
                        current.Exists ? $"{current.Value} ({current.Kind})" : "Not set (Windows default)",
                        $"{spec.TargetValue} ({spec.ValueKind})",
                        IsReversible: true));
                }

                string stateSummary = !applicable
                    ? $"Not applicable: {reason}"
                    : allOptimized
                        ? "Already configured in recommended state."
                        : "Available to apply after review.";

                results.Add(new OptimizationEvaluation(
                    bp.Definition,
                    applicable,
                    reason,
                    allOptimized,
                    stateSummary,
                    previews));
            }

            return results;
        }, cancellationToken);
    }

    public async Task<OptimizationApplyResult> ApplyAsync(
        string optimizationId,
        HardwareProfile hardwareProfile,
        bool userConfirmed,
        bool createRestorePointIfSupported = true,
        CancellationToken cancellationToken = default)
    {
        if (!userConfirmed)
        {
            return new OptimizationApplyResult(
                false,
                false,
                "Blocked: user review and explicit confirmation are required before applying any optimization.",
                null);
        }

        OptimizationBlueprint? bp = _blueprints.FirstOrDefault(
            b => b.Definition.Id.Equals(optimizationId, StringComparison.OrdinalIgnoreCase));
        if (bp is null)
        {
            return new OptimizationApplyResult(false, false, $"Unknown optimization ID '{optimizationId}'.", null);
        }

        (bool applicable, string reason) = bp.QualificationCheck(hardwareProfile);
        if (!applicable)
        {
            return new OptimizationApplyResult(false, false, $"Optimization '{bp.Definition.Title}' does not apply to this machine: {reason}", null);
        }

        if (bp.Definition.ElevationRequired == ElevationRequirement.Administrator && !_elevation.IsElevated)
        {
            return new OptimizationApplyResult(
                false,
                RequiresElevation: true,
                $"'{bp.Definition.Title}' modifies machine-wide settings and requires Administrator permission.",
                null);
        }

        bool restoreAttempted = false;
        string? restoreMsg = null;
        if (createRestorePointIfSupported && bp.Definition.ElevationRequired == ElevationRequirement.Administrator)
        {
            restoreAttempted = true;
            RestorePointResult rp = await _restorePointService
                .TryCreateRestorePointAsync($"PC Steward: {bp.Definition.Title}", cancellationToken)
                .ConfigureAwait(false);
            restoreMsg = rp.Message;
        }

        var writtenSnapshots = new List<RegistrySnapshot>();
        try
        {
            foreach (RegistrySpec spec in bp.RegistryChanges)
            {
                RegistryReadResult existing = _registry.ReadValue(spec.Hive, spec.SubKeyPath, spec.ValueName);
                var snap = new RegistrySnapshot(
                    spec.Hive.ToString(),
                    spec.SubKeyPath,
                    spec.ValueName,
                    existing.Exists,
                    existing.Exists ? existing.Kind.ToString() : null,
                    existing.Exists ? RegistryValueCodec.Serialize(existing.Value, existing.Kind) : null,
                    spec.ValueKind.ToString(),
                    RegistryValueCodec.Serialize(spec.TargetValue, spec.ValueKind));

                _registry.WriteValue(spec.Hive, spec.SubKeyPath, spec.ValueName, spec.TargetValue, spec.ValueKind);
                writtenSnapshots.Add(snap);
            }
        }
        catch (Exception ex)
        {
            // Roll back any successfully applied partial writes immediately on error
            TryRestoreRegistrySnapshotsBestEffort(writtenSnapshots);
            return new OptimizationApplyResult(false, false, $"Failed to apply '{bp.Definition.Title}' ({ex.Message}). Partial writes were reverted.", null);
        }

        TransactionJournalEntry entry;
        try
        {
            entry = await _journal.AppendAsync(new TransactionJournalEntry(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                bp.Definition.Id,
                bp.Definition.Title,
                bp.Definition.Category,
                TransactionActionType.RegistryWrite,
                TransactionStatus.Applied,
                IsReversible: true,
                ElevationUsed: bp.Definition.ElevationRequired == ElevationRequirement.Administrator,
                Description: $"Applied '{bp.Definition.Title}' ({writtenSnapshots.Count} registry setting(s)). Original values recorded for exact undo.",
                RegistrySnapshots: writtenSnapshots,
                StartupSnapshots: [],
                PowerPlanSnapshot: null,
                DriverBackupRecord: null,
                CleanupBytesFreed: null,
                CleanupFilesRemoved: null,
                RestorePointAttempted: restoreAttempted,
                RestorePointMessage: restoreMsg,
                RolledBackAtUtc: null,
                IntegritySha256: string.Empty), cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Never leave an unjournaled system mutation behind if journal persistence fails
            TryRestoreRegistrySnapshotsBestEffort(writtenSnapshots);
            throw;
        }

        return new OptimizationApplyResult(
            true,
            false,
            $"Applied '{bp.Definition.Title}'. Original state is saved in Optimization History.",
            entry);
    }

    public async Task<RollbackResult> RollbackTransactionAsync(
        string transactionId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<TransactionJournalEntry> entries = await _journal.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        TransactionJournalEntry? entry = entries.FirstOrDefault(e => e.TransactionId.Equals(transactionId, StringComparison.Ordinal));
        if (entry is null)
        {
            return new RollbackResult(false, false, $"Transaction '{transactionId}' was not found.", null);
        }

        if (!_journal.VerifyEntryIntegrity(entry))
        {
            return new RollbackResult(false, false, "Rollback refused: journal entry integrity hash check failed (file may have been modified externally).", entry);
        }

        if (entry.Status == TransactionStatus.RolledBack)
        {
            return new RollbackResult(true, false, $"Transaction '{entry.Title}' was already rolled back.", entry);
        }

        if (!entry.IsReversible)
        {
            return new RollbackResult(false, false, $"Transaction '{entry.Title}' is non-reversible (for example, deleted temporary files cannot be recreated).", entry);
        }

        return entry.ActionType switch
        {
            TransactionActionType.StartupToggle =>
                await _startupService.RollbackStartupSnapshotAsync(entry, cancellationToken).ConfigureAwait(false),
            TransactionActionType.PowerPlanSwitch =>
                await _powerBatteryService.RollbackPowerPlanAsync(entry, cancellationToken).ConfigureAwait(false),
            (TransactionActionType.DriverBackup or TransactionActionType.DriverInstall) when entry.DriverBackupRecord is not null =>
                await RollbackDriverEntryAsync(entry, cancellationToken).ConfigureAwait(false),
            TransactionActionType.RegistryWrite or TransactionActionType.PrivacyChange =>
                await RollbackRegistryEntryAsync(entry, cancellationToken).ConfigureAwait(false),
            _ => new RollbackResult(false, false, $"Unsupported rollback action type '{entry.ActionType}'.", entry)
        };
    }

    public async Task<IReadOnlyList<RollbackResult>> RollbackBatchAsync(
        IEnumerable<string> transactionIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transactionIds);
        List<string> distinctIds = transactionIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (distinctIds.Count == 0)
        {
            return [];
        }

        // Sort requested transactions in strict reverse-chronological (LIFO) order so overlapping
        // edits unwind cleanly back to the earliest pre-change state.
        IReadOnlyList<TransactionJournalEntry> allEntries = await _journal.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<string, TransactionJournalEntry> entryMap = allEntries.ToDictionary(e => e.TransactionId, StringComparer.Ordinal);

        List<string> orderedIds = distinctIds
            .OrderByDescending(id => entryMap.TryGetValue(id, out TransactionJournalEntry? e) ? e.TimestampUtc : DateTimeOffset.MinValue)
            .ToList();

        var results = new List<RollbackResult>(orderedIds.Count);
        foreach (string id in orderedIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RollbackResult res = await RollbackTransactionAsync(id, cancellationToken).ConfigureAwait(false);
            results.Add(res);
        }

        return results;
    }

    private async Task<RollbackResult> RollbackDriverEntryAsync(
        TransactionJournalEntry entry,
        CancellationToken cancellationToken)
    {
        DriverUpdateResult res = await _driverService
            .RollbackDriverAsync(entry.DriverBackupRecord!, cancellationToken)
            .ConfigureAwait(false);

        if (!res.Succeeded)
        {
            return new RollbackResult(false, res.RequiresElevation, res.Message, entry);
        }

        TransactionJournalEntry updated = await _journal.UpdateStatusAsync(
            entry.TransactionId,
            TransactionStatus.RolledBack,
            DateTimeOffset.UtcNow,
            cancellationToken).ConfigureAwait(false);

        return new RollbackResult(true, false, res.Message, updated);
    }

    private async Task<RollbackResult> RollbackRegistryEntryAsync(
        TransactionJournalEntry entry,
        CancellationToken cancellationToken)
    {
        bool needsAdmin = entry.RegistrySnapshots.Any(s =>
            s.Hive.Equals(RegistryHive.LocalMachine.ToString(), StringComparison.OrdinalIgnoreCase));

        if (needsAdmin && !_elevation.IsElevated)
        {
            return new RollbackResult(
                false,
                RequiresElevation: true,
                $"Administrator permission is required to revert machine-wide registry changes in '{entry.Title}'.",
                entry);
        }

        try
        {
            RestoreRegistrySnapshots(entry.RegistrySnapshots);
            TransactionJournalEntry updated = await _journal.UpdateStatusAsync(
                entry.TransactionId,
                TransactionStatus.RolledBack,
                DateTimeOffset.UtcNow,
                cancellationToken).ConfigureAwait(false);

            return new RollbackResult(true, false, $"Successfully restored original state for '{entry.Title}'.", updated);
        }
        catch (Exception ex)
        {
            await _journal.UpdateStatusAsync(entry.TransactionId, TransactionStatus.RollbackFailed, null, cancellationToken).ConfigureAwait(false);
            return new RollbackResult(false, false, $"Rollback failed for '{entry.Title}': {ex.Message}", entry);
        }
    }

    private void RestoreRegistrySnapshots(IReadOnlyList<RegistrySnapshot> snapshots)
    {
        for (int i = snapshots.Count - 1; i >= 0; i--)
        {
            RestoreSingleRegistrySnapshot(snapshots[i]);
        }
    }

    private void TryRestoreRegistrySnapshotsBestEffort(IReadOnlyList<RegistrySnapshot> snapshots)
    {
        for (int i = snapshots.Count - 1; i >= 0; i--)
        {
            try
            {
                RestoreSingleRegistrySnapshot(snapshots[i]);
            }
            catch
            {
                // Continue reverting remaining snapshots during failure recovery
            }
        }
    }

    private void RestoreSingleRegistrySnapshot(RegistrySnapshot snap)
    {
        if (!Enum.TryParse<RegistryHive>(snap.Hive, ignoreCase: false, out RegistryHive hive))
        {
            throw new InvalidOperationException($"Unsupported registry hive '{snap.Hive}' in rollback snapshot.");
        }

        if (!snap.ExistedBefore)
        {
            _registry.DeleteValueIfExists(hive, snap.SubKeyPath, snap.ValueName);
            return;
        }

        RegistryValueKind kind = Enum.TryParse(snap.OriginalValueKind, out RegistryValueKind parsedKind)
            ? parsedKind
            : RegistryValueKind.DWord;

        object restoredValue = RegistryValueCodec.Deserialize(snap.OriginalValueSerialized, kind);
        _registry.WriteValue(hive, snap.SubKeyPath, snap.ValueName, restoredValue, kind);
    }

    private static IReadOnlyList<OptimizationBlueprint> BuildCatalog()
    {
        return
        [
            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-storage-sense-enable",
                    Title: "Enable Windows Storage Sense Automatic Maintenance",
                    Category: OptimizationCategory.Storage,
                    Summary: "Enables Microsoft's built-in Storage Sense to clean temporary files automatically while explicitly keeping Downloads untouched.",
                    WhyItHelps: "Prevents system drive bloat over months of use without requiring manual cleanup scripts or background third-party cleaners.",
                    ExpectedBenefit: "Keeps free space available on the system drive and prevents SSD slowdown near full capacity.",
                    RisksAndSideEffects: "Storage Sense cleans temporary app files; Downloads auto-cleanup is explicitly forced OFF (32 = 0) so personal files are never removed.",
                    SupportedWindowsVersions: "Windows 10 (1809+) and Windows 11",
                    HardwareRequirements: "Any Windows PC or laptop.",
                    DocumentationUrl: "https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-storage",
                    Risk: OptimizationRisk.Low,
                    ElevationRequired: ElevationRequirement.StandardUser,
                    IsReversible: true,
                    MeasurementHint: "Track system drive free space before and after routine usage."),
                QualificationCheck: _ => (true, "Supported on all Windows 10 and Windows 11 installations."),
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy",
                        "01",
                        1,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 1),
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy",
                        "04",
                        1,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 1),
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy",
                        "32",
                        0,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 0)
                ]),

            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-win11-windowed-vrr",
                    Title: "Enable Windows 11 Windowed Optimization & Variable Refresh Rate",
                    Category: OptimizationCategory.DisplayAndGpu,
                    Summary: "Enables Windows 11 flip-model optimizations for windowed apps and VRR support without altering existing GPU preferences.",
                    WhyItHelps: "Reduces presentation latency and improves frame pacing for windowed and borderless 3D applications on Windows 11 22H2+.",
                    ExpectedBenefit: "Lower display presentation latency in windowed DX10/DX11 apps on Windows 11; no artificial FPS claims.",
                    RisksAndSideEffects: "Windows 11 22H2 (Build 22621+) only. Reversible via Optimization History.",
                    SupportedWindowsVersions: "Windows 11 22H2 (Build 22621) and newer",
                    HardwareRequirements: "Windows 11 22H2+ with WDDM display driver.",
                    DocumentationUrl: "https://devblogs.microsoft.com/directx/updates-in-graphics-and-gaming/",
                    Risk: OptimizationRisk.Low,
                    ElevationRequired: ElevationRequirement.StandardUser,
                    IsReversible: true,
                    MeasurementHint: "Configuration change; gated to Windows 11 Build 22621+."),
                QualificationCheck: hp => hp.OperatingSystem.BuildNumber >= 22621
                    ? (true, "Windows 11 Build 22621+ detected.")
                    : (false, $"Requires Windows 11 22H2 (Build 22621+); detected Build {hp.OperatingSystem.BuildNumber}."),
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"Software\Microsoft\DirectX\UserGpuPreferences",
                        "DirectXUserGlobalSettings",
                        "VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;",
                        RegistryValueKind.String,
                        r => r.Exists && r.Value is string s &&
                             s.Contains("SwapEffectUpgradeEnable=1", StringComparison.OrdinalIgnoreCase) &&
                             s.Contains("VRROptimizeEnable=1", StringComparison.OrdinalIgnoreCase))
                ]),

            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-background-apps-limit",
                    Title: "Limit UWP / Store Apps Running in Background",
                    Category: OptimizationCategory.BackgroundApps,
                    Summary: "Prevents packaged Store apps from running background wake tasks when closed.",
                    WhyItHelps: "Reduces idle CPU wakeups, background RAM occupancy, and laptop battery drain from unused Store apps.",
                    ExpectedBenefit: "Lower idle process wakeups and modest battery life improvement on laptops with many Store apps.",
                    RisksAndSideEffects: "Store apps (such as Mail, Weather, or Widgets) will only refresh when opened. Does not affect Win32 apps, Windows Update, or Windows Defender.",
                    SupportedWindowsVersions: "Windows 10 and Windows 11 (legacy GlobalUserDisabled user preference)",
                    HardwareRequirements: "Most impactful on laptops and 8 GB RAM machines.",
                    DocumentationUrl: "https://learn.microsoft.com/en-us/windows/privacy/manage-windows-2004-endpoints",
                    Risk: OptimizationRisk.Low,
                    ElevationRequired: ElevationRequirement.StandardUser,
                    IsReversible: true,
                    MeasurementHint: "Compare idle background process count and idle CPU% before and after sign-out/sign-in."),
                QualificationCheck: _ => (true, "Applies to current user profile on Windows 10 and Windows 11."),
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications",
                        "GlobalUserDisabled",
                        1,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 1)
                ]),

            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-game-dvr-capture-off",
                    Title: "Disable Background Game DVR Screen Recording",
                    Category: OptimizationCategory.DisplayAndGpu,
                    Summary: "Disables continuous background video capture buffers used by Game Bar DVR when you do not record gameplay.",
                    WhyItHelps: "Avoids unnecessary GPU video encoder allocation and background memory buffering on laptops and workstations.",
                    ExpectedBenefit: "Lower background GPU encoder usage and slight memory/battery savings when running 3D or hardware-accelerated apps.",
                    RisksAndSideEffects: "Background 'Record last 30 seconds' replay clips will be turned off until re-enabled.",
                    SupportedWindowsVersions: "Windows 10 and Windows 11",
                    HardwareRequirements: "Any GPU; especially helpful on laptops with integrated graphics.",
                    DocumentationUrl: "https://learn.microsoft.com/en-us/windows-hardware/customize/desktop/unattend/",
                    Risk: OptimizationRisk.Low,
                    ElevationRequired: ElevationRequirement.StandardUser,
                    IsReversible: true,
                    MeasurementHint: "Configuration change; check GPU Video Encode utilization during 3D workloads."),
                QualificationCheck: _ => (true, "Applies to current user profile on Windows 10 and Windows 11."),
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"Software\Microsoft\Windows\CurrentVersion\GameDVR",
                        "AppCaptureEnabled",
                        0,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 0),
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"System\GameConfigStore",
                        "GameDVR_Enabled",
                        0,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 0)
                ]),

            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-delivery-opt-lan-only",
                    Title: "Restrict Windows Update Peer-to-Peer Uploads to Local Network Only",
                    Category: OptimizationCategory.PowerAndBattery,
                    Summary: "Sets Delivery Optimization DownloadMode to LAN-only (1) so your PC does not upload update chunks to internet peers while keeping Windows Update fully active.",
                    WhyItHelps: "Prevents surprise background upstream bandwidth usage and Wi-Fi radio activity on laptops and metered connections without impairing Windows Update.",
                    ExpectedBenefit: "Eliminates background internet peer upload traffic while preserving fast LAN caching and normal Microsoft update delivery.",
                    RisksAndSideEffects: "Windows Update continues downloading normally from Microsoft servers and local network devices.",
                    SupportedWindowsVersions: "Windows 10 and Windows 11",
                    HardwareRequirements: "Any Windows PC or laptop.",
                    DocumentationUrl: "https://learn.microsoft.com/en-us/windows/deployment/update/waas-delivery-optimization-reference",
                    Risk: OptimizationRisk.Low,
                    ElevationRequired: ElevationRequirement.Administrator,
                    IsReversible: true,
                    MeasurementHint: "Configuration change; reduces background Delivery Optimization upload activity."),
                QualificationCheck: _ => (true, "Safe machine-wide Delivery Optimization bandwidth hygiene."),
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.LocalMachine,
                        @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization",
                        "DODownloadMode",
                        1,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 1)
                ]),

            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-explorer-transparency-off",
                    Title: "Reduce Desktop Compositor Transparency Effects (Battery & iGPU Saver)",
                    Category: OptimizationCategory.DisplayAndGpu,
                    Summary: "Turns off Windows acrylic/Mica window transparency effects to lower DWM GPU compositor work on integrated graphics and older laptops.",
                    WhyItHelps: "Desktop Window Manager (DWM) skips multi-pass backdrop blur compositing on every window move and redraw.",
                    ExpectedBenefit: "Smoother window responsiveness on integrated GPUs and modest power reduction on battery.",
                    RisksAndSideEffects: "Windows surfaces appear solid instead of translucent. Purely visual and immediately reversible.",
                    SupportedWindowsVersions: "Windows 10 and Windows 11",
                    HardwareRequirements: "Most helpful on laptops with integrated graphics or High-DPI displays.",
                    DocumentationUrl: "https://learn.microsoft.com/en-us/windows/apps/design/style/mica",
                    Risk: OptimizationRisk.Low,
                    ElevationRequired: ElevationRequirement.StandardUser,
                    IsReversible: true,
                    MeasurementHint: "Visual/compositor configuration change; monitor DWM GPU usage during window drag."),
                QualificationCheck: _ => (true, "Supported on Windows 10 and Windows 11."),
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                        "EnableTransparency",
                        0,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 0)
                ]),

            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-game-mode-enable",
                    Title: "Ensure Windows Game Mode Scheduling Is Enabled",
                    Category: OptimizationCategory.DisplayAndGpu,
                    Summary: "Enables Microsoft's built-in Game Mode so Windows pauses background driver update restarts and prioritizes active full-screen workloads.",
                    WhyItHelps: "Prevents background Windows maintenance tasks from interrupting foreground demanding sessions without disabling Windows Update permanently.",
                    ExpectedBenefit: "Fewer background interruptions during heavy workloads; does not artificially boost frame rates.",
                    RisksAndSideEffects: "Minimal. Built-in Microsoft feature enabled by default on most Windows 11 installs.",
                    SupportedWindowsVersions: "Windows 10 and Windows 11",
                    HardwareRequirements: "Any Windows PC or laptop.",
                    DocumentationUrl: "https://support.microsoft.com/en-us/windows/use-game-mode-while-gaming-on-your-windows-device-393215f7-7087-1d5f-6102-d3e6f6315826",
                    Risk: OptimizationRisk.Low,
                    ElevationRequired: ElevationRequirement.StandardUser,
                    IsReversible: true,
                    MeasurementHint: "Configuration change; improves foreground scheduling consistency."),
                QualificationCheck: _ => (true, "Supported on Windows 10 and Windows 11."),
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.CurrentUser,
                        @"Software\Microsoft\GameBar",
                        "AutoGameModeEnabled",
                        1,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 1)
                ]),

            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-hags-enable",
                    Title: "Enable Hardware-Accelerated GPU Scheduling (HAGS)",
                    Category: OptimizationCategory.DisplayAndGpu,
                    Summary: "Allows supported WDDM 2.7+ GPUs to manage their own video memory scheduling queue directly.",
                    WhyItHelps: "Required for modern GPU features like DLSS Frame Generation and reduces CPU scheduling overhead on compatible discrete GPUs.",
                    ExpectedBenefit: "Enables modern GPU scheduling features on supported discrete GPUs. Requires reboot; impact varies by workload.",
                    RisksAndSideEffects: "Requires a system restart. Some video capture tools (OBS) or older drivers may behave differently; fully reversible if issues occur.",
                    SupportedWindowsVersions: "Windows 10 (2004 / Build 19041+) and Windows 11",
                    HardwareRequirements: "Dedicated/modern WDDM 2.7+ GPU (NVIDIA GTX 1000+ / RTX, AMD RX 5000+, Intel Arc).",
                    DocumentationUrl: "https://devblogs.microsoft.com/directx/hardware-accelerated-gpu-scheduling/",
                    Risk: OptimizationRisk.Medium,
                    ElevationRequired: ElevationRequirement.Administrator,
                    IsReversible: true,
                    MeasurementHint: "Requires reboot. Compare responsiveness in your real applications rather than assuming universal FPS gains."),
                QualificationCheck: hp =>
                {
                    if (hp.OperatingSystem.BuildNumber < 19041)
                    {
                        return (false, "Requires Windows 10 Build 19041 (2004) or Windows 11.");
                    }

                    bool hasDiscrete = hp.Gpus.Any(g => !g.IsLikelyIntegrated);
                    return hasDiscrete
                        ? (true, "Discrete GPU detected on compatible Windows build.")
                        : (false, "Only integrated display adapter detected; HAGS is primarily beneficial on modern discrete GPUs.");
                },
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.LocalMachine,
                        @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers",
                        "HwSchMode",
                        2,
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && v == 2)
                ]),

            new OptimizationBlueprint(
                new OptimizationDefinition(
                    Id: "opt-ntfs-last-access-disable",
                    Title: "Disable NTFS Last-Access Timestamp Writes on User Volumes",
                    Category: OptimizationCategory.Storage,
                    Summary: "Reduces unnecessary metadata write operations on SSDs/NVMe drives whenever files are merely read (Windows managed setting).",
                    WhyItHelps: "Avoids write amplification on SSDs during heavy directory scans or builds.",
                    ExpectedBenefit: "Reduces redundant metadata writes on SSDs; Windows 10/11 often enables system-managed mode automatically.",
                    RisksAndSideEffects: "Rare backup/archiving tools that rely strictly on file LastAccessTime timestamps may see stale access dates. Fully reversible.",
                    SupportedWindowsVersions: "Windows 10 and Windows 11",
                    HardwareRequirements: "Recommended only when an SSD or NVMe drive is detected.",
                    DocumentationUrl: "https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior",
                    Risk: OptimizationRisk.Medium,
                    ElevationRequired: ElevationRequirement.Administrator,
                    IsReversible: true,
                    MeasurementHint: "Configuration change verified after reboot; reduces SSD metadata wear over time."),
                QualificationCheck: hp =>
                {
                    bool hasSsd = hp.StorageDevices.Any(d =>
                        d.MediaType.Equals("SSD", StringComparison.OrdinalIgnoreCase) ||
                        d.BusType.Equals("NVMe", StringComparison.OrdinalIgnoreCase));
                    return hasSsd
                        ? (true, "SSD / NVMe storage detected.")
                        : (false, "No SSD/NVMe drive confirmed in hardware profile.");
                },
                RegistryChanges:
                [
                    new RegistrySpec(
                        RegistryHive.LocalMachine,
                        @"SYSTEM\CurrentControlSet\Control\FileSystem",
                        "NtfsDisableLastAccessUpdate",
                        unchecked((int)0x80000001), // System Managed, Disabled
                        RegistryValueKind.DWord,
                        r => r.Exists && r.Value is int v && (v == 1 || v == unchecked((int)0x80000001)))
                ])
        ];
    }

    private static string FormatHive(RegistryHive hive) => hive switch
    {
        RegistryHive.CurrentUser => "HKCU",
        RegistryHive.LocalMachine => "HKLM",
        _ => hive.ToString()
    };
}
