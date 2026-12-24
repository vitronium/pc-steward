using System.Diagnostics;
using System.Management;
using System.Text.RegularExpressions;
using PcSteward.Core.Models;
using PcSteward.Core.Security;

namespace PcSteward.Core.Services;

public interface IPowerBatteryService
{
    Task<PowerBatterySnapshot> InspectPowerAndBatteryAsync(
        HardwareProfile hardwareProfile,
        CancellationToken cancellationToken = default);

    Task<OptimizationApplyResult> SwitchPowerPlanAsync(
        PowerPlanInfo targetPlan,
        bool userConfirmed,
        CancellationToken cancellationToken = default);

    Task<RollbackResult> RollbackPowerPlanAsync(
        TransactionJournalEntry journalEntry,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Manages Windows power plans, laptop battery health diagnostics, and safe standard-API
/// thermal/throttling inspection without installing Ring-0 kernel drivers.
/// </summary>
public sealed class WindowsPowerBatteryService : IPowerBatteryService
{
    // Locale-independent and CRLF-safe matcher for powercfg /list entries
    private static readonly Regex PowerPlanLineRegex = new(
        @"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\(([^)]+)\)\s*(\*)?",
        RegexOptions.Compiled);

    private readonly ISystemCommandRunner _commandRunner;
    private readonly ITransactionJournalService _journal;
    private readonly IElevationService _elevation;

    public WindowsPowerBatteryService(
        ISystemCommandRunner commandRunner,
        ITransactionJournalService journal,
        IElevationService elevation)
    {
        _commandRunner = commandRunner;
        _journal = journal;
        _elevation = elevation;
    }

    public async Task<PowerBatterySnapshot> InspectPowerAndBatteryAsync(
        HardwareProfile hardwareProfile,
        CancellationToken cancellationToken = default)
    {
        bool isLaptop = hardwareProfile.FormFactor is DeviceFormFactor.Laptop or DeviceFormFactor.Tablet ||
                        hardwareProfile.Battery.IsPresent;

        CommandExecutionResult listRes = await _commandRunner.RunAsync(
            "powercfg.exe",
            ["/list"],
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);

        IReadOnlyList<PowerPlanInfo> plans = ParsePowerPlans(listRes.StandardOutput, isLaptop);
        PowerPlanInfo? activePlan = plans.FirstOrDefault(p => p.IsActive);

        bool modernStandby = false;
        try
        {
            CommandExecutionResult sleepRes = await _commandRunner.RunAsync(
                "powercfg.exe",
                ["/a"],
                TimeSpan.FromSeconds(10),
                cancellationToken).ConfigureAwait(false);
            modernStandby = sleepRes.StandardOutput.Contains("Standby (S0 Low Power Idle)", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
        }

        ThermalDiagnostic thermal = await Task.Run(ReadStandardThermalDiagnostic, cancellationToken).ConfigureAwait(false);
        BatteryInfo freshBattery = await Task.Run(WindowsHardwareScannerService.ReadBatteryInfo, cancellationToken).ConfigureAwait(false);

        var recommendations = new List<string>();
        if (isLaptop && activePlan is not null)
        {
            if (activePlan.Name.Contains("High performance", StringComparison.OrdinalIgnoreCase) ||
                activePlan.Name.Contains("Ultimate Performance", StringComparison.OrdinalIgnoreCase))
            {
                recommendations.Add("Laptop is running a High/Ultimate Performance power plan, which raises minimum processor frequency, heat, fan noise, and battery drain. Consider switching to Balanced.");
            }
            else if (activePlan.Name.Contains("Power saver", StringComparison.OrdinalIgnoreCase) && freshBattery.IsOnAcPower)
            {
                recommendations.Add("Power saver is active while plugged into AC power, which caps CPU clock speeds unnecessarily.");
            }
        }
        else if (!isLaptop && activePlan is not null &&
                 activePlan.Name.Contains("Power saver", StringComparison.OrdinalIgnoreCase))
        {
            recommendations.Add("Desktop is using the Power saver plan, which restricts processor boost clocks and can cause noticeable sluggishness.");
        }

        if (modernStandby && plans.Count <= 1)
        {
            recommendations.Add("This device uses Windows Modern Standby (S0ix), where Windows exposes the Balanced plan and adjusts efficiency via Settings -> Power & battery -> Power mode.");
        }

        if (thermal.IsThrottlingSuspected)
        {
            recommendations.Add("Processor frequency scaling appears significantly reduced relative to maximum rated speed. Check laptop ventilation, dust buildup, power adapter wattage, and active power mode.");
        }

        if (freshBattery.IsPresent && freshBattery.WearPercent is >= 25.0)
        {
            recommendations.Add($"Battery wear is {freshBattery.WearPercent:F1}%. Use your OEM charge-threshold feature (e.g., 80% cap when plugged in) if supported by your laptop.");
        }

        if (recommendations.Count == 0)
        {
            recommendations.Add("Power plan and thermal state look reasonable for this machine.");
        }

        return new PowerBatterySnapshot(
            isLaptop,
            freshBattery,
            activePlan,
            plans,
            modernStandby,
            thermal,
            recommendations);
    }

    public async Task<OptimizationApplyResult> SwitchPowerPlanAsync(
        PowerPlanInfo targetPlan,
        bool userConfirmed,
        CancellationToken cancellationToken = default)
    {
        if (!userConfirmed)
        {
            return new OptimizationApplyResult(false, false, "Explicit user confirmation is required before switching the Windows power plan.", null);
        }

        if (!SecurityPolicyGuard.IsSafePowerSchemeGuid(targetPlan.Guid))
        {
            return new OptimizationApplyResult(false, false, $"Invalid power plan GUID '{targetPlan.Guid}'.", null);
        }

        string canonicalTargetGuid = Guid.ParseExact(targetPlan.Guid, "D").ToString("D");

        CommandExecutionResult listRes = await _commandRunner.RunAsync("powercfg.exe", ["/list"], TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
        if (listRes.ExitCode != 0)
        {
            return new OptimizationApplyResult(
                false,
                false,
                $"Unable to snapshot current power plan before switching (powercfg /list exited with {listRes.ExitCode}). No changes were made.",
                null);
        }

        IReadOnlyList<PowerPlanInfo> currentPlans = ParsePowerPlans(listRes.StandardOutput, isLaptop: false);
        PowerPlanInfo? previous = currentPlans.FirstOrDefault(p => p.IsActive);
        if (previous is null || !SecurityPolicyGuard.IsSafePowerSchemeGuid(previous.Guid))
        {
            return new OptimizationApplyResult(
                false,
                false,
                "Unable to identify the currently active Windows power plan GUID for rollback safety. No changes were made.",
                null);
        }

        string canonicalPreviousGuid = Guid.ParseExact(previous.Guid, "D").ToString("D");

        CommandExecutionResult setRes = await _commandRunner.RunAsync(
            "powercfg.exe",
            ["/setactive", canonicalTargetGuid],
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);

        if (setRes.ExitCode != 0)
        {
            return new OptimizationApplyResult(
                false,
                RequiresElevation: !_elevation.IsElevated,
                $"powercfg /setactive failed (exit code {setRes.ExitCode}): {setRes.StandardError.Trim()} {setRes.StandardOutput.Trim()}",
                null);
        }

        var snapshot = new PowerPlanSnapshot(
            canonicalPreviousGuid,
            previous.Name,
            canonicalTargetGuid,
            targetPlan.Name);

        TransactionJournalEntry journalEntry;
        try
        {
            journalEntry = await _journal.AppendAsync(new TransactionJournalEntry(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                $"power-plan:{canonicalTargetGuid}",
                $"Switch power plan to {targetPlan.Name}",
                OptimizationCategory.PowerAndBattery,
                TransactionActionType.PowerPlanSwitch,
                TransactionStatus.Applied,
                IsReversible: true,
                ElevationUsed: _elevation.IsElevated,
                Description: $"Switched active Windows power plan from '{snapshot.OriginalSchemeName}' to '{snapshot.NewSchemeName}'.",
                RegistrySnapshots: [],
                StartupSnapshots: [],
                PowerPlanSnapshot: snapshot,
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
            // Restore previous power plan if journal persistence failed so no unjournaled mutation remains
            try
            {
                await _commandRunner.RunAsync(
                    "powercfg.exe",
                    ["/setactive", canonicalPreviousGuid],
                    TimeSpan.FromSeconds(15),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
            }

            throw;
        }

        return new OptimizationApplyResult(
            true,
            false,
            $"Active Windows power plan switched to '{targetPlan.Name}'. Previous plan saved in Optimization History.",
            journalEntry);
    }

    public async Task<RollbackResult> RollbackPowerPlanAsync(
        TransactionJournalEntry journalEntry,
        CancellationToken cancellationToken = default)
    {
        if (!_journal.VerifyEntryIntegrity(journalEntry))
        {
            return new RollbackResult(
                false,
                false,
                "Rollback refused: power plan journal entry integrity hash check failed (file may have been modified externally).",
                journalEntry);
        }

        if (journalEntry.Status == TransactionStatus.RolledBack)
        {
            return new RollbackResult(true, false, $"Power plan change '{journalEntry.Title}' was already rolled back.", journalEntry);
        }

        if (journalEntry.PowerPlanSnapshot is null ||
            !SecurityPolicyGuard.IsSafePowerSchemeGuid(journalEntry.PowerPlanSnapshot.OriginalSchemeGuid))
        {
            return new RollbackResult(false, false, "Original power plan GUID was not recorded in this journal entry.", journalEntry);
        }

        string canonicalOriginalGuid = Guid.ParseExact(journalEntry.PowerPlanSnapshot.OriginalSchemeGuid, "D").ToString("D");

        CommandExecutionResult setRes = await _commandRunner.RunAsync(
            "powercfg.exe",
            ["/setactive", canonicalOriginalGuid],
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);

        if (setRes.ExitCode != 0)
        {
            return new RollbackResult(
                false,
                RequiresElevation: !_elevation.IsElevated,
                $"Could not restore power plan '{journalEntry.PowerPlanSnapshot.OriginalSchemeName}' (exit code {setRes.ExitCode}).",
                null);
        }

        TransactionJournalEntry updated = await _journal.UpdateStatusAsync(
            journalEntry.TransactionId,
            TransactionStatus.RolledBack,
            DateTimeOffset.UtcNow,
            cancellationToken).ConfigureAwait(false);

        return new RollbackResult(
            true,
            false,
            $"Restored previous Windows power plan '{journalEntry.PowerPlanSnapshot.OriginalSchemeName}'.",
            updated);
    }

    public static IReadOnlyList<PowerPlanInfo> ParsePowerPlans(string powercfgOutput, bool isLaptop)
    {
        var list = new List<PowerPlanInfo>();
        foreach (Match match in PowerPlanLineRegex.Matches(powercfgOutput))
        {
            string guid = match.Groups[1].Value.Trim();
            string name = match.Groups[2].Value.Trim();
            bool isActive = match.Groups[3].Value.Trim() == "*";

            bool recommendedLaptop = name.Contains("Balanced", StringComparison.OrdinalIgnoreCase);
            string desc;
            string caution;

            if (name.Contains("Balanced", StringComparison.OrdinalIgnoreCase))
            {
                desc = "Dynamically scales CPU frequency with demand. Microsoft's recommended default for both laptops and modern desktops.";
                caution = "None — safest default across AC and battery.";
            }
            else if (name.Contains("Power saver", StringComparison.OrdinalIgnoreCase))
            {
                desc = "Reduces processor speed and screen brightness to extend battery life.";
                caution = "Can noticeably reduce responsiveness when plugged into AC power.";
            }
            else if (name.Contains("High performance", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase))
            {
                desc = "Keeps processor clocks elevated for lower wake latency.";
                caution = isLaptop
                    ? "Not recommended on laptops: increases heat, fan noise, and battery drain without improving sustained multi-core thermals."
                    : "Higher idle power draw and heat; rarely outperforms Balanced on modern CPUs with hardware P-states.";
            }
            else
            {
                desc = "Custom or OEM-provided Windows power plan.";
                caution = "Review AC/DC settings before switching.";
            }

            list.Add(new PowerPlanInfo(guid, name, isActive, desc, recommendedLaptop, caution));
        }

        return list;
    }

    private static ThermalDiagnostic ReadStandardThermalDiagnostic()
    {
        double? maxFreqPct = null;
        double? perfPct = null;
        double? acpiTempC = null;

        try
        {
            using var maxFreqCounter = new PerformanceCounter("Processor Information", "% of Maximum Frequency", "_Total", readOnly: true);
            using var perfCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", readOnly: true);
            _ = maxFreqCounter.NextValue();
            _ = perfCounter.NextValue();
            Thread.Sleep(250);
            maxFreqPct = Math.Round(maxFreqCounter.NextValue(), 1);
            perfPct = Math.Round(perfCounter.NextValue(), 1);
        }
        catch
        {
            // Performance counters unavailable on some localized or restricted profiles
        }

        uint? throttleReasons = null;

        // 1. Standard-user safe WMI ThermalZoneInformation counter (works without UAC and without Ring-0 drivers!)
        try
        {
            using var tzSearcher = new ManagementObjectSearcher(
                "SELECT Name, HighPrecisionTemperature, Temperature, ThrottleReasons FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            foreach (ManagementObject obj in tzSearcher.Get())
            {
                double? celsius = null;
                if (obj["HighPrecisionTemperature"] is not null)
                {
                    double tenthsK = Convert.ToDouble(obj["HighPrecisionTemperature"], System.Globalization.CultureInfo.InvariantCulture);
                    if (tenthsK > 2731.5)
                    {
                        celsius = Math.Round((tenthsK / 10.0) - 273.15, 1);
                    }
                }
                else if (obj["Temperature"] is not null)
                {
                    double k = Convert.ToDouble(obj["Temperature"], System.Globalization.CultureInfo.InvariantCulture);
                    if (k > 273.15)
                    {
                        celsius = Math.Round(k - 273.15, 1);
                    }
                }

                if (celsius is > 5 and < 120)
                {
                    acpiTempC = acpiTempC is null ? celsius : Math.Max(acpiTempC.Value, celsius.Value);
                }

                if (obj["ThrottleReasons"] is not null)
                {
                    uint tr = Convert.ToUInt32(obj["ThrottleReasons"], System.Globalization.CultureInfo.InvariantCulture);
                    throttleReasons = (throttleReasons ?? 0) | tr;
                }
            }
        }
        catch
        {
        }

        // 2. Fallback to root\wmi MSAcpi_ThermalZoneTemperature when elevated
        if (acpiTempC is null)
        {
            try
            {
                var scope = new ManagementScope(@"\\.\root\wmi");
                scope.Connect();
                using var searcher = new ManagementObjectSearcher(
                    scope,
                    new ObjectQuery("SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"));
                foreach (ManagementObject obj in searcher.Get())
                {
                    if (obj["CurrentTemperature"] is not null)
                    {
                        double tenthsKelvin = Convert.ToDouble(obj["CurrentTemperature"], System.Globalization.CultureInfo.InvariantCulture);
                        double celsius = Math.Round((tenthsKelvin / 10.0) - 273.15, 1);
                        if (celsius is > 5 and < 120)
                        {
                            acpiTempC = acpiTempC is null ? celsius : Math.Max(acpiTempC.Value, celsius);
                        }
                    }
                }
            }
            catch
            {
                // MSAcpi_ThermalZoneTemperature requires elevation on many systems
            }
        }

        bool throttlingSuspected = (acpiTempC is >= 92.0) ||
                                   (throttleReasons is > 0) ||
                                   (maxFreqPct is > 0 and < 55.0);
        string source = acpiTempC is not null
            ? "Windows ACPI Thermal Zone Counters + Processor Performance Counters (standard user-mode, zero Ring-0 kernel drivers)"
            : "Windows Processor Performance Counters (standard user-mode API)";
        string limitation = acpiTempC is not null
            ? $"Firmware-exposed ACPI thermal zone telemetry active (ThrottleReasons bitmask: {throttleReasons ?? 0}). PC Steward never installs vulnerable Ring-0 kernel drivers."
            : "Direct per-core CPU diode temperatures are not exposed by firmware in user mode on this machine. PC Steward deliberately avoids installing vulnerable third-party Ring-0 kernel drivers to read MSR registers.";

        return new ThermalDiagnostic(maxFreqPct, perfPct, acpiTempC, throttlingSuspected, source, limitation);
    }
}
