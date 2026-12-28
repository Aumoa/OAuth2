using System.Text.Json;
using OAuth2.Services;
using StackExchange.Redis;

namespace OAuth2.Mcp;

public sealed class McpSecretRequests
{
    private readonly RedisConnection m_Redis;

    internal McpSecretRequests(RedisConnection redis) => m_Redis = redis;
    public const string BrowserPath = "/mcp-secret-requests";
    public static TimeSpan Lifetime { get; } = TimeSpan.FromMinutes(10);

    public sealed record Target(string ClientId, string? OrganizationId);

    public async Task<Guid> CreateAsync(string accountId, Target target, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await m_Redis.GetDatabase().StringSetAsync(Key(accountId, id), JsonSerializer.Serialize(target), Lifetime)
            .WaitAsync(cancellationToken);
        return id;
    }

    public async Task<Target?> ReadAsync(string accountId, Guid id, bool consume, CancellationToken cancellationToken)
    {
        var db = m_Redis.GetDatabase();
        var key = Key(accountId, id);
        var value = await (consume ? db.StringGetDeleteAsync(key) : db.StringGetAsync(key))
            .WaitAsync(cancellationToken);
        return value.IsNull ? null : JsonSerializer.Deserialize<Target>(value.ToString());
    }

    private static RedisKey Key(string accountId, Guid id) => $"oauth2:mcp-secret-request:{accountId}:{id:N}";
}
