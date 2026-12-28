using System.Net;
using System.Security.Claims;
using System.Text.Json;
using ModelContextProtocol;
using OAuth2.Services;

namespace OAuth2.Mcp;

internal static class McpToolResults
{
    public static string AccountId(IHttpContextAccessor context) =>
        context.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new McpException("The authenticated account was unavailable.");

    public static string RequiredId(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
        {
            throw new McpException("Supply a valid non-empty identifier.");
        }
        return value;
    }

    public static string RouteId(string value)
    {
        RequiredId(value);
        if (value is "." or ".." || value.Contains('/') || value.Contains('\\'))
        {
            throw new McpException("The identifier cannot be used in a route.");
        }
        return value;
    }

    public static JsonElement Json(BackendResponse response)
    {
        EnsureSuccess(response.StatusCode);
        if (string.IsNullOrEmpty(response.Content))
        {
            throw new McpException("SSO did not return a result.");
        }
        return JsonSerializer.Deserialize<JsonElement>(response.Content);
    }

    public static string Success(BackendResponse response)
    {
        EnsureSuccess(response.StatusCode);
        return "Operation completed.";
    }

    public static void EnsureSuccess(HttpStatusCode status)
    {
        if ((int)status is >= 200 and < 300)
        {
            return;
        }
        throw new McpException(status switch
        {
            HttpStatusCode.BadRequest => "SSO rejected the input. Check the identifiers and values.",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "You do not have permission to perform this operation.",
            HttpStatusCode.NotFound => "The target is unavailable to your account.",
            HttpStatusCode.Conflict => "The operation conflicts with the current state of the target.",
            HttpStatusCode.RequestEntityTooLarge => "The uploaded file is too large.",
            HttpStatusCode.UnsupportedMediaType => "The uploaded file type is unsupported.",
            _ => "The SSO operation failed."
        });
    }
}
