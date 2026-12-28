using System.ComponentModel;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Mcp;

[McpServerToolType]
internal sealed class McpProfileTools
{
    public const string ReadToolName = "get_my_profile";
    public const string WriteToolName = "update_my_profile";

    [McpServerTool(Name = ReadToolName, ReadOnly = true)]
    [Description("Get the profile of the user who authorized this connection.")]
    [Authorize(Policy = McpProfileAuthorization.ReadScope)]
    public static async Task<AccountProfile> GetAsync(
        IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken)
    {
        var accountId = GetAccountId(context);
        var result = await backend.GetAccountProfileAsync(accountId, cancellationToken);
        return result.StatusCode == HttpStatusCode.OK && result.Value is { } profile
            ? profile
            : throw new McpException("Could not retrieve your profile.");
    }

    [McpServerTool(Name = WriteToolName, Destructive = false)]
    [Description("Change the nickname of the user who authorized this connection.")]
    [Authorize(Policy = McpProfileAuthorization.WriteScope)]
    public static async Task<string> UpdateAsync(
        [Description("The new nickname. Use an empty string to clear it.")] string nickname,
        IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken)
    {
        if (nickname.Trim().Length > UpdateAccountProfileForm.NicknameMaxLength)
        {
            throw new McpException($"Nickname must contain at most {UpdateAccountProfileForm.NicknameMaxLength} characters.");
        }
        var accountId = GetAccountId(context);
        var result = await backend.UpdateMcpProfileNicknameAsync(accountId, nickname, cancellationToken);
        return result.StatusCode == HttpStatusCode.OK && result.Value is not null
            ? "Nickname updated."
            : throw new McpException("Could not update your nickname.");
    }

    private static string GetAccountId(IHttpContextAccessor context) =>
        context.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new McpException("The authenticated account was unavailable.");
}
