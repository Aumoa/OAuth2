using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OptionsFactory = Microsoft.Extensions.Options.Options;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Options;
using OAuth2.Services;

namespace OAuth2.Frontend.Tests.Services;

public sealed class RedisSessionsRepositoryTests : IAsyncLifetime
{
    private readonly RedisConnection m_Connection = new(OptionsFactory.Create(new RedisOptions
    {
        ConnectionString = Environment.GetEnvironmentVariable("OAUTH2_TEST_REDIS") ?? "localhost:6379"
    }));
    private readonly List<string> m_SessionIds = [];
    private RedisSessionsRepository m_Sessions = null!;

    public async Task InitializeAsync()
    {
        await m_Connection.StartAsync(default);
        m_Sessions = new(m_Connection, OptionsFactory.Create(new SessionOptions()));
    }

    public async Task DisposeAsync()
    {
        foreach (var id in m_SessionIds)
        {
            await m_Connection.GetDatabase().KeyDeleteAsync(Key(id));
        }
        await m_Connection.DisposeAsync();
    }

    [RedisFact]
    public async Task Reauthentication_InvalidatesOldIdAndPreservesRememberedAccounts()
    {
        var first = await CreateAsync("alice", "alice-token");
        var second = await CreateAsync("bob", "bob-token", first.Id);
        var aliceKey = (await m_Sessions.GetRememberedAccountsAsync(second.Id))
            .Single(account => account.Id == "alice").AccountKey;
        var third = await CreateAsync("bob", "replacement-token", second.Id);

        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(second.Id, third.Id);
        foreach (var oldId in new[] { first.Id, second.Id })
        {
            Assert.Null(await m_Sessions.GetAsync(oldId));
            Assert.Empty(await m_Sessions.GetRememberedAccountsAsync(oldId));
            Assert.Null(await m_Sessions.GetRememberedAccountCredentialAsync(oldId, aliceKey));
            Assert.False(await m_Sessions.SignOutAsync(oldId));
            Assert.False(await m_Sessions.UpdateActiveAccountClaimAsync(oldId, "name",
                JsonSerializer.SerializeToElement("tampered")));
        }

        Assert.Equal("bob", (await m_Sessions.GetAsync(third.Id))!.Claims["preferred_username"].GetString());
        Assert.Equal(2, (await m_Sessions.GetRememberedAccountsAsync(third.Id)).Count);
        Assert.Equal("alice-token", (await m_Sessions.GetRememberedAccountCredentialAsync(third.Id, aliceKey))!.Token);
        Assert.Contains("bob-token", third.SupersededRememberedSessionTokens);
        var ttl = await m_Connection.GetDatabase().KeyTimeToLiveAsync(Key(third.Id));
        Assert.True(ttl > TimeSpan.Zero && ttl <= new SessionOptions().BrowserLifetime);
    }

    [RedisFact]
    public async Task ConcurrentSignIns_ConsumeOldSessionOnlyOnce()
    {
        var first = await CreateAsync("alice", "alice-token");
        var grants = await Task.WhenAll(
            m_Sessions.CreateAsync(Grant("bob", "bob-token"), InternalOidcAuthorization.Scope, first.Id).AsTask(),
            m_Sessions.CreateAsync(Grant("carol", "carol-token"), InternalOidcAuthorization.Scope, first.Id).AsTask());
        m_SessionIds.AddRange(grants.Select(grant => grant.Id));

        Assert.Null(await m_Sessions.GetAsync(first.Id));
        Assert.NotEqual(grants[0].Id, grants[1].Id);
        var accounts = new List<RememberedAccount>();
        foreach (var grant in grants)
        {
            Assert.NotNull(await m_Sessions.GetAsync(grant.Id));
            accounts.AddRange(await m_Sessions.GetRememberedAccountsAsync(grant.Id));
        }
        Assert.Single(accounts, account => account.Id == "alice");
        Assert.Equal(3, accounts.Count);
    }

    private async Task<CreatedSession> CreateAsync(string id, string token, string? current = null)
    {
        var created = await m_Sessions.CreateAsync(Grant(id, token), InternalOidcAuthorization.Scope, current);
        m_SessionIds.Add(created.Id);
        return created;
    }

    private static GrantedUserInfo Grant(string id, string token) => new()
    {
        Scope = InternalOidcAuthorization.Scope,
        Claims = new()
        {
            ["sub"] = JsonSerializer.SerializeToElement(id),
            ["preferred_username"] = JsonSerializer.SerializeToElement(id)
        },
        RememberedSession = new()
        {
            Token = token,
            AuthenticatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(14)
        }
    };

    private static string Key(string id) => "oauth2:frontend:session:"
        + Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(id)));
}
