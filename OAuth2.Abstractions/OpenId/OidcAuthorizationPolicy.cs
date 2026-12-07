using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using OAuth2.Data;

namespace OAuth2.OpenId;

public static class OidcAuthorizationPolicy
{
    public const string ConsentPrompt = "consent";
    public const string LoginPrompt = "login";
    public const string NonePrompt = "none";

    public static bool TryValidateRegisteredApplication(
        OidcAuthorizationRequest? request,
        OAuthApplicationConfiguration configuration,
        [NotNullWhen(true)] out string? normalizedScope,
        [NotNullWhen(false)] out string? error,
        out bool canRedirect)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        normalizedScope = null;
        canRedirect = false;

        if (request is null)
        {
            error = "invalid_request";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.ClientId)
            || !string.Equals(
                request.ClientId,
                configuration.Application.Id,
                StringComparison.Ordinal))
        {
            error = "invalid_client";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.RedirectUri)
            || !configuration.RedirectUris.Any(registeredRedirectUri =>
                OidcRedirectUriPolicy.Matches(
                    request.RedirectUri,
                    registeredRedirectUri,
                    configuration.Application.ApplicationType)))
        {
            error = "invalid_redirect_uri";
            return false;
        }

        canRedirect = true;

        if (!string.Equals(request.ResponseType, "code", StringComparison.Ordinal))
        {
            error = "unsupported_response_type";
            return false;
        }

        if (request.RequestUri is not null)
        {
            error = "request_uri_not_supported";
            return false;
        }

        var prompts = OidcScopePolicy.Split(request.Prompt);
        if (prompts.Distinct(StringComparer.Ordinal).Count() != prompts.Length
            || prompts.Any(prompt => prompt is not (ConsentPrompt or LoginPrompt or NonePrompt))
            || (prompts.Contains(NonePrompt, StringComparer.Ordinal) && prompts.Length != 1)
            || (request.MaxAge is not null && !TryReadMaxAge(request.MaxAge, out _))
            || !OidcRequestedClaims.TryParse(request.Claims, out _))
        {
            error = "invalid_request";
            return false;
        }

        if (!OidcScopePolicy.TryNormalize(request.Scope, false, out normalizedScope))
        {
            error = "invalid_scope";
            return false;
        }

        var normalizedScopes = new HashSet<string>(
            OidcScopePolicy.Split(normalizedScope),
            StringComparer.Ordinal);
        // Code issuance checks approval for registered offline access after identifying the account.
        if (normalizedScopes.Contains(OidcScopePolicy.OfflineAccessScope)
            && !configuration.AllowedScopes.Contains(OidcScopePolicy.OfflineAccessScope, StringComparer.Ordinal)
            && !prompts.Contains(ConsentPrompt, StringComparer.Ordinal))
        {
            normalizedScopes.Remove(OidcScopePolicy.OfflineAccessScope);
            if (!OidcScopePolicy.TryNormalize(
                    string.Join(' ', normalizedScopes),
                    false,
                    out normalizedScope))
            {
                error = "invalid_scope";
                return false;
            }
        }

        if (!OidcScopePolicy.Split(normalizedScope)
                .Contains(OidcScopePolicy.OpenIdScope, StringComparer.Ordinal)
            || OidcScopePolicy.Split(normalizedScope)
                .Except(configuration.AllowedScopes, StringComparer.Ordinal)
                .Any())
        {
            normalizedScope = null;
            error = "invalid_scope";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.State))
        {
            normalizedScope = null;
            error = "invalid_request";
            return false;
        }

        var hasNoPkce = request.CodeChallenge is null && request.CodeChallengeMethod is null;
        if ((!hasNoPkce || !configuration.Application.RequiresSecret)
            && !Pkce.IsValidChallenge(request.CodeChallenge, request.CodeChallengeMethod))
        {
            normalizedScope = null;
            error = "invalid_request";
            return false;
        }

        error = null;
        return true;
    }

    public static bool RequiresFreshLogin(OidcAuthorizationRequest request, long authTime, long now)
    {
        return OidcScopePolicy.Split(request.Prompt).Contains(LoginPrompt, StringComparer.Ordinal)
            || (TryReadMaxAge(request.MaxAge, out var maxAge)
                && (maxAge == 0 || now - authTime >= maxAge));
    }

    private static bool TryReadMaxAge(string? value, out long maxAge) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out maxAge);
}
