using System.Text.Json;

namespace OAuth2.Services;

public sealed record SessionRecord
{
    public string? ActiveAccountKey { get; init; }

    public required string GrantedScope { get; init; }

    public required string SessionScope { get; init; }

    public required Dictionary<string, JsonElement> Claims { get; init; }
}
