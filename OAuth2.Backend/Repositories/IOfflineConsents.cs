using OAuth2.DataTransfer;

namespace OAuth2.Repositories;

public interface IOfflineConsents
{
    Task<string?> FindVersionAsync(string accountId, string clientId, string scope, CancellationToken cancellationToken);
    Task<string?> GrantAsync(string accountId, string clientId, string scope, CancellationToken cancellationToken);
    Task<IReadOnlyList<OfflineAccessApplication>> ListAsync(string accountId, CancellationToken cancellationToken);
    Task RevokeAsync(string accountId, string clientId, CancellationToken cancellationToken);
}
