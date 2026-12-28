using System.ComponentModel;
using System.Net;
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
    [Authorize(Policy = McpAuthorization.ProfileRead)]
    public static async Task<AccountProfile> GetAsync(
        IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken)
    {
        var accountId = McpToolResults.AccountId(context);
        var result = await backend.GetAccountProfileAsync(accountId, cancellationToken);
        return result.StatusCode == HttpStatusCode.OK && result.Value is { } profile
            ? profile
            : throw new McpException("Could not retrieve your profile.");
    }

    [McpServerTool(Name = WriteToolName, Destructive = false)]
    [Description("Update your profile. Omitted fields are preserved.")]
    [Authorize(Policy = McpAuthorization.ProfileWrite)]
    public static async Task<string> UpdateAsync(
        IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken,
        [Description("The new nickname. Use an empty string to clear it.")] string? nickname = null,
        [Description("The new full name.")] string? fullName = null,
        [Description("Replacement list of additional editable profile claims. Use an empty array to clear them.")] IReadOnlyList<AccountProfileClaim>? claims = null)
    {
        var form = new PatchAccountProfileForm { Nickname = nickname, FullName = fullName, Claims = claims };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }
        var result = await backend.PatchMcpProfileAsync(McpToolResults.AccountId(context), form, cancellationToken);
        McpToolResults.EnsureSuccess(result.StatusCode);
        return "Profile updated.";
    }

}
