using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySql.Data.MySqlClient;
using OAuth2.Controllers;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Options;
using OAuth2.Repositories;
using OAuth2.Services;
using OAuth2.SQL;

namespace OAuth2.Backend.Tests.Repositories;

public sealed class OfflineAccessTests
{
    private const string Callback = "https://rp.example.test/callback";
    private const string Password = "OfflineConsentExample42";
    private const string Verifier = "AnOfflineConsentTestOnlyVerifier00000000000000";
    private const string InitialScope = "openid profile offline_access";
    private const string ExpandedScope = "openid profile email offline_access";

    [OfflineAccessFact]
    public async Task OfflineConsentControlsIssuanceAndRevocationAcrossSessions()
    {
        var port = int.Parse(Environment.GetEnvironmentVariable("OAUTH2_TEST_MYSQL_PORT")!);
        var database = "oauth2_test_" + Guid.NewGuid().ToString("N");
        using var admin = new MySqlConnection($"Server=127.0.0.1;Port={port};User=root;Password=");
        await admin.OpenAsync();
        await admin.ExecuteAsync($"CREATE DATABASE `{database}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci");
        try
        {
            var mysql = Microsoft.Extensions.Options.Options.Create(new MySqlOptions
            {
                Server = "127.0.0.1", Port = port, Database = database, User = "root", Password = ""
            });
            await SeedAsync(mysql);
            var oidc = Microsoft.Extensions.Options.Options.Create(new OidcProviderOptions { Issuer = "https://provider.example.test" });
            await using var app = CreateApplication(mysql, oidc);
            await app.StartAsync();
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

            var ordinary = await SignInAsync(http, Request("app-a", "openid profile"));
            var remembered = Assert.IsType<RememberedSessionGrant>(ordinary.SessionGrant?.RememberedSession).Token;
            var onlineOnly = await IssueAsync(http, ordinary, "app-a");
            Assert.Null(onlineOnly.RefreshToken);

            var initial = Request("app-a", InitialScope);
            AssertConsentRequired(await SignInAsync(http, initial));
            AssertConsentRequired(await RememberedSignInAsync(http, initial, remembered));
            using var silentWithoutConsent = await http.PostAsJsonAsync("/api/v1/authorization-codes/remembered",
                new RememberedLoginForm { Token = remembered, Authorization = initial with { Prompt = "none" }, ConsentGranted = true });
            Assert.Equal(HttpStatusCode.Forbidden, silentWithoutConsent.StatusCode);
            Assert.Empty(await ListAsync(http, "alice"));

            var first = await IssueAsync(http, await SignInAsync(http, initial, consent: true, accountId: "Alice"), "app-a");
            var refresh = Assert.IsType<string>(first.RefreshToken);
            var rotated = await RotateAsync(http, refresh, "app-a");
            Assert.NotEqual(refresh, rotated.RefreshToken);
            Assert.Equal(InitialScope, rotated.Scope);
            Assert.Equal("app-a", Assert.Single(await ListAsync(http, "alice")).ClientId);

            Assert.NotNull((await IssueAsync(http, await SignInAsync(http, initial), "app-a")).RefreshToken);
            Assert.NotNull((await IssueAsync(http, await RememberedSignInAsync(http, initial, remembered), "app-a")).RefreshToken);
            Assert.NotNull((await IssueAsync(http, await RememberedSignInAsync(http, initial with { Prompt = "none" }, remembered), "app-a")).RefreshToken);
            AssertConsentRequired(await SignInAsync(http, initial, accountId: "bob"));
            AssertConsentRequired(await SignInAsync(http, Request("app-b", InitialScope)));

            var expanded = Request("app-a", ExpandedScope);
            AssertConsentRequired(await RememberedSignInAsync(http, expanded, remembered));
            var expandedTokens = await IssueAsync(http, await RememberedSignInAsync(http, expanded, remembered, consent: true), "app-a");
            Assert.Equal(ExpandedScope, expandedTokens.Scope);
            Assert.NotNull(expandedTokens.RefreshToken);
            Assert.NotNull((await IssueAsync(http, await SignInAsync(http, expanded), "app-a")).RefreshToken);
            Assert.NotNull((await IssueAsync(http, await SignInAsync(http, initial), "app-a")).RefreshToken);

            var explicitConsent = initial with { Prompt = "consent" };
            AssertConsentRequired(await SignInAsync(http, explicitConsent));
            AssertConsentRequired(await RememberedSignInAsync(http, explicitConsent, remembered));
            Assert.NotNull((await IssueAsync(http, await SignInAsync(http, explicitConsent, consent: true), "app-a")).RefreshToken);

            var otherApp = await IssueAsync(http, await SignInAsync(http, Request("app-b", InitialScope), consent: true), "app-b");
            var otherAccount = await IssueAsync(http, await SignInAsync(http, initial, consent: true, accountId: "bob"), "app-a");
            var pendingCode = await SignInAsync(http, expanded);
            var legacy = await new MySqlRefreshTokens(mysql, oidc).CreateAsync("alice", "app-a", InitialScope,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds(), consentVersion: null);
            var migratedLegacy = await RotateAsync(http, Assert.IsType<string>(legacy), "app-a");

            using var revoke = await http.DeleteAsync("/api/v1/offline-access?accountId=alice&clientId=app-a");
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
            Assert.Equal("app-b", Assert.Single(await ListAsync(http, "alice")).ClientId);
            Assert.Equal("app-a", Assert.Single(await ListAsync(http, "bob")).ClientId);
            AssertConsentRequired(await RememberedSignInAsync(http, expanded, remembered));
            AssertConsentRequired(await SignInAsync(http, initial));
            await AssertRefreshRejectedAsync(http, rotated.RefreshToken!, "app-a");
            await AssertRefreshRejectedAsync(http, expandedTokens.RefreshToken!, "app-a");
            await AssertRefreshRejectedAsync(http, migratedLegacy.RefreshToken!, "app-a");
            await RotateAsync(http, otherApp.RefreshToken!, "app-b");
            await RotateAsync(http, otherAccount.RefreshToken!, "app-a");

            var reapproved = await IssueAsync(http, await SignInAsync(http, initial, consent: true), "app-a");
            await RotateAsync(http, Assert.IsType<string>(reapproved.RefreshToken), "app-a");
            AssertConsentRequired(await SignInAsync(http, expanded));
            await AssertRefreshRejectedAsync(http, rotated.RefreshToken!, "app-a");
            await AssertRefreshRejectedAsync(http, migratedLegacy.RefreshToken!, "app-a");
            using var staleCode = await ExchangeAsync(http, pendingCode, "app-a");
            Assert.Equal(HttpStatusCode.BadRequest, staleCode.StatusCode);
            Assert.Equal("invalid_grant", (await staleCode.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["error"]);
        }
        finally
        {
            MySqlConnection.ClearAllPools();
            await admin.ExecuteAsync($"DROP DATABASE `{database}`");
        }
    }

    private static async Task SeedAsync(IOptions<MySqlOptions> options)
    {
        using var db = new MySqlConnection(options.Value.ConnectionString);
        await db.OpenAsync();
        foreach (var migration in new Scripts().GetScripts().OrderBy(script => script.InstalledRank))
        {
            await db.ExecuteAsync(migration.UpSql);
        }

        var hash = new PasswordHasher(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions())).Hash(Password);
        await db.ExecuteAsync("""
            INSERT INTO `account` (`id`, `password`, `sub`, `name`, `email`) VALUES
                ('alice', @hash, 'alice-sub', 'Alice', 'alice@example.test'),
                ('bob', @hash, 'bob-sub', 'Bob', 'bob@example.test');
            INSERT INTO `client` (`id`, `owner_id`, `application_id`, `name`, `application_type`, `requires_secret`) VALUES
                ('app-a', 'alice', 'app-a', 'App A', 'web', FALSE),
                ('app-b', 'alice', 'app-b', 'App B', 'web', FALSE);
            INSERT INTO `client_claim` (`client_id`, `name`, `value`)
            SELECT `id`, 'redirect_uri', @Callback FROM `client`;
            INSERT INTO `client_claim` (`client_id`, `name`, `value`)
            SELECT `id`, 'scope', s.`value` FROM `client`
            CROSS JOIN (SELECT 'openid' AS `value` UNION ALL SELECT 'profile' UNION ALL SELECT 'email' UNION ALL SELECT 'offline_access') AS s;
            """, new { hash, Callback });
    }

