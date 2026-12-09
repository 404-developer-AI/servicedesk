using System.Collections.Concurrent;
using Servicedesk.Infrastructure.Preferences;

namespace Servicedesk.Api.Tests.TestInfrastructure;

/// In-memory IUserPreferenceStore for endpoint tests. A test class keeps one
/// static instance for its derived host (built once per fixture) and clears
/// it in its constructor — never share an instance across test classes, they
/// run in parallel.
public sealed class MemoryPreferenceStore : IUserPreferenceStore
{
    public ConcurrentDictionary<(Guid UserId, string Key), string> Values { get; } = new();

    public Task<string?> GetAsync(Guid userId, string key, CancellationToken ct) =>
        Task.FromResult(Values.TryGetValue((userId, key), out var v) ? v : null);

    public Task<IReadOnlyDictionary<string, string>> GetManyAsync(Guid userId, IReadOnlyCollection<string> keys, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(Values
            .Where(e => e.Key.UserId == userId && keys.Contains(e.Key.Key))
            .ToDictionary(e => e.Key.Key, e => e.Value));

    public Task<IReadOnlyDictionary<string, string>> GetByPrefixAsync(Guid userId, string prefix, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(Values
            .Where(e => e.Key.UserId == userId && e.Key.Key.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(e => e.Key.Key, e => e.Value));

    public Task SetAsync(Guid userId, string key, string value, CancellationToken ct)
    {
        Values[(userId, key)] = value;
        return Task.CompletedTask;
    }

    public Task SetManyAsync(Guid userId, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        foreach (var (k, v) in values) Values[(userId, k)] = v;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid userId, string key, CancellationToken ct)
    {
        Values.TryRemove((userId, key), out _);
        return Task.CompletedTask;
    }
}
