using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Mcp;

internal sealed class McpProfileAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<OidcProviderOptions> oidc,
    IBackendClient backend) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SsoMcp";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Path != McpProfileAuthorization.ResourcePath)
        {
            return AuthenticateResult.NoResult();
        }
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization.ToString(), out var authorization)
            || !authorization.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(authorization.Parameter))
        {
            return AuthenticateResult.NoResult();
        }

        var response = await backend.ResolveMcpProfileIdentityAsync(authorization.Parameter, Context.RequestAborted);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return AuthenticateResult.Fail("Invalid access token.");
        }
        if (response.StatusCode != HttpStatusCode.OK || response.Value is not { } identity)
        {
            throw new HttpRequestException("Could not validate the MCP access token.");
        }

        var claims = OidcScopePolicy.Split(identity.Scope).Select(scope => new Claim("scope", scope))
            .Prepend(new Claim(ClaimTypes.NameIdentifier, identity.AccountId));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        OidcEndpointUris.TryNormalizeIssuer(oidc.Value.Issuer, out var issuer);
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate =
            $"Bearer resource_metadata=\"{issuer}{McpProfileAuthorization.MetadataPath}\", scope=\"openid {McpProfileAuthorization.ReadScope}\"";
        return Task.CompletedTask;
    }
}
