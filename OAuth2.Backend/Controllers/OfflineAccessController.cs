using Microsoft.AspNetCore.Mvc;
using OAuth2.Repositories;

namespace OAuth2.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/offline-access")]
public sealed class OfflineAccessController(IOfflineConsents offlineConsents) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> ListAsync([FromQuery] string accountId, CancellationToken cancellationToken)
    {
        return Ok(await offlineConsents.ListAsync(accountId, cancellationToken));
    }

    [HttpDelete]
    public async Task<IActionResult> RevokeAsync([FromQuery] string accountId, [FromQuery] string clientId, CancellationToken cancellationToken)
    {
        await offlineConsents.RevokeAsync(accountId, clientId, cancellationToken);
        return NoContent();
    }
}
