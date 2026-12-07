using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OAuth2.Services;
using BffSessionOptions = OAuth2.Options.SessionOptions;

namespace OAuth2.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/offline-access")]
public sealed class OfflineAccessController(ISessionsRepository sessions, IBackendClient backend, IOptions<BffSessionOptions> sessionOptions)
    : BackendProxyControllerBase
{
    [HttpGet]
    public async Task<IActionResult> ListAsync(CancellationToken cancellationToken)
    {
        var accountId = await GetCurrentAccountIdAsync(sessions, sessionOptions.Value.CookieName, cancellationToken);
        return accountId is null
            ? Unauthorized()
            : FromBackend(await backend.ListOfflineAccessAsync(accountId, cancellationToken));
    }

    [HttpDelete]
    public async Task<IActionResult> RevokeAsync([FromQuery] string clientId, CancellationToken cancellationToken)
    {
        if (!BrowserActionRequest.IsValid(Request))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var accountId = await GetCurrentAccountIdAsync(sessions, sessionOptions.Value.CookieName, cancellationToken);
        return accountId is null
            ? Unauthorized()
            : FromBackend(await backend.RevokeOfflineAccessAsync(accountId, clientId, cancellationToken));
    }
}