    private static WebApplication CreateApplication(IOptions<MySqlOptions> mysql, IOptions<OidcProviderOptions> oidc)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(mysql);
        builder.Services.AddSingleton(oidc);
        builder.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new RedisOptions
        {
            ConnectionString = Environment.GetEnvironmentVariable("OAUTH2_TEST_REDIS")!, DbIndex = 12
        }));
        builder.Services.AddSingleton<RedisConnection>();
        builder.Services.AddHostedService(services => services.GetRequiredService<RedisConnection>());
        builder.Services.AddScoped<IAuthorizationCodes, RedisAuthorizationCodes>();
        builder.Services.AddScoped<IRememberedSessions, RedisRememberedSessions>();
        builder.Services.AddScoped<IOfflineConsents, MySqlOfflineConsents>();
        builder.Services.AddScoped<IRefreshTokens, MySqlRefreshTokens>();
        builder.Services.AddScoped<IAccounts, MySqlAccounts>();
        builder.Services.AddScoped<IAccountClaims, MySqlAccountClaims>();
        builder.Services.AddScoped<IOrganizationMembers, MySqlOrganizationMembers>();
        builder.Services.AddScoped<IApplications, MySqlApplications>();
        builder.Services.AddScoped<IApplicationRoles, MySqlApplicationRoles>();
        builder.Services.AddScoped<IApplicationSecrets, MySqlApplicationSecrets>();
        builder.Services.AddScoped<PasswordHasher>();
        builder.Services.AddSingleton<OidcSigningKey>();
        builder.Services.AddScoped<OidcAuthorizationRequestValidator>();
        builder.Services.AddScoped<OidcTokenIssuer>();
        builder.Services.AddControllers().AddApplicationPart(typeof(OidcController).Assembly);
        var app = builder.Build();
        app.MapControllers();
        return app;
    }

    private static OidcAuthorizationRequest Request(string clientId, string scope) => new()
    {
        ClientId = clientId, Scope = scope, RedirectUri = Callback, ResponseType = "code", State = Guid.NewGuid().ToString("N"),
        CodeChallengeMethod = "S256", CodeChallenge = OidcJwt.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)))
    };

    private static async Task<LoginResponse> SignInAsync(HttpClient http, OidcAuthorizationRequest request, bool consent = false, string accountId = "alice")
    {
        using var result = await http.PostAsJsonAsync("/api/v1/authorization-codes",
            new LoginForm { Id = accountId, Password = Password, Authorization = request, ConsentGranted = consent });
        result.EnsureSuccessStatusCode();
        return (await result.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private static async Task<LoginResponse> RememberedSignInAsync(HttpClient http, OidcAuthorizationRequest request, string remembered, bool consent = false)
    {
        using var result = await http.PostAsJsonAsync("/api/v1/authorization-codes/remembered",
            new RememberedLoginForm { Token = remembered, Authorization = request, ConsentGranted = consent });
        result.EnsureSuccessStatusCode();
        return (await result.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private static void AssertConsentRequired(LoginResponse login)
    {
        Assert.Equal(LoginStates.OfflineConsentRequired, login.State);
        Assert.Null(login.RedirectUri);
        Assert.Null(login.SessionGrant);
    }

    private static Task<HttpResponseMessage> ExchangeAsync(HttpClient http, LoginResponse login, string clientId)
    {
        Assert.Equal(LoginStates.Authenticated, login.State);
        var code = QueryHelpers.ParseQuery(new Uri(Assert.IsType<string>(login.RedirectUri)).Query)["code"].ToString();
        return http.PostAsJsonAsync("/api/v1/oidc/token", new OidcTokenExchange
        {
            Code = code, ClientId = clientId, RedirectUri = Callback, CodeVerifier = Verifier
        });
    }

    private static async Task<OidcTokenResponse> IssueAsync(HttpClient http, LoginResponse login, string clientId)
    {
        using var response = await ExchangeAsync(http, login, clientId);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OidcTokenResponse>())!;
    }

    private static async Task<OidcTokenResponse> RotateAsync(HttpClient http, string token, string clientId)
    {
        using var response = await RefreshAsync(http, token, clientId);
        response.EnsureSuccessStatusCode();
        var result = (await response.Content.ReadFromJsonAsync<OidcTokenResponse>())!;
        Assert.NotNull(result.RefreshToken);
        return result;
    }

    private static async Task AssertRefreshRejectedAsync(HttpClient http, string token, string clientId)
    {
        using var response = await RefreshAsync(http, token, clientId);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", (await response.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["error"]);
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient http, string token, string clientId) =>
        http.PostAsJsonAsync("/api/v1/oidc/token/refresh", new OidcRefreshTokenExchange { ClientId = clientId, RefreshToken = token });

    private static async Task<OfflineAccessApplication[]> ListAsync(HttpClient http, string accountId) =>
        (await http.GetFromJsonAsync<OfflineAccessApplication[]>($"/api/v1/offline-access?accountId={accountId}"))!;
}
