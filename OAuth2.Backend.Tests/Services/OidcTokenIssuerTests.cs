using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OAuth2.Data;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Backend.Tests.Services;

public sealed class OidcTokenIssuerTests
{
    [Fact]
    public void Issue_AddsApplicationRolesOnlyToAccessTokenAndUserInfo()
    {
        const string ISSUER = "https://identity.example.com";
        var options = Microsoft.Extensions.Options.Options.Create(
            new OidcProviderOptions { Issuer = ISSUER });
        using var signingKey = new OidcSigningKey(
            options,
            new DevelopmentEnvironment(),
            NullLogger<OidcSigningKey>.Instance);
        var issuer = new OidcTokenIssuer(signingKey, options);

        var response = issuer.Issue(
            new Account
            {
                Id = "user",
                Sub = "subject",
                Name = "User",
                Email = "user@example.com",
                VerifyCode = null,
                CreatedAt = DateTime.UtcNow
            },
            [
                new OAuth2.Repositories.AccountClaim
                {
                    Name = "roles",
                    Value = "untrusted-account-role",
                    CreatedAt = DateTime.UtcNow
                }
            ],
            [],
            ["viewer", "admin", "viewer"],
            new GroupClaimMapping { Format = GroupClaimFormats.Dash, Selectors = [] },
            "application",
            "openid roles",
            DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds(),
            null);

        Assert.True(signingKey.TryValidate(
            response.AccessToken,
            "at+jwt",
            ISSUER,
            DateTimeOffset.UtcNow,
            out var accessTokenClaims));
        Assert.Equal(
            ["admin", "viewer"],
            accessTokenClaims!["roles"].EnumerateArray().Select(static value => value.GetString()));

        Assert.True(signingKey.TryValidate(
            response.IdToken,
            "JWT",
            ISSUER,
            DateTimeOffset.UtcNow,
            out var idTokenClaims));
        Assert.DoesNotContain("roles", idTokenClaims!);

        Assert.True(issuer.TryGetUserInfo(response.AccessToken, out var userInfo, out _));
        Assert.Contains("roles", userInfo!);
    }

    [Fact]
    public void Issue_RespectsTheApplicationAllowlistAndClaimDestinations()
    {
        const string issuerUrl = "https://identity.example.com";
        var options = Microsoft.Extensions.Options.Options.Create(new OidcProviderOptions { Issuer = issuerUrl });
        using var signingKey = new OidcSigningKey(
            options, new DevelopmentEnvironment(), NullLogger<OidcSigningKey>.Instance);
        var issuer = new OidcTokenIssuer(signingKey, options);
        Assert.True(OidcRequestedClaims.TryParse("""
            {"userinfo":{"name":{"essential":true},"email":null},
             "id_token":{"preferred_username":null,"name":{"value":"Not this user"}}}
            """, out var requestedClaims));

        var response = issuer.Issue(
            new Account { Id = "user", Sub = "subject", Name = "User", Email = "user@example.com" },
            [], [], [],
            new GroupClaimMapping { Format = GroupClaimFormats.Dash, Selectors = [] },
            "application", "openid", DateTimeOffset.UtcNow.ToUnixTimeSeconds(), null,
            requestedClaims: requestedClaims, allowedScopes: ["openid", "profile"]);

        Assert.True(issuer.TryGetUserInfo(response.AccessToken, out var userInfo, out _));
        Assert.Equal("User", userInfo!["name"].GetString());
        Assert.DoesNotContain("email", userInfo);
        Assert.DoesNotContain("preferred_username", userInfo);
        Assert.True(signingKey.TryValidate(response.IdToken, "JWT", issuerUrl, DateTimeOffset.UtcNow, out var idToken));
        Assert.Equal("user", idToken!["preferred_username"].GetString());
        Assert.Equal(OidcClaimPolicy.PasswordAuthenticationContext, idToken["acr"].GetString());
        Assert.DoesNotContain("name", idToken);
    }

    [Fact]
    public void Issue_BindsOnlyTheMcpAccessTokenToTheMcpAudience()
    {
        const string issuerUrl = "https://identity.example.com";
        const string clientId = "mcp-client";
        var options = Microsoft.Extensions.Options.Options.Create(
            new OidcProviderOptions { Issuer = issuerUrl, McpClientId = clientId });
        using var signingKey = new OidcSigningKey(
            options, new DevelopmentEnvironment(), NullLogger<OidcSigningKey>.Instance);
        var issuer = new OidcTokenIssuer(signingKey, options);
        var account = new Account { Id = "user", Sub = "subject", Name = "User", Email = "user@example.com" };
        var mapping = new GroupClaimMapping { Format = GroupClaimFormats.Dash, Selectors = [] };
        var now = DateTimeOffset.UtcNow;
        var resource = McpProfileAuthorization.Resource(issuerUrl);
        var mcp = issuer.Issue(account, [], [], [], mapping, clientId,
            $"openid {McpProfileAuthorization.ReadScope}", now.ToUnixTimeSeconds(), null,
            accessTokenAudience: resource);
        var ordinary = issuer.Issue(account, [], [], [], mapping, clientId,
            "openid", now.ToUnixTimeSeconds(), null);

        Assert.True(issuer.TryValidateMcpToken(mcp.AccessToken, out var mcpClaims));
        Assert.Equal(resource, mcpClaims!["aud"].GetString());
        Assert.Equal("subject", mcpClaims["sub"].GetString());
        Assert.True(signingKey.TryValidate(mcp.IdToken, "JWT", issuerUrl, now, out var idToken));
        Assert.Equal(clientId, idToken!["aud"].GetString());
        Assert.False(issuer.TryValidateMcpToken(mcp.IdToken, out _));
        Assert.False(issuer.TryValidateMcpToken(ordinary.AccessToken, out _));
        Assert.False(issuer.TryGetUserInfo(mcp.AccessToken, out _, out _));
        Assert.True(issuer.TryGetUserInfo(ordinary.AccessToken, out _, out _));

        var expiredIssuer = new OidcTokenIssuer(signingKey, Microsoft.Extensions.Options.Options.Create(
            options.Value with { AccessTokenLifetimeMinutes = -1 }));
        var expired = expiredIssuer.Issue(account, [], [], [], mapping, clientId,
            $"openid {McpProfileAuthorization.ReadScope}", now.ToUnixTimeSeconds(), null,
            accessTokenAudience: resource);
        Assert.False(issuer.TryValidateMcpToken(expired.AccessToken, out _));
    }

    private sealed class DevelopmentEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "OAuth2.Backend.Tests";

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = string.Empty;

        public string EnvironmentName { get; set; } = "Development";

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
