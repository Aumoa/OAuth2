using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Options;
using OAuth2.Services;

namespace OAuth2.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class OidcAuthorizationController(
    IOptions<OAuthOptions> oauthOptions,
    IBackendClient backend,
    ISessionsRepository sessions,
    IOptions<OAuth2.Options.SessionOptions> sessionOptions) : ControllerBase
{
    [HttpPost("authorization-requests/validation")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> ValidateAuthorizationRequestAsync(
        [FromBody] OidcAuthorizationRequest authorization,
        CancellationToken cancellationToken)
    {
        var response = await backend.ValidateOidcAuthorizationAsync(
            authorization,
            cancellationToken);
        return response.Value is not null
            ? Ok(response.Value)
            : StatusCode(StatusCodes.Status502BadGateway, new
            {
                error = "temporarily_unavailable"
            });
    }

    [HttpGet("login")]
    public IActionResult StartLogin()
    {
        var codeVerifier = Pkce.CreateCodeVerifier();
        var state = Pkce.CreateCodeVerifier();
        var nonce = Pkce.CreateCodeVerifier();
        var cookieOptions = OidcFlowCookies.Create();

        Response.Cookies.Append(OidcFlowCookies.VerifierName, codeVerifier, cookieOptions);
        Response.Cookies.Append(OidcFlowCookies.StateName, state, cookieOptions);

        var authorizeUri = QueryHelpers.AddQueryString(
            "/api/v1/auth/authorize",
            new Dictionary<string, string?>
            {
                ["client_id"] = oauthOptions.Value.ClientId,
                ["redirect_uri"] = InternalOidcAuthorization.RedirectUri,
                ["response_type"] = "code",
                ["scope"] = InternalOidcAuthorization.Scope,
                ["state"] = state,
                ["nonce"] = nonce,
                ["code_challenge"] = Pkce.CreateCodeChallenge(codeVerifier),
                ["code_challenge_method"] = "S256"
            });

        return Redirect(authorizeUri);
    }

    [HttpGet("authorize")]
    [HttpGet("/authorize")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public Task<IActionResult> AuthorizeAsync(CancellationToken cancellationToken)
    {
        return AuthorizeAsync(name => Request.Query[name], cancellationToken);
    }

    [HttpPost("/authorize")]
    [Consumes("application/x-www-form-urlencoded")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> AuthorizeFormAsync(CancellationToken cancellationToken)
    {
        var form = await Request.ReadFormAsync(cancellationToken);
        return await AuthorizeAsync(name => form[name], cancellationToken);
    }

    private async Task<IActionResult> AuthorizeAsync(
        Func<string, StringValues> parameter, CancellationToken cancellationToken)
    {
        var duplicate = false;
        string? ReadOuter(string name)
        {
            var values = parameter(name);
            duplicate |= values.Count > 1;
            return values.Count == 1 ? values[0] : null;
        }

        var requestObject = ReadOuter("request");
        var clientId = ReadOuter("client_id");
        var responseType = ReadOuter("response_type");
        var scope = ReadOuter("scope");
        var requestUri = ReadOuter("request_uri");
        Dictionary<string, JsonElement>? requestParameters = null;
        if (requestObject is not null
            && (requestUri is not null
                || string.IsNullOrWhiteSpace(clientId)
                || string.IsNullOrWhiteSpace(responseType)
                || !OidcScopePolicy.Split(scope).Contains(OidcScopePolicy.OpenIdScope, StringComparer.Ordinal)
                || !OidcRequestObject.TryReadUnsigned(requestObject, out requestParameters)))
        {
            return BadRequest(new { error = "invalid_request_object" });
        }

        var invalidObject = false;
        string? ReadObject(string name, string? outer)
        {
            if (requestParameters?.TryGetValue(name, out var value) != true)
            {
                return outer;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            if ((name == "claims" && value.ValueKind == JsonValueKind.Object)
                || (name == "max_age" && value.ValueKind == JsonValueKind.Number))
            {
                return value.GetRawText();
            }

            invalidObject = true;
            return null;
        }

        string? Read(string name) => ReadObject(name, ReadOuter(name));

        var authorization = new OidcAuthorizationRequest
        {
            ClientId = ReadObject("client_id", clientId),
            RedirectUri = Read("redirect_uri"),
            ResponseType = ReadObject("response_type", responseType),
            Scope = ReadObject("scope", scope),
            State = Read("state"),
            Nonce = Read("nonce"),
            Prompt = Read("prompt"),
            MaxAge = Read("max_age"),
            RequestUri = requestUri,
            Claims = Read("claims"),
            Resource = Read("resource"),
            CodeChallenge = Read("code_challenge"),
            CodeChallengeMethod = Read("code_challenge_method")
        };
        var responseMode = Read("response_mode");
        if (invalidObject || authorization.ClientId != clientId || authorization.ResponseType != responseType)
        {
            return BadRequest(new { error = "invalid_request_object" });
        }

        if (duplicate)
        {
            return BadRequest(new { error = "invalid_request" });
        }

        var backendResponse = await backend.ValidateOidcAuthorizationAsync(
            authorization,
            cancellationToken);
        if (backendResponse.Value is null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new
            {
                error = "temporarily_unavailable"
            });
        }

        var validation = backendResponse.Value;
        if (!validation.IsValid || validation.NormalizedScope is null)
        {
            if (validation.CanRedirect && !string.IsNullOrWhiteSpace(authorization.RedirectUri))
            {
                return RedirectError(authorization, validation.Error ?? "invalid_request");
            }

            return BadRequest(new
            {
                error = validation.Error ?? "invalid_request"
            });
        }

        var isInternal = authorization.ClientId == oauthOptions.Value.ClientId;
        if (responseMode is not (null or "query"))
        {
            return isInternal
                ? BadRequest(new { error = "invalid_request" })
                : RedirectError(authorization, "invalid_request");
        }

        if (!isInternal && OidcScopePolicy.Split(authorization.Prompt)
                .Contains(OidcAuthorizationPolicy.NonePrompt, StringComparer.Ordinal))
        {
            return await AuthorizeSilentlyAsync(authorization, cancellationToken);
        }

        return Redirect(QueryHelpers.AddQueryString(
            "/login",
            new Dictionary<string, string?>
            {
                ["client_id"] = authorization.ClientId,
                ["redirect_uri"] = authorization.RedirectUri,
                ["response_type"] = authorization.ResponseType,
                ["scope"] = validation.NormalizedScope,
                ["state"] = authorization.State,
                ["nonce"] = authorization.Nonce,
                ["prompt"] = authorization.Prompt,
                ["max_age"] = authorization.MaxAge,
                ["claims"] = authorization.Claims,
                ["resource"] = authorization.Resource,
                ["code_challenge"] = authorization.CodeChallenge,
                ["code_challenge_method"] = authorization.CodeChallengeMethod
            }));
    }

    private async Task<IActionResult> AuthorizeSilentlyAsync(
        OidcAuthorizationRequest authorization, CancellationToken cancellationToken)
    {
        if (!Request.Cookies.TryGetValue(sessionOptions.Value.CookieName, out var sessionId)
            || string.IsNullOrWhiteSpace(sessionId))
        {
            return RedirectError(authorization, "login_required");
        }

        var session = await sessions.GetAsync(sessionId, cancellationToken);
        if (session?.ActiveAccountKey is not { } accountKey)
        {
            return RedirectError(authorization, "login_required");
        }

        var credential = await sessions.GetRememberedAccountCredentialAsync(
            sessionId, accountKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(credential?.Token))
        {
            return RedirectError(authorization, "login_required");
        }

        var result = await backend.CreateAuthorizationCodeFromRememberedSessionAsync(
            new RememberedLoginForm { Token = credential.Token, Authorization = authorization },
            cancellationToken);
        if (result.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Conflict)
        {
            return RedirectError(authorization, "login_required");
        }
        if (result.StatusCode == HttpStatusCode.Forbidden)
        {
            return RedirectError(authorization, "consent_required");
        }

        var login = result.StatusCode == HttpStatusCode.OK && result.Content is not null
            ? JsonSerializer.Deserialize<LoginResponse>(result.Content, JsonSerializerOptions.Web)
            : null;
        return login?.RedirectUri is { Length: > 0 } redirectUri
            ? Redirect(redirectUri)
            : RedirectError(authorization, "temporarily_unavailable");
    }

    private RedirectResult RedirectError(OidcAuthorizationRequest authorization, string error) =>
        Redirect(QueryHelpers.AddQueryString(
            authorization.RedirectUri!,
            new Dictionary<string, string?> { ["error"] = error, ["state"] = authorization.State }));
}
