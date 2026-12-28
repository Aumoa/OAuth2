using OAuth2.Data;
using OAuth2.OpenId;

namespace OAuth2.Abstractions.Tests.OpenId;

public sealed class McpAuthorizationTests
{
    private const string Issuer = "https://sso.example.test";
    private const string ClientId = "mcp-client";
    private const string Callback = "https://client.example.test/callback";
    private const string Resource = Issuer + "/mcp";

    [Theory]
    [InlineData(ClientId, Resource, "openid mcp:profile:read", true, true)]
    [InlineData(ClientId, Resource, "openid mcp:profile:write", true, true)]
    [InlineData(ClientId, Resource, "openid mcp:applications:write mcp:organizations:read mcp:secrets:write mcp:offline-access:read", true, true)]
    [InlineData(ClientId, Resource, "openid mcp:organizations:unknown", true, false)]
    [InlineData(ClientId, Resource, "openid mcp:profile:read offline_access", true, false)]
    [InlineData(ClientId, Resource, "openid", true, false)]
    [InlineData(ClientId, Resource, "openid mcp:profile:read", false, false)]
    [InlineData(ClientId, "https://other.example.test/mcp", "openid mcp:profile:read", true, false)]
    [InlineData(ClientId, null, "openid mcp:profile:write", true, false)]
    [InlineData("untrusted-client", Resource, "openid", true, false)]
    [InlineData("ordinary-client", null, "openid", true, true)]
    public void TryValidate_RequiresTheConfiguredClientResourceScopesAndPkce(
        string clientId, string? resource, string scope, bool usePkce, bool expected)
    {
        var application = new OAuthApplicationConfiguration
        {
            Application = new OAuthApplication
            {
                Id = clientId,
                OwnerId = "owner",
                Name = clientId,
                ApplicationType = OAuthApplicationTypes.Web,
                RequiresSecret = true,
                CreatedAt = DateTime.UnixEpoch
            },
            RedirectUris = [Callback],
            AllowedScopes = [OidcScopePolicy.OpenIdScope]
        };
        var request = new OidcAuthorizationRequest
        {
            ClientId = clientId,
            Resource = resource,
            RedirectUri = Callback,
            Scope = scope,
            ResponseType = "code",
            State = "test",
            CodeChallenge = usePkce ? Pkce.CreateCodeChallenge(new string('a', 43)) : null,
            CodeChallengeMethod = usePkce ? "S256" : null
        };

        Assert.Equal(expected, McpAuthorization.TryValidate(request, application,
            new OidcProviderOptions { Issuer = Issuer, McpClientId = ClientId }, out _, out _, out _));
    }
}
