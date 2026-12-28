using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Mcp;

[McpServerToolType]
internal sealed class McpOfflineAccessTools
{
    [McpServerTool(Name = "list_my_offline_access", ReadOnly = true)]
    [Description("List your applications with offline access.")]
    [Authorize(Policy = McpAuthorization.OfflineAccessRead)]
    public static async Task<JsonElement> ListAsync(
        IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken) =>
        McpToolResults.Json(await backend.ListOfflineAccessAsync(
            McpToolResults.AccountId(context), cancellationToken));

    [McpServerTool(Name = "revoke_my_offline_access", Destructive = true)]
    [Description("Revoke your offline access grant for an application.")]
    [Authorize(Policy = McpAuthorization.OfflineAccessWrite)]
    public static async Task<string> RevokeAsync(
        string clientId, IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new McpException("An application client ID is required.");
        }
        return McpToolResults.Success(await backend.RevokeOfflineAccessAsync(
            McpToolResults.AccountId(context), clientId, cancellationToken));
    }
}
