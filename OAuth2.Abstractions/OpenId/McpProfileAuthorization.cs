using System.Diagnostics.CodeAnalysis;
using OAuth2.Data;

namespace OAuth2.OpenId;

public static class McpProfileAuthorization
{
    public const string ResourcePath = "/mcp";
    public const string MetadataPath = "/.well-known/oauth-protected-resource/mcp";
    public const string ReadScope = "mcp:profile:read";
    public const string WriteScope = "mcp:profile:write";

    public static bool IsEnabled(OidcProviderOptions options) =>
        !string.IsNullOrWhiteSpace(options.McpClientId);

    public static string Resource(string issuer) => issuer.TrimEnd('/') + ResourcePath;

    public static bool TryValidate(
        OidcAuthorizationRequest request,
        OAuthApplicationConfiguration application,
        OidcProviderOptions options,
        [NotNullWhen(true)] out string? scope,
        [NotNullWhen(false)] out string? error,
        out bool canRedirect)
    {
        var hasResource = request.Resource is not null;
        var requestedScopes = OidcScopePolicy.Split(request.Scope);
        var hasMcpScope = requestedScopes.Any(IsProfileScope);
        if (hasResource && IsEnabled(options)
            && string.Equals(request.ClientId, options.McpClientId, StringComparison.Ordinal))
        {
            application = application with
            {
                AllowedScopes = [OidcScopePolicy.OpenIdScope, ReadScope, WriteScope]
            };
        }

        if (!OidcAuthorizationPolicy.TryValidateRegisteredApplication(
                request, application, out scope, out error, out canRedirect))
        {
            return false;
        }
        if (!hasResource && !hasMcpScope)
        {
            return true;
        }
        if (!IsEnabled(options)
            || !string.Equals(request.ClientId, options.McpClientId, StringComparison.Ordinal)
            || !OidcEndpointUris.TryNormalizeIssuer(options.Issuer, out var issuer)
            || !string.Equals(request.Resource, Resource(issuer), StringComparison.Ordinal))
        {
            scope = null;
            error = "invalid_target";
            return false;
        }
        if (!hasMcpScope || requestedScopes.Any(value => value != OidcScopePolicy.OpenIdScope && !IsProfileScope(value)))
        {
            scope = null;
            error = "invalid_scope";
            return false;
        }
        if (request.Claims is not null
            || !Uri.TryCreate(request.RedirectUri, UriKind.Absolute, out var redirect)
            || (redirect.Scheme != Uri.UriSchemeHttps && (redirect.Scheme != Uri.UriSchemeHttp || !redirect.IsLoopback))
            || !Pkce.IsValidChallenge(request.CodeChallenge, request.CodeChallengeMethod))
        {
            scope = null;
            error = "invalid_request";
            return false;
        }
        return true;
    }

    private static bool IsProfileScope(string scope) => scope is ReadScope or WriteScope;
}
