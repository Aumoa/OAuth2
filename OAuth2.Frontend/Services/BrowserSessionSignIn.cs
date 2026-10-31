using OAuth2.DataTransfer;
using OAuth2.OpenId;
using BffSessionOptions = OAuth2.Options.SessionOptions;

namespace OAuth2.Services;

public sealed class BrowserSessionSignIn(
    ISessionsRepository sessions,
    IBackendClient backend,
    Microsoft.Extensions.Options.IOptions<BffSessionOptions> sessionOptions,
    ILogger<BrowserSessionSignIn> logger)
{
    public async Task<bool> SignInAsync(
        HttpContext context,
        GrantedUserInfo userInfo,
        CancellationToken cancellationToken)
    {
        context.Request.Cookies.TryGetValue(
            sessionOptions.Value.CookieName,
            out var currentSessionId);
        CreatedSession session;
        try
        {
            session = await sessions.CreateAsync(
                userInfo,
                InternalOidcAuthorization.Scope,
                currentSessionId,
                cancellationToken);
        }
        catch (SessionChangedException)
        {
            if (!string.IsNullOrWhiteSpace(userInfo.RememberedSession?.Token))
            {
                await RevokeAsync(userInfo.RememberedSession.Token, cancellationToken);
            }
            return false;
        }

        foreach (var token in session.SupersededRememberedSessionTokens)
        {
            await RevokeAsync(token, cancellationToken);
        }

        context.Response.Cookies.Append(
            sessionOptions.Value.CookieName,
            session.Id,
            SessionCookieOptionsFactory.Create(session.ExpiresAt));
        return true;
    }

    private async Task RevokeAsync(string token, CancellationToken cancellationToken)
    {
        try
        {
            var revocation = await backend.RevokeRememberedSessionAsync(
                token,
                cancellationToken);
            if ((int)revocation.StatusCode >= 400)
            {
                logger.LogWarning(
                    "Failed to revoke an unused remembered session. Status: {StatusCode}",
                    (int)revocation.StatusCode);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                exception,
                "Failed to revoke an unused remembered session.");
        }
    }
}
