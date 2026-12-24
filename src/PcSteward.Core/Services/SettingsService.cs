using System.Text.Json;
using PcSteward.Core.Models;

namespace PcSteward.Core.Services;

public interface ISettingsService
{
    string SettingsFilePath { get; }
    AppSettingsModel Load();
    void Save(AppSettingsModel settings);
    Task<string> ExportRedactedDiagnosticReportAsync(
        HardwareProfile hardwareProfile,
        PowerBatterySnapshot powerSnapshot,
        IReadOnlyList<TransactionJournalEntry> journal,
        string outputPath,
        CancellationToken cancellationToken = default);
}

public sealed class JsonSettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string SettingsFilePath { get; }

    public JsonSettingsService(string? settingsFilePath = null)
    {
        SettingsFilePath = settingsFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PcSteward",
            "settings.json");
    }

    public AppSettingsModel Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                AppSettingsModel? loaded = JsonSerializer.Deserialize<AppSettingsModel>(json, JsonOptions);
                if (loaded is not null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
        }

        return new AppSettingsModel();
    }

    public void Save(AppSettingsModel settings)
    {
        string? dir = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string temp = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";
        byte[] payload = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, JsonOptions));
        using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            fs.Write(payload, 0, payload.Length);
            fs.Flush(flushToDisk: true);
        }
        File.Move(temp, SettingsFilePath, overwrite: true);
    }

    public async Task<string> ExportRedactedDiagnosticReportAsync(
        HardwareProfile hardwareProfile,
        PowerBatterySnapshot powerSnapshot,
        IReadOnlyList<TransactionJournalEntry> journal,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        var report = new
        {
            generatedAtUtc = DateTimeOffset.UtcNow,
            application = "PC Steward 1.0.0",
            privacyNotice = "Local redacted report. Contains no hardware serial numbers, SMBIOS UUIDs, MAC addresses, or personal file lists.",
            hardwareProfile,
            powerSummary = new
            {
                powerSnapshot.IsLaptop,
                powerSnapshot.IsModernStandbyLikely,
                activePowerPlan = powerSnapshot.ActivePowerPlan?.Name,
                powerSnapshot.Battery,
                powerSnapshot.Thermal,
                powerSnapshot.Recommendations
            },
            journalEntryCount = journal.Count,
            activeAppliedChanges = journal.Count(j => j.Status == TransactionStatus.Applied)
        };

        string json = JsonSerializer.Serialize(report, JsonOptions);
        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await File.WriteAllTextAsync(outputPath, json, cancellationToken).ConfigureAwait(false);
        return outputPath;
    }
}
