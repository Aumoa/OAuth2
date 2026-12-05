namespace OAuth2.Repositories;

public interface IRememberedSessions
{
    ValueTask<CreatedRememberedSession> CreateAsync(
        string accountId,
        long authTime,
        CancellationToken cancellationToken = default);

    ValueTask<RememberedSessionRecord?> GetAsync(
        string token,
        CancellationToken cancellationToken = default);

    ValueTask<string?> GetAuthorizedScopeAsync(string token, string clientId, CancellationToken cancellationToken);

    ValueTask SaveAuthorizedScopeAsync(
        string token, string clientId, string scope, CancellationToken cancellationToken);

    ValueTask DeleteAsync(
        string token,
        CancellationToken cancellationToken = default);
}
