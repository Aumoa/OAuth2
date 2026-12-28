namespace OAuth2.DataTransfer;

public sealed record OidcTokenExchange
{
    public required string Code { get; init; }

    public required string ClientId { get; init; }

    public string? ClientSecret { get; init; }

    public required string RedirectUri { get; init; }

    public string? CodeVerifier { get; init; }
    public string? Resource { get; init; }
}
