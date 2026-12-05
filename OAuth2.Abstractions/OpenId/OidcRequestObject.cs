using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace OAuth2.OpenId;

public static class OidcRequestObject
{
    public static bool TryReadUnsigned(
        string value, [NotNullWhen(true)] out Dictionary<string, JsonElement>? parameters)
    {
        parameters = null;
        if (value.Length > 16 * 1024)
        {
            return false;
        }

        var parts = value.Split('.');
        if (parts.Length != 3 || parts[2].Length != 0
            || !OidcJwt.TryBase64UrlDecode(parts[0], out var headerBytes)
            || !OidcJwt.TryBase64UrlDecode(parts[1], out var payloadBytes))
        {
            return false;
        }

        try
        {
            using var header = JsonDocument.Parse(headerBytes);
            using var payload = JsonDocument.Parse(payloadBytes);
            if (header.RootElement.ValueKind != JsonValueKind.Object
                || !header.RootElement.TryGetProperty("alg", out var algorithm)
                || algorithm.ValueKind != JsonValueKind.String
                || algorithm.GetString() != "none"
                || header.RootElement.EnumerateObject().Any(static entry => entry.Name is not ("typ" or "alg"))
                || header.RootElement.EnumerateObject().Count(static entry => entry.Name == "alg") != 1
                || payload.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var entry in payload.RootElement.EnumerateObject())
            {
                if (entry.Name is "request" or "request_uri" || !values.TryAdd(entry.Name, entry.Value.Clone()))
                {
                    return false;
                }
            }

            parameters = values;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
