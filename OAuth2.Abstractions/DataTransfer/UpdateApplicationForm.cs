using System.Diagnostics.CodeAnalysis;
using OAuth2.Data;
using OAuth2.OpenId;

namespace OAuth2.DataTransfer;

public sealed record UpdateApplicationForm
{
    public const int MaxRedirectUris = 20;

    public const int RedirectUriMaxLength = 2048;

    public required IReadOnlyList<string> RedirectUris { get; init; }

    public required IReadOnlyList<string> AllowedScopes { get; init; }

    public GroupClaimMapping? GroupClaimMapping { get; init; }

    public bool Verify([NotNullWhen(false)] out string? error) =>
        VerifyRedirectUris(RedirectUris, out error)
        && VerifyAllowedScopes(AllowedScopes, out error)
        && VerifyGroupClaimMapping(GroupClaimMapping, AllowedScopes, out error);

    internal static bool VerifyRedirectUris(
        IReadOnlyList<string>? values,
        [NotNullWhen(false)] out string? error)
    {
        if (values is null)
        {
            error = "body.redirectUris is missing";
            return false;
        }

        if (values.Count > MaxRedirectUris)
        {
            error = $"body.redirectUris exceeds {MaxRedirectUris} entries";
            return false;
        }

        var redirectUris = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            var redirectUri = value?.Trim();
            if (string.IsNullOrWhiteSpace(redirectUri))
            {
                error = "body.redirectUris contains an empty value";
                return false;
            }

            if (redirectUri.Length > RedirectUriMaxLength)
            {
                error = $"body.redirectUris contains a value exceeding {RedirectUriMaxLength} characters";
                return false;
            }

            if (!OidcRedirectUriPolicy.IsValidForAnyApplicationType(redirectUri))
            {
                error = "body.redirectUris contains an invalid redirect URI";
                return false;
            }

            if (!redirectUris.Add(redirectUri))
            {
                error = "body.redirectUris contains a duplicate value";
                return false;
            }
        }

        error = null;
        return true;
    }

    internal static bool VerifyAllowedScopes(
        IReadOnlyList<string>? values,
        [NotNullWhen(false)] out string? error)
    {
        if (values is null)
        {
            error = "body.allowedScopes is missing";
            return false;
        }

        var allowedScopes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            var scope = value?.Trim();
            if (string.IsNullOrWhiteSpace(scope)
                || !OidcScopePolicy.SupportedScopes.Contains(scope, StringComparer.Ordinal))
            {
                error = "body.allowedScopes contains an unsupported scope";
                return false;
            }

            if (!allowedScopes.Add(scope))
            {
                error = "body.allowedScopes contains a duplicate value";
                return false;
            }
        }

        if (!allowedScopes.Contains(OidcScopePolicy.OpenIdScope))
        {
            error = $"body.allowedScopes must contain {OidcScopePolicy.OpenIdScope}";
            return false;
        }

        error = null;
        return true;
    }

    internal static bool VerifyGroupClaimMapping(
        GroupClaimMapping? mapping,
        IReadOnlyList<string>? scopes,
        [NotNullWhen(false)] out string? error)
    {
        if (mapping is not null)
        {
            if (scopes is not null && !scopes.Any(static value =>
                value?.Trim() is OidcScopePolicy.GroupsScope or OidcScopePolicy.OrganizationScope))
            {
                error = "body.groupClaimMapping requires the groups or organization scope";
                return false;
            }

            if (!GroupClaimMappingPolicy.TryNormalize(
                    mapping,
                    out _,
                    out var mappingError))
            {
                error = $"body.groupClaimMapping {mappingError}";
                return false;
            }
        }

        error = null;
        return true;
    }
}
