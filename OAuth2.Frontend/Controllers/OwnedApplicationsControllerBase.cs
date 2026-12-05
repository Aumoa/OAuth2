using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OAuth2.DataTransfer;
using OAuth2.Services;
using BffSessionOptions = OAuth2.Options.SessionOptions;

namespace OAuth2.Controllers;

public abstract class OwnedApplicationsControllerBase(
    ISessionsRepository sessions,
    IBackendClient backend,
    IOptions<BffSessionOptions> sessionOptions) : BackendProxyControllerBase
{
    protected IBackendClient Backend { get; } = backend;

    protected async Task<ApplicationActor?> GetApplicationActorAsync(
        string? organizationId,
        CancellationToken cancellationToken)
    {
        var accountId = await GetCurrentAccountIdAsync(
            sessions, sessionOptions.Value.CookieName, cancellationToken);
        return string.IsNullOrWhiteSpace(accountId) ? null : new ApplicationActor(accountId, organizationId);
    }
}
