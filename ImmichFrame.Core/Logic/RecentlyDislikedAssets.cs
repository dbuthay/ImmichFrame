using System.Collections.Concurrent;

namespace ImmichFrame.Core.Logic;

/// <summary>
/// The assets disliked on this frame server since it started. The review album is excluded from the
/// library search, but some pools cache their assets (memories for a whole day, the search counts for
/// the refresh interval), so every asset handed out is also checked against this set.
/// </summary>
/// <remarks>A singleton: it outlives the account logic, which is rebuilt when the accounts change.</remarks>
public class RecentlyDislikedAssets
{
    private readonly ConcurrentDictionary<Guid, byte> _ids = new();

    public void Add(Guid assetId) => _ids[assetId] = 0;

    public void Remove(Guid assetId) => _ids.TryRemove(assetId, out _);

    public bool Contains(Guid assetId) => _ids.ContainsKey(assetId);
}
