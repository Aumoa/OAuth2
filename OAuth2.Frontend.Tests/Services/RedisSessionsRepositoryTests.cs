using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using OAuth2.Controllers;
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
    public async Task ConcurrentSignIns_RejectLoserWithoutSplittingRememberedAccounts()
    {
        var first = await CreateAsync("alice", "alice-token");
        async Task<CreatedSession?> AttemptAsync(string id)
        {
            try
            {
                return await m_Sessions.CreateAsync(Grant(id, id + "-token"), InternalOidcAuthorization.Scope, first.Id);
            }
            catch (SessionChangedException)
            {
                return null;
            }
        }
        var results = await Task.WhenAll(AttemptAsync("bob"), AttemptAsync("carol"));
        var winner = Assert.Single(results, result => result.HasValue)!.Value;
        Assert.Single(results, result => !result.HasValue);
        m_SessionIds.Add(winner.Id);

        Assert.Null(await m_Sessions.GetAsync(first.Id));
        Assert.NotNull(await m_Sessions.GetAsync(winner.Id));
        var accounts = await m_Sessions.GetRememberedAccountsAsync(winner.Id);
        Assert.Single(accounts, account => account.Id == "alice");
        Assert.Equal(2, accounts.Count);
        await Assert.ThrowsAsync<SessionChangedException>(() =>
            m_Sessions.CreateAsync(Grant("dave", "dave-token"), InternalOidcAuthorization.Scope, first.Id).AsTask());
        // The retained marker must never expose the new ID or old credentials.
        Assert.Equal("retired", (string?)await m_Connection.GetDatabase().StringGetAsync(Key(first.Id)));
    }

    [RedisFact]
    public async Task MissingSession_StartsFreshWithServerGeneratedId()
    {
        var unknownId = Pkce.CreateCodeVerifier();
        var created = await CreateAsync("alice", "alice-token", unknownId);
        Assert.NotEqual(unknownId, created.Id);
        Assert.NotNull(await m_Sessions.GetAsync(created.Id));
        Assert.Single(await m_Sessions.GetRememberedAccountsAsync(created.Id));
    }

    [RedisFact]
    public async Task BrowserSignIn_ReplacesCookieAndAllowsRestartWithoutInvalidatingWinner()
    {
        var first = await CreateAsync("alice", "alice-token");
        var backend = System.Reflection.DispatchProxy.Create<IBackendClient, SessionConflictTests.StubProxy>();
        ((SessionConflictTests.StubProxy)(object)backend).Handler = (method, args) =>
            throw new InvalidOperationException("No token revocation is expected when adding another account.");
        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = $"__Host-oauth2_session={first.Id}";
        var options = OptionsFactory.Create(new SessionOptions());
        var signIn = new BrowserSessionSignIn(m_Sessions, backend, options, NullLogger<BrowserSessionSignIn>.Instance);

        Assert.True(await signIn.SignInAsync(context, Grant("bob", "bob-token"), default));
        var cookie = Assert.Single(context.Response.Headers.SetCookie)!;
        var winnerId = cookie.Split(';')[0].Split('=', 2)[1];
        m_SessionIds.Add(winnerId);
        Assert.NotEqual(first.Id, winnerId);
        Assert.Null(await m_Sessions.GetAsync(first.Id));
        Assert.Equal(2, (await m_Sessions.GetRememberedAccountsAsync(winnerId)).Count);

        // A user who never received the winning response can explicitly clear
        // the retired cookie; this must not revoke the winning browser session.
        var restart = new DefaultHttpContext();
        restart.Request.Headers.Cookie = $"__Host-oauth2_session={first.Id}";
        restart.Request.Headers["X-OAuth2-Action"] = "1";
        var controller = new SessionsController(m_Sessions, backend, options, NullLogger<SessionsController>.Instance)
        {
            ControllerContext = new() { HttpContext = restart }
        };
        Assert.IsType<NoContentResult>(await controller.DeleteAsync(default));
        Assert.Contains(restart.Response.Headers.SetCookie, value => value!.StartsWith("__Host-oauth2_session=;", StringComparison.Ordinal));
        Assert.NotNull(await m_Sessions.GetAsync(winnerId));
        Assert.NotNull(await m_Sessions.GetAsync((await CreateAsync("alice", "fresh-token")).Id));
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
