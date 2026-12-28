using System.Diagnostics.CodeAnalysis;
using OAuth2.Data;

namespace OAuth2.OpenId;

public static class McpAuthorization
{
    public const string ResourcePath = "/mcp";
    public const string MetadataPath = "/.well-known/oauth-protected-resource/mcp";
    public const string ProfileRead = "mcp:profile:read";
    public const string ProfileWrite = "mcp:profile:write";
    public const string ApplicationsRead = "mcp:applications:read";
    public const string ApplicationsWrite = "mcp:applications:write";
    public const string OrganizationsRead = "mcp:organizations:read";
    public const string OrganizationsWrite = "mcp:organizations:write";
    public const string SecretsRead = "mcp:secrets:read";
    public const string SecretsWrite = "mcp:secrets:write";
    public const string OfflineAccessRead = "mcp:offline-access:read";
    public const string OfflineAccessWrite = "mcp:offline-access:write";

    public static IReadOnlyList<string> ToolScopes { get; } = Array.AsReadOnly(new[]
    {
        ProfileRead, ProfileWrite, ApplicationsRead, ApplicationsWrite, OrganizationsRead, OrganizationsWrite,
        SecretsRead, SecretsWrite, OfflineAccessRead, OfflineAccessWrite
    });

    public static IReadOnlyList<string> SupportedScopes { get; } =
        Array.AsReadOnly(new[] { OidcScopePolicy.OpenIdScope }.Concat(ToolScopes).ToArray());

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
        var hasMcpScope = requestedScopes.Any(IsToolScope);
        if (hasResource && IsEnabled(options)
            && string.Equals(request.ClientId, options.McpClientId, StringComparison.Ordinal))
        {
            application = application with
            {
                AllowedScopes = SupportedScopes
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
        if (!hasMcpScope || requestedScopes.Any(value => value != OidcScopePolicy.OpenIdScope && !IsToolScope(value)))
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

    private static bool IsToolScope(string scope) => ToolScopes.Contains(scope, StringComparer.Ordinal);
}
