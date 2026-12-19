using System.Collections.Concurrent;

namespace IntuiMetra.Server.Refresh;

/// <summary>
/// A data version per Custom View, raised when an agent changes data the view reads (M36).
/// The version is part of DevExpress's data source cache key, so after a change every viewer
/// asks for a new key: the first request queries the database, the rest read that one result,
/// and nobody else's cache is reset (reloadData() would reset it for everyone).
/// </summary>
public sealed class DataVersions
{
    private readonly ConcurrentDictionary<string, long> _versions = new(StringComparer.OrdinalIgnoreCase);

    public long Get(string code) => _versions.TryGetValue(code, out var v) ? v : 0;

    public void Bump(string code) => _versions.AddOrUpdate(code, 1, (_, v) => v + 1);
}
