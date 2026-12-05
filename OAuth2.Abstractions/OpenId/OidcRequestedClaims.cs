using System.Text.Json;

namespace OAuth2.OpenId;

public sealed record OidcRequestedClaims(JsonElement UserInfo, JsonElement IdToken)
{
    public static bool TryParse(string? value, out OidcRequestedClaims? claims)
    {
        claims = null;
        if (value is null)
        {
            return true;
        }

        if (value.Length > 8192)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryReadSection(root, "userinfo", out var userInfo)
                || !TryReadSection(root, "id_token", out var idToken))
            {
                return false;
            }

            claims = new OidcRequestedClaims(userInfo, idToken);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryReadSection(JsonElement root, string name, out JsonElement section)
    {
        section = default;
        if (!root.TryGetProperty(name, out var properties))
        {
            return true;
        }

        if (properties.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in properties.EnumerateObject())
        {
            var selector = property.Value;
            if (selector.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (selector.ValueKind != JsonValueKind.Object
                || (selector.TryGetProperty("essential", out var essential)
                    && essential.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                || (selector.TryGetProperty("values", out var values)
                    && (values.ValueKind != JsonValueKind.Array || selector.TryGetProperty("value", out _))))
            {
                return false;
            }
        }

        section = properties.Clone();
        return true;
    }
}
