using System.Collections.Concurrent;
using PcSteward.Core.Models;

namespace PcSteward.Core.Security;

public interface INetworkAuditLog
{
    IReadOnlyList<NetworkAuditEntry> GetEntries();
    void Record(string destinationHost, string purpose, bool userInitiated, string outcome);
    void Clear();
}

/// <summary>
/// Records every disclosed external network request made by PC Steward.
/// Under default settings, zero network requests occur automatically.
/// </summary>
public sealed class NetworkAuditLog : INetworkAuditLog
{
    private readonly ConcurrentQueue<NetworkAuditEntry> _entries = new();

    public IReadOnlyList<NetworkAuditEntry> GetEntries() => _entries.ToArray();

    public void Record(string destinationHost, string purpose, bool userInitiated, string outcome)
    {
        _entries.Enqueue(new NetworkAuditEntry(
            DateTimeOffset.UtcNow,
            destinationHost,
            purpose,
            userInitiated,
            outcome));
    }

    public void Clear()
    {
        while (_entries.TryDequeue(out _))
        {
        }
    }
}
