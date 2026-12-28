namespace OAuth2.Repositories;

public interface IAuthorizationCodes
{
    ValueTask<string> PushAsync(
        AuthorizationCodeBody body,
        CancellationToken cancellationToken = default);

    ValueTask<AuthorizationCodeBody?> PopAsync(
        string code,
        string clientId,
        CancellationToken cancellationToken = default);

    ValueTask<AuthorizationCodeBody?> ReadAsync(string code, CancellationToken cancellationToken);

    ValueTask<bool> RedeemAsync(
        string code, string accessTokenId, TimeSpan retention, CancellationToken cancellationToken);

    ValueTask RevokeAccessTokenAsync(string accessTokenId, TimeSpan retention, CancellationToken cancellationToken);

    ValueTask<bool> IsAccessTokenRevokedAsync(string accessTokenId, CancellationToken cancellationToken);
}
