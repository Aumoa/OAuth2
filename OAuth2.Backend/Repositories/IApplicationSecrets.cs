using OAuth2.Data;
using OAuth2.DataTransfer;

namespace OAuth2.Repositories;

public interface IApplicationSecrets
{
    const int MaxActiveSecrets = 10;

    Task<GeneratedOAuthApplicationSecret?> AddAsync(
        string clientId,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        string clientId,
        ApplicationActor actor,
        long secretId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OAuthApplicationSecret>> GetOwnedAsync(
        string clientId,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<bool> VerifyAsync(
        string clientId,
        string secret,
        CancellationToken cancellationToken = default);
}
