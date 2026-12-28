using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OAuth2.Data;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Repositories;

namespace OAuth2.Services;

public sealed class OidcTokenIssuer(
    OidcSigningKey signingKey,
    IOptions<OidcProviderOptions> options)
{
    private const string AdditionalUserInfoClaims = "oidc_userinfo_claims";

    public OidcTokenResponse Issue(
        Account account,
        IReadOnlyList<AccountClaim> accountClaims,
        IReadOnlyList<OrganizationClaimValue> organizationClaims,
        IReadOnlyList<string> applicationRoles,
        GroupClaimMapping groupClaimMapping,
        string clientId,
        string scope,
        long authTime,
        string? nonce,
        string? refreshToken = null,
        string? accessTokenId = null,
        OidcRequestedClaims? requestedClaims = null,
        IEnumerable<string>? allowedScopes = null,
        string? accessTokenAudience = null)
    {
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddMinutes(options.Value.AccessTokenLifetimeMinutes);
        var userClaims = OidcUserInfoFactory.Create(
            account,
            accountClaims,
            organizationClaims,
            scope,
            options.Value.Issuer,
            groupClaimMapping);

        var accessTokenClaims = CreateTokenClaims(
            userClaims,
            accessTokenAudience ?? clientId,
            authTime,
            now,
            expiresAt);
        if (OidcScopePolicy.Split(scope)
            .Contains(OidcScopePolicy.RolesScope, StringComparer.Ordinal))
        {
            accessTokenClaims["roles"] = JsonSerializer.SerializeToElement(
                applicationRoles
                    .Where(static role => !string.IsNullOrWhiteSpace(role))
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)
                    .ToArray());
        }
        accessTokenClaims["scope"] = scope;
        accessTokenClaims["client_id"] = clientId;
        accessTokenClaims["jti"] = accessTokenId ?? OidcJwt.Base64UrlEncode(
            RandomNumberGenerator.GetBytes(16));

        var idTokenClaims = CreateTokenClaims(
            userClaims.Where(static pair => pair.Key == "sub"),
            clientId,
            authTime,
            now,
            expiresAt);
        idTokenClaims["acr"] = OidcClaimPolicy.PasswordAuthenticationContext;
        if (requestedClaims is not null && allowedScopes is not null)
        {
            var availableScope = string.Join(' ', allowedScopes.Where(
                static value => value is "openid" or "profile" or "email" or "address" or "phone"));
            var availableClaims = OidcUserInfoFactory.Create(
                account, accountClaims, organizationClaims, availableScope, options.Value.Issuer);
            var additionalUserInfo = SelectRequestedClaims(requestedClaims.UserInfo, availableClaims);
            if (additionalUserInfo.Count > 0)
            {
                accessTokenClaims[AdditionalUserInfoClaims] = additionalUserInfo;
            }

            foreach (var (name, value) in SelectRequestedClaims(requestedClaims.IdToken, availableClaims))
            {
                idTokenClaims.TryAdd(name, value);
            }
        }
        if (!string.IsNullOrWhiteSpace(nonce))
        {
            idTokenClaims["nonce"] = nonce;
        }

        return new OidcTokenResponse
        {
            AccessToken = signingKey.CreateToken("at+jwt", accessTokenClaims),
            ExpiresIn = (long)(expiresAt - now).TotalSeconds,
            IdToken = signingKey.CreateToken("JWT", idTokenClaims),
            RefreshToken = refreshToken,
            Scope = scope
        };
    }

    public bool TryValidateMcpToken(string? token, out Dictionary<string, JsonElement>? claims)
    {
        claims = null;
        var configuration = options.Value;
        var issuer = GetIssuer();
        return McpProfileAuthorization.IsEnabled(configuration)
            && signingKey.TryValidate(token, "at+jwt", issuer, DateTimeOffset.UtcNow, out claims)
            && claims is not null
            && TryGetString(claims, "aud", out var audience)
            && audience == McpProfileAuthorization.Resource(issuer)
            && TryGetString(claims, "client_id", out var clientId)
            && clientId == configuration.McpClientId;
    }

    public bool TryGetUserInfo(
        string? accessToken,
        out Dictionary<string, JsonElement>? userInfo,
        out string? accessTokenId)
    {
        userInfo = null;
        accessTokenId = null;
        if (!signingKey.TryValidate(
                accessToken,
                "at+jwt",
                GetIssuer(),
                DateTimeOffset.UtcNow,
                out var claims)
            || claims is null
            || !TryGetString(claims, "sub", out _)
            || !TryGetString(claims, "client_id", out var clientId)
            || !TryGetString(claims, "jti", out accessTokenId)
            || !TryGetString(claims, "aud", out var audience)
            || !string.Equals(clientId, audience, StringComparison.Ordinal)
            || !TryGetString(claims, "scope", out var scope)
            || !OidcScopePolicy.TryNormalize(scope, false, out var normalizedScope)
            || !OidcScopePolicy.Split(normalizedScope)
                .Contains(OidcScopePolicy.OpenIdScope, StringComparer.Ordinal))
        {
            return false;
        }

        userInfo = OidcClaimPolicy.Filter(claims, normalizedScope);
        if (claims.TryGetValue(AdditionalUserInfoClaims, out var additional)
            && additional.ValueKind == JsonValueKind.Object)
        {
            foreach (var claim in additional.EnumerateObject())
            {
                userInfo.TryAdd(claim.Name, claim.Value);
            }
        }
        return userInfo.ContainsKey("sub");
    }

    private static Dictionary<string, JsonElement> SelectRequestedClaims(
        JsonElement requested, IReadOnlyDictionary<string, JsonElement> available)
    {
        var selected = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (requested.ValueKind != JsonValueKind.Object)
        {
            return selected;
        }

        foreach (var claim in requested.EnumerateObject())
        {
            if (!available.TryGetValue(claim.Name, out var value))
            {
                continue;
            }

            if (claim.Value.ValueKind == JsonValueKind.Object
                && ((claim.Value.TryGetProperty("value", out var expected)
                        && !JsonElement.DeepEquals(value, expected))
                    || (claim.Value.TryGetProperty("values", out var alternatives)
                        && !alternatives.EnumerateArray().Any(item => JsonElement.DeepEquals(value, item)))))
            {
                continue;
            }

            selected[claim.Name] = value;
        }

        return selected;
    }

    private Dictionary<string, object?> CreateTokenClaims(
        IEnumerable<KeyValuePair<string, JsonElement>> userClaims,
        string clientId,
        long authTime,
        DateTimeOffset now,
        DateTimeOffset expiresAt)
    {
        var claims = userClaims.ToDictionary(
            static pair => pair.Key,
            static pair => (object?)pair.Value,
            StringComparer.Ordinal);
        claims["iss"] = GetIssuer();
        claims["aud"] = clientId;
        claims["iat"] = now.ToUnixTimeSeconds();
        claims["exp"] = expiresAt.ToUnixTimeSeconds();
        claims["auth_time"] = authTime;
        return claims;
    }

    private string GetIssuer()
    {
        if (!OidcEndpointUris.TryNormalizeIssuer(options.Value.Issuer, out var issuer))
        {
            throw new InvalidOperationException("The configured OpenID issuer is invalid.");
        }

        return issuer;
    }

    private static bool TryGetString(
        IReadOnlyDictionary<string, JsonElement> claims,
        string name,
        out string? value)
    {
        value = null;
        if (!claims.TryGetValue(name, out var claim)
            || claim.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = claim.GetString();
        return !string.IsNullOrWhiteSpace(value);
    }
}
