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
    IOfflineConsents offlineConsents,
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

        if (form.Authorization!.Resource is not null && !form.ConsentGranted)
        {
            return Ok(new LoginResponse { State = LoginStates.McpConsentRequired });
        }

        var requiresOfflineConsent = RequiresOfflineAccessConsent(validation.NormalizedScope);
        var consentVersion = requiresOfflineConsent
            ? await ResolveOfflineConsentAsync(login.Id, form.Authorization!, validation.NormalizedScope, form.ConsentGranted, cancellationToken)
            : null;
        if (requiresOfflineConsent && consentVersion is null)
        {
            return Ok(new LoginResponse { State = LoginStates.OfflineConsentRequired });
        }

        return await CreateAuthenticatedResponseAsync(
            login.Id,
            form.Authorization!,
            validation.NormalizedScope,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            true,
            consentVersion,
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

        var account = await accounts.GetAccountAsync(rememberedSession.AccountId, cancellationToken);
        if (account is null || !string.IsNullOrEmpty(account.VerifyCode) || string.IsNullOrWhiteSpace(account.Id))
        {
            await rememberedSessions.DeleteAsync(form.Token, cancellationToken);
            return Unauthorized();
        }

        var authorization = form.Authorization!;
        var isSilent = OidcScopePolicy.Split(authorization.Prompt).Contains(OidcAuthorizationPolicy.NonePrompt, StringComparer.Ordinal);
        if (authorization.Resource is not null)
        {
            if (isSilent)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "consent_required" });
            }
            if (!form.ConsentGranted)
            {
                return Ok(new LoginResponse { State = LoginStates.McpConsentRequired });
            }
        }
        var requiresOfflineConsent = RequiresOfflineAccessConsent(validation.NormalizedScope);
        var consentVersion = requiresOfflineConsent
            ? await ResolveOfflineConsentAsync(account.Id, authorization, validation.NormalizedScope, !isSilent && form.ConsentGranted, cancellationToken)
            : null;
        if (isSilent)
        {
            var sufficientScope = requiresOfflineConsent
                ? consentVersion is not null
                : await HasRememberedScopeAsync(form.Token, authorization.ClientId!, validation.NormalizedScope, cancellationToken);
            if (authorization.Claims is not null || !sufficientScope)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "consent_required" });
            }
        }
        else if (requiresOfflineConsent && consentVersion is null)
        {
            return Ok(new LoginResponse { State = LoginStates.OfflineConsentRequired });
        }
        else if (validation.NormalizedScope != InternalOidcAuthorization.Scope)
        {
            await rememberedSessions.SaveAuthorizedScopeAsync(
                form.Token, authorization.ClientId!, validation.NormalizedScope, cancellationToken);
        }

        return await CreateAuthenticatedResponseAsync(
            account.Id,
            form.Authorization!,
            validation.NormalizedScope,
            rememberedSession.AuthTime,
            false,
            consentVersion,
            cancellationToken);
    }

    private async Task<bool> HasRememberedScopeAsync(string token, string clientId, string scope, CancellationToken cancellationToken)
    {
        var previousScope = await rememberedSessions.GetAuthorizedScopeAsync(token, clientId, cancellationToken);
        return previousScope is not null
            && !OidcScopePolicy.Split(scope).Except(OidcScopePolicy.Split(previousScope), StringComparer.Ordinal).Any();
    }

    private Task<string?> ResolveOfflineConsentAsync(string accountId, OidcAuthorizationRequest authorization, string scope,
        bool consentGranted, CancellationToken cancellationToken)
    {
        if (consentGranted)
        {
            return offlineConsents.GrantAsync(accountId, authorization.ClientId!, scope, cancellationToken);
        }

        return OidcScopePolicy.Split(authorization.Prompt).Contains(OidcAuthorizationPolicy.ConsentPrompt, StringComparer.Ordinal)
            ? Task.FromResult<string?>(null)
            : offlineConsents.FindVersionAsync(accountId, authorization.ClientId!, scope, cancellationToken);
    }

    private async Task<IActionResult> CreateAuthenticatedResponseAsync(
        string accountId,
        OidcAuthorizationRequest authorization,
        string normalizedScope,
        long authTime,
        bool createBrowserSession,
        string? consentVersion,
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
                authorization.Claims,
                consentVersion,
                authorization.Resource),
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
