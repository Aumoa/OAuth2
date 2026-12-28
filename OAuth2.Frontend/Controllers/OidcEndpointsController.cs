using System.Net;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Controllers;

[ApiController]
public sealed class OidcEndpointsController(
    IBackendClient backend,
    IOptions<OidcProviderOptions> options) : BackendProxyControllerBase
{
    [HttpGet("/.well-known/openid-configuration")]
    [HttpGet("/.well-known/oauth-authorization-server")]
    [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Any)]
    public IActionResult GetMetadata()
    {
        OidcEndpointUris.TryNormalizeIssuer(options.Value.Issuer, out var issuer);
        return Ok(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["issuer"] = issuer!,
            ["authorization_endpoint"] = OidcEndpointUris.Authorization(issuer!),
            ["token_endpoint"] = OidcEndpointUris.Token(issuer!),
            ["revocation_endpoint"] = OidcEndpointUris.Revocation(issuer!),
            ["userinfo_endpoint"] = OidcEndpointUris.UserInfo(issuer!),
            ["jwks_uri"] = OidcEndpointUris.JsonWebKeys(issuer!),
            ["response_types_supported"] = new[] { "code" },
            ["response_modes_supported"] = new[] { "query" },
            ["grant_types_supported"] = new[] { "authorization_code", "refresh_token" },
            ["subject_types_supported"] = new[] { "public" },
            ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
            ["token_endpoint_auth_methods_supported"] = new[]
            {
                "none",
                "client_secret_basic",
                "client_secret_post"
            },
            ["revocation_endpoint_auth_methods_supported"] = new[]
            {
                "none",
                "client_secret_basic",
                "client_secret_post"
            },
            ["prompt_values_supported"] = new[]
            {
                OidcAuthorizationPolicy.ConsentPrompt,
                OidcAuthorizationPolicy.LoginPrompt,
                OidcAuthorizationPolicy.NonePrompt
            },
            ["code_challenge_methods_supported"] = new[] { "S256" },
            ["request_parameter_supported"] = true,
            ["request_uri_parameter_supported"] = false,
            ["claims_parameter_supported"] = true,
            ["scopes_supported"] = McpProfileAuthorization.IsEnabled(options.Value)
                ? OidcScopePolicy.SupportedScopes.Concat([McpProfileAuthorization.ReadScope, McpProfileAuthorization.WriteScope]).ToArray()
                : OidcScopePolicy.SupportedScopes,
            ["acr_values_supported"] = new[] { OidcClaimPolicy.PasswordAuthenticationContext },
            ["claims_supported"] = OidcClaimPolicy.ClaimNames.Append("acr").ToArray()
        });
    }

    [HttpPost("/token")]
    [Consumes("application/x-www-form-urlencoded")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ExchangeAuthorizationCodeAsync(
        [FromForm(Name = "grant_type")] string? grantType,
        [FromForm(Name = "code")] string? code,
        [FromForm(Name = "client_id")] string? clientId,
        [FromForm(Name = "client_secret")] string? clientSecret,
        [FromForm(Name = "redirect_uri")] string? redirectUri,
        [FromForm(Name = "code_verifier")] string? codeVerifier,
        [FromForm(Name = "refresh_token")] string? refreshToken,
        [FromForm] string? scope,
        CancellationToken cancellationToken)
    {
        Response.Headers.Pragma = "no-cache";
        var resources = Request.Form["resource"];
        if (resources.Count > 1 || (resources.Count == 1 && string.IsNullOrWhiteSpace(resources[0])))
        {
            return BadRequest(new { error = "invalid_target" });
        }
        var resource = resources.Count == 1 ? resources[0] : null;
        var authorization = Request.Headers.Authorization.ToString();
        if (!TryResolveClientCredentials(
                authorization,
                ref clientId,
                ref clientSecret))
        {
            return InvalidClient();
        }

        if (string.IsNullOrWhiteSpace(clientId))
        {
            return BadRequest(new { error = "invalid_request" });
        }

        if (string.Equals(grantType, "refresh_token", StringComparison.Ordinal))
        {
            if (resource is not null)
            {
                return BadRequest(new { error = "invalid_target" });
            }
            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                return BadRequest(new { error = "invalid_request" });
            }

            var refreshResponse = await backend.ExchangeOidcRefreshTokenAsync(
                new OidcRefreshTokenExchange
                {
                    RefreshToken = refreshToken,
                    ClientId = clientId,
                    ClientSecret = clientSecret,
                    Scope = scope
                },
                cancellationToken);
            if (refreshResponse.StatusCode == HttpStatusCode.Unauthorized)
            {
                Response.Headers.WWWAuthenticate = "Basic realm=\"token\"";
            }

            return FromBackend(new BackendResponse(
                refreshResponse.StatusCode,
                refreshResponse.Content,
                refreshResponse.ContentType));
        }

        if (!string.Equals(grantType, "authorization_code", StringComparison.Ordinal))
        {
            return BadRequest(new { error = "unsupported_grant_type" });
        }

        if (string.IsNullOrWhiteSpace(code)
            || string.IsNullOrWhiteSpace(redirectUri)
            || (codeVerifier is null && Request.Form.ContainsKey("code_verifier")))
        {
            return BadRequest(new { error = "invalid_request" });
        }

        var response = await backend.ExchangeOidcAuthorizationCodeAsync(
            new OidcTokenExchange
            {
                Code = code,
                ClientId = clientId,
                ClientSecret = clientSecret,
                RedirectUri = redirectUri,
                CodeVerifier = codeVerifier,
                Resource = resource
            },
            cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            Response.Headers.WWWAuthenticate = "Basic realm=\"token\"";
        }

        return FromBackend(new BackendResponse(
            response.StatusCode,
            response.Content,
            response.ContentType));
    }

    [HttpPost("/revoke")]
    [Consumes("application/x-www-form-urlencoded")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> RevokeTokenAsync(
        [FromForm] string? token,
        [FromForm(Name = "client_id")] string? clientId,
        [FromForm(Name = "client_secret")] string? clientSecret,
        CancellationToken cancellationToken)
    {
        var authorization = Request.Headers.Authorization.ToString();
        if (!TryResolveClientCredentials(
                authorization,
                ref clientId,
                ref clientSecret))
        {
            return InvalidClient();
        }

        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(clientId))
        {
            return BadRequest(new { error = "invalid_request" });
        }

        var response = await backend.RevokeOidcTokenAsync(
            new OidcTokenRevocation
            {
                Token = token,
                ClientId = clientId,
                ClientSecret = clientSecret
            },
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            Response.Headers.WWWAuthenticate = "Basic realm=\"token\"";
        }

        return FromBackend(response);
    }

    [HttpGet("/userinfo")]
    [HttpPost("/userinfo")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> GetUserInfoAsync(CancellationToken cancellationToken)
    {
        var authorization = Request.Headers.Authorization.ToString();
        const string BearerPrefix = "Bearer ";
        string? accessToken = null;
        if (HttpMethods.IsPost(Request.Method) && Request.HasFormContentType
            && Request.ContentType!.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            var form = await Request.ReadFormAsync(cancellationToken);
            if (form.TryGetValue("access_token", out var tokens))
            {
                if (tokens.Count != 1 || !string.IsNullOrEmpty(authorization))
                {
                    return BadRequest(new { error = "invalid_request" });
                }

                accessToken = tokens[0];
            }
        }

        if (authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            accessToken = authorization[BearerPrefix.Length..];
        }

        if (string.IsNullOrWhiteSpace(accessToken) || accessToken.Any(char.IsWhiteSpace))
        {
            Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
            return Unauthorized(new { error = "invalid_token" });
        }

        var response = await backend.GetOidcUserInfoAsync(
            accessToken,
            cancellationToken);
        if ((int)response.StatusCode == StatusCodes.Status401Unauthorized)
        {
            Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
        }

        return FromBackend(new BackendResponse(
            response.StatusCode,
            response.Content,
            response.ContentType));
    }

    [HttpGet("/jwks")]
    [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Any)]
    public async Task<IActionResult> GetJsonWebKeysAsync(CancellationToken cancellationToken)
    {
        var response = await backend.GetOidcJsonWebKeysAsync(cancellationToken);
        return FromBackend(new BackendResponse(
            response.StatusCode,
            response.Content,
            response.ContentType));
    }

    private IActionResult InvalidClient()
    {
        Response.Headers.WWWAuthenticate = "Basic realm=\"token\"";
        return Unauthorized(new { error = "invalid_client" });
    }

    private static bool TryResolveClientCredentials(
        string authorization,
        ref string? clientId,
        ref string? clientSecret)
    {
        if (string.IsNullOrEmpty(authorization))
        {
            return true;
        }

        if (clientSecret is not null
            || !TryReadBasicClientCredentials(
                authorization,
                out var basicClientId,
                out var basicClientSecret)
            || (!string.IsNullOrWhiteSpace(clientId)
                && !string.Equals(clientId, basicClientId, StringComparison.Ordinal)))
        {
            return false;
        }

        clientId = basicClientId;
        clientSecret = basicClientSecret;
        return true;
    }

    private static bool TryReadBasicClientCredentials(
        string authorization,
        out string clientId,
        out string clientSecret)
    {
        const string BasicPrefix = "Basic ";
        clientId = string.Empty;
        clientSecret = string.Empty;
        if (!authorization.StartsWith(BasicPrefix, StringComparison.OrdinalIgnoreCase)
            || authorization.Length > 2048)
        {
            return false;
        }

        try
        {
            var encodedCredentials = authorization[BasicPrefix.Length..].Trim();
            var credentials = new UTF8Encoding(false, true).GetString(
                Convert.FromBase64String(encodedCredentials));
            var separatorIndex = credentials.IndexOf(':');
            if (separatorIndex <= 0)
            {
                return false;
            }

            clientId = WebUtility.UrlDecode(credentials[..separatorIndex]);
            clientSecret = WebUtility.UrlDecode(credentials[(separatorIndex + 1)..]);
            return !string.IsNullOrWhiteSpace(clientId)
                && !string.IsNullOrWhiteSpace(clientSecret);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
