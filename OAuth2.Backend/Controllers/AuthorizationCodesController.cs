using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Repositories;
using OAuth2.Services;

namespace OAuth2.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/authorization-codes")]
public sealed class AuthorizationCodesController(
    IAccounts accounts,
    IAccountClaims accountClaims,
    IOrganizationMembers organizationMembers,
    IAuthorizationCodes authorizationCodes,
    IRememberedSessions rememberedSessions,
    OidcAuthorizationRequestValidator authorizationValidator,
    IOptions<OidcProviderOptions> oidcOptions) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> CreateAsync(
        [FromBody] LoginForm form,
        CancellationToken cancellationToken = default)
    {
        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var validation = await authorizationValidator.ValidateAsync(
            form.Authorization,
            cancellationToken);
        if (!validation.IsValid || validation.NormalizedScope is null)
        {
            return BadRequest(validation.Error);
        }

        if (OidcScopePolicy.Split(form.Authorization!.Prompt)
                .Contains(OidcAuthorizationPolicy.NonePrompt, StringComparer.Ordinal))
        {
            return BadRequest(new { error = "login_required" });
        }

        if (RequiresOfflineAccessConsent(validation.NormalizedScope)
            && !form.ConsentGranted)
        {
            return BadRequest(new { error = "consent_required" });
        }

        var login = await accounts.LoginAsync(form.Id, form.Password, cancellationToken);
        if (login is null)
        {
            return Unauthorized();
        }

        if (!login.EmailVerified)
        {
            return Ok(new LoginResponse
            {
                State = LoginStates.EmailVerificationRequired,
                Sub = login.Sub
            });
        }

        return await CreateAuthenticatedResponseAsync(
            login.Id,
            form.Authorization!,
            validation.NormalizedScope,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            true,
            cancellationToken);
    }

    [HttpPost("remembered")]
    public async Task<IActionResult> CreateFromRememberedSessionAsync(
        [FromBody] RememberedLoginForm form,
        CancellationToken cancellationToken = default)
    {
        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var validation = await authorizationValidator.ValidateAsync(
            form.Authorization,
            cancellationToken);
        if (!validation.IsValid || validation.NormalizedScope is null)
        {
            return BadRequest(validation.Error);
        }

        if (RequiresOfflineAccessConsent(validation.NormalizedScope)
            && !form.ConsentGranted)
        {
            return BadRequest(new { error = "consent_required" });
        }

        var rememberedSession = await rememberedSessions.GetAsync(
            form.Token,
            cancellationToken);
        if (rememberedSession is null)
        {
            return Unauthorized();
        }

        if (OidcAuthorizationPolicy.RequiresFreshLogin(
                form.Authorization!,
                rememberedSession.AuthTime,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
        {
            return Conflict(new { error = "reauthentication_required" });
        }

        var authorization = form.Authorization!;
        if (OidcScopePolicy.Split(authorization.Prompt)
                .Contains(OidcAuthorizationPolicy.NonePrompt, StringComparer.Ordinal))
        {
            var previousScope = await rememberedSessions.GetAuthorizedScopeAsync(
                form.Token, authorization.ClientId!, cancellationToken);
            if (authorization.Claims is not null || previousScope is null
                || OidcScopePolicy.Split(validation.NormalizedScope)
                    .Except(OidcScopePolicy.Split(previousScope), StringComparer.Ordinal).Any())
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "consent_required" });
            }
        }
        else if (validation.NormalizedScope != InternalOidcAuthorization.Scope)
        {
            await rememberedSessions.SaveAuthorizedScopeAsync(
                form.Token, authorization.ClientId!, validation.NormalizedScope, cancellationToken);
        }

        var account = await accounts.GetAccountAsync(
            rememberedSession.AccountId,
            cancellationToken);
        if (account is null
            || !string.IsNullOrEmpty(account.VerifyCode)
            || string.IsNullOrWhiteSpace(account.Id))
        {
            await rememberedSessions.DeleteAsync(form.Token, cancellationToken);
            return Unauthorized();
        }

        return await CreateAuthenticatedResponseAsync(
            account.Id,
            form.Authorization!,
            validation.NormalizedScope,
            rememberedSession.AuthTime,
            false,
            cancellationToken);
    }

    private async Task<IActionResult> CreateAuthenticatedResponseAsync(
        string accountId,
        OidcAuthorizationRequest authorization,
        string normalizedScope,
        long authTime,
        bool createBrowserSession,
        CancellationToken cancellationToken)
    {
        var code = await authorizationCodes.PushAsync(
            new AuthorizationCodeBody(
                accountId,
                authorization.ClientId!,
                normalizedScope,
                authorization.RedirectUri!,
                authorization.Nonce,
                authorization.CodeChallenge,
                authorization.CodeChallengeMethod,
                authTime,
                false,
                authorization.Claims),
            cancellationToken);
        var redirectUri = QueryHelpers.AddQueryString(
            authorization.RedirectUri!,
            new Dictionary<string, string?>
            {
                ["code"] = code,
                ["state"] = authorization.State
            });

        GrantedUserInfo? sessionGrant = null;
        if (createBrowserSession)
        {
            var account = await accounts.GetAccountAsync(accountId, cancellationToken);
            if (account is null)
            {
                return Unauthorized();
            }

            var claims = await accountClaims.GetClaimsAsync(accountId, cancellationToken);
            var organizationClaims = await organizationMembers.GetClaimsAsync(
                accountId,
                cancellationToken);
            var rememberedSession = await rememberedSessions.CreateAsync(
                accountId,
                authTime,
                cancellationToken);
            if (normalizedScope != InternalOidcAuthorization.Scope)
            {
                await rememberedSessions.SaveAuthorizedScopeAsync(
                    rememberedSession.Token, authorization.ClientId!, normalizedScope, cancellationToken);
            }

            sessionGrant = new GrantedUserInfo
            {
                Scope = InternalOidcAuthorization.Scope,
                Claims = OidcUserInfoFactory.Create(
                    account,
                    claims,
                    organizationClaims,
                    InternalOidcAuthorization.Scope,
                    oidcOptions.Value.Issuer),
                RememberedSession = new RememberedSessionGrant
                {
                    Token = rememberedSession.Token,
                    AuthenticatedAt = DateTimeOffset.FromUnixTimeSeconds(authTime),
                    ExpiresAt = rememberedSession.ExpiresAt
                }
            };
        }

        return Ok(new LoginResponse
        {
            State = LoginStates.Authenticated,
            RedirectUri = redirectUri,
            SessionGrant = sessionGrant
        });
    }

    private static bool RequiresOfflineAccessConsent(string scope) =>
        OidcScopePolicy.Split(scope)
            .Contains(OidcScopePolicy.OfflineAccessScope, StringComparer.Ordinal);
}
