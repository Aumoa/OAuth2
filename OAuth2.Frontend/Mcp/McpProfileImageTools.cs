using System.Buffers.Text;
using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OAuth2.Data;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Mcp;

[McpServerToolType]
internal sealed class McpProfileImageTools
{
    [McpServerTool(Name = "get_my_profile_image", ReadOnly = true)]
    [Description("Get the profile image of the user who authorized this connection.")]
    [Authorize(Policy = McpAuthorization.ProfileRead)]
    public static async Task<ImageContentBlock> GetAsync(
        IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken)
    {
        var response = await backend.GetProfileImageAsync(
            McpToolResults.AccountId(context), null, null, cancellationToken);
        McpToolResults.EnsureSuccess(response.StatusCode);
        return response.Content is { Length: > 0 } image
            ? ImageContentBlock.FromBytes(image, ProfileImagePolicy.StoredContentType)
            : throw new McpException("No profile image is available.");
    }

    [McpServerTool(Name = "update_my_profile_image", Destructive = false)]
    [Description("Replace your profile image with Base64-encoded JPEG, PNG, or WebP image data.")]
    [Authorize(Policy = McpAuthorization.ProfileWrite)]
    public static async Task<ProfileImageReference> UpdateAsync(
        [Description("Base64-encoded image bytes, at most 4 MiB decoded.")] string imageBase64,
        [Description("The image MIME type, such as image/png.")] string contentType,
        IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken)
    {
        if (contentType is not ("image/jpeg" or "image/png" or "image/webp"))
        {
            throw new McpException("Use a supported image MIME type.");
        }
        if (string.IsNullOrWhiteSpace(imageBase64)
            || imageBase64.Length > (ProfileImagePolicy.MaxUploadBytes + 2) / 3 * 4
            || !Base64.IsValid(imageBase64, out var size)
            || size == 0 || size > ProfileImagePolicy.MaxUploadBytes)
        {
            throw new McpException("Supply valid Base64 image data, at most 4 MiB decoded.");
        }

        using var stream = new MemoryStream(Convert.FromBase64String(imageBase64), writable: false);
        var response = await backend.UpdateProfileImageAsync(
            McpToolResults.AccountId(context), stream, contentType, cancellationToken);
        McpToolResults.EnsureSuccess(response.StatusCode);
        return response.Value ?? throw new McpException("SSO did not return the updated image.");
    }

    [McpServerTool(Name = "delete_my_profile_image", Destructive = true)]
    [Description("Remove your current profile image.")]
    [Authorize(Policy = McpAuthorization.ProfileWrite)]
    public static async Task<string> DeleteAsync(
        IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken) =>
        McpToolResults.Success(await backend.DeleteProfileImageAsync(
            McpToolResults.AccountId(context), cancellationToken));
}
