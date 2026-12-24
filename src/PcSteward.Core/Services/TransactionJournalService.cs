using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PcSteward.Core.Models;

namespace PcSteward.Core.Services;

public interface ITransactionJournalService
{
    string JournalFilePath { get; }
    Task<IReadOnlyList<TransactionJournalEntry>> GetEntriesAsync(CancellationToken cancellationToken = default);
    Task<TransactionJournalEntry> AppendAsync(TransactionJournalEntry entry, CancellationToken cancellationToken = default);
    Task<TransactionJournalEntry> UpdateStatusAsync(
        string transactionId,
        TransactionStatus newStatus,
        DateTimeOffset? rolledBackAtUtc = null,
        CancellationToken cancellationToken = default);
    bool VerifyEntryIntegrity(TransactionJournalEntry entry);
}

/// <summary>
/// Atomic, local JSON transaction journal persisting exact pre-change snapshots across reboots.
/// </summary>
public sealed class JsonTransactionJournalService : ITransactionJournalService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public string JournalFilePath { get; }

    public JsonTransactionJournalService(string? journalFilePath = null)
    {
        JournalFilePath = journalFilePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PcSteward",
            "journal.json");
    }

    public async Task<IReadOnlyList<TransactionJournalEntry>> GetEntriesAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<TransactionJournalEntry> list = await ReadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            return list.OrderByDescending(e => e.TimestampUtc).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TransactionJournalEntry> AppendAsync(
        TransactionJournalEntry entry,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<TransactionJournalEntry> entries = await ReadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            TransactionJournalEntry signed = WithIntegrityHash(entry);
            entries.Add(signed);
            await WriteAtomicUnsafeAsync(entries, cancellationToken).ConfigureAwait(false);
            return signed;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TransactionJournalEntry> UpdateStatusAsync(
        string transactionId,
        TransactionStatus newStatus,
        DateTimeOffset? rolledBackAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<TransactionJournalEntry> entries = await ReadUnsafeAsync(cancellationToken).ConfigureAwait(false);
            int idx = entries.FindIndex(e => e.TransactionId.Equals(transactionId, StringComparison.Ordinal));
            if (idx < 0)
            {
                throw new KeyNotFoundException($"Transaction '{transactionId}' was not found in the journal.");
            }

            TransactionJournalEntry updated = WithIntegrityHash(entries[idx] with
            {
                Status = newStatus,
                RolledBackAtUtc = rolledBackAtUtc ?? entries[idx].RolledBackAtUtc
            });

            entries[idx] = updated;
            await WriteAtomicUnsafeAsync(entries, cancellationToken).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool VerifyEntryIntegrity(TransactionJournalEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.IntegritySha256))
        {
            return false;
        }

        string expected = ComputeHash(entry);
        byte[] expectedBytes = Encoding.ASCII.GetBytes(expected.ToUpperInvariant());
        byte[] actualBytes = Encoding.ASCII.GetBytes(entry.IntegritySha256.Trim().ToUpperInvariant());
        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static TransactionJournalEntry WithIntegrityHash(TransactionJournalEntry entry)
    {
        string hash = ComputeHash(entry);
        return entry with { IntegritySha256 = hash };
    }

    private static string ComputeHash(TransactionJournalEntry entry)
    {
        TransactionJournalEntry normalized = entry with { IntegritySha256 = string.Empty };
        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexString(bytes);
    }

    private async Task<List<TransactionJournalEntry>> ReadUnsafeAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(JournalFilePath))
        {
            try
            {
                string json = await File.ReadAllTextAsync(JournalFilePath, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    return JsonSerializer.Deserialize<List<TransactionJournalEntry>>(json, JsonOptions) ?? [];
                }
            }
            catch (JsonException)
            {
                // Primary journal corrupted (e.g., sudden power loss); fall back to last-known-good .bak
            }
        }

        string backupPath = JournalFilePath + ".bak";
        if (File.Exists(backupPath))
        {
            try
            {
                string backupJson = await File.ReadAllTextAsync(backupPath, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(backupJson))
                {
                    return JsonSerializer.Deserialize<List<TransactionJournalEntry>>(backupJson, JsonOptions) ?? [];
                }
            }
            catch (JsonException)
            {
            }
        }

        return [];
    }

    private async Task WriteAtomicUnsafeAsync(List<TransactionJournalEntry> entries, CancellationToken cancellationToken)
    {
        string? dir = Path.GetDirectoryName(JournalFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = $"{JournalFilePath}.{Guid.NewGuid():N}.tmp";
        string backupPath = JournalFilePath + ".bak";
        string json = JsonSerializer.Serialize(entries, JsonOptions);
        byte[] payload = Encoding.UTF8.GetBytes(json);

        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await fs.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
                await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }

            if (File.Exists(JournalFilePath))
            {
                File.Replace(tempPath, JournalFilePath, backupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, JournalFilePath, overwrite: true);
            }
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
            }

            throw;
        }
    }
}
