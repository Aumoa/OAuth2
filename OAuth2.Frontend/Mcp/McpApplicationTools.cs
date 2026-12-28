using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OAuth2.Data;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Mcp;

[McpServerToolType]
internal sealed class McpApplicationTools
{
    private const string OrganizationIdDescription =
        "The owning organization's ID. Omit for a personal application.";
    private const string ClientIdDescription =
        "The full client ID returned by list_applications or create_application.";
    private const string RoleIdDescription = "The application's role ID.";

    [McpServerTool(Name = "list_applications", ReadOnly = true)]
    [Description("List applications owned by the signed-in account or the specified organization.")]
    [Authorize(Policy = McpAuthorization.ApplicationsRead)]
    public static async Task<JsonElement> ListAsync(
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null)
    {
        return McpToolResults.Json(await backend.GetOwnedApplicationsAsync(
            GetActor(context, organizationId), cancellationToken));
    }

    [McpServerTool(Name = "get_application", ReadOnly = true)]
    [Description("Get an application's settings, including its redirect URIs and allowed scopes.")]
    [Authorize(Policy = McpAuthorization.ApplicationsRead)]
    public static async Task<JsonElement> GetAsync(
        [Description(ClientIdDescription)] string clientId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null)
    {
        return McpToolResults.Json(await backend.GetOwnedApplicationAsync(
            GetActor(context, organizationId), McpToolResults.RequiredId(clientId), cancellationToken));
    }

    [McpServerTool(Name = "create_application", Destructive = false)]
    [Description("Create an application and return its generated full client ID and summary.")]
    [Authorize(Policy = McpAuthorization.ApplicationsWrite)]
    public static async Task<JsonElement> CreateAsync(
        [Description("An application identifier unique within the owner. The service prefixes it to form the full client ID.")] string clientId,
        [Description("The application's display name.")] string name,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null,
        [Description("The application type: web, android, ios, or desktop.")] string applicationType = OAuthApplicationTypes.Web)
    {
        var form = new CreateApplicationForm
        {
            ClientId = clientId,
            Name = name,
            ApplicationType = applicationType
        };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        McpToolResults.RequiredId(form.ClientId.Trim());
        return McpToolResults.Json(await backend.CreateApplicationAsync(
            GetActor(context, organizationId), form, cancellationToken));
    }

    [McpServerTool(Name = "update_application")]
    [Description("Update an application's supplied settings. Omitted settings keep their current values.")]
    [Authorize(Policy = McpAuthorization.ApplicationsWrite)]
    public static async Task<string> UpdateAsync(
        [Description(ClientIdDescription)] string clientId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null,
        [Description("Replacement redirect URIs. Use an empty array to clear them.")] IReadOnlyList<string>? redirectUris = null,
        [Description("Replacement allowed scopes. Include openid.")] IReadOnlyList<string>? allowedScopes = null,
        [Description("A replacement mapping for groups or organization claims.")] GroupClaimMapping? groupClaimMapping = null,
        [Description("Reset the mapping to its default. Supply this without groupClaimMapping.")] bool clearGroupClaimMapping = false)
    {
        var form = new PatchApplicationForm
        {
            RedirectUris = redirectUris,
            AllowedScopes = allowedScopes,
            GroupClaimMapping = groupClaimMapping,
            ClearGroupClaimMapping = clearGroupClaimMapping
        };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        return McpToolResults.Success(await backend.PatchApplicationAsync(
            GetActor(context, organizationId), McpToolResults.RequiredId(clientId), form, cancellationToken));
    }

    [McpServerTool(Name = "delete_application")]
    [Description("Delete an application owned by the signed-in account or the specified organization.")]
    [Authorize(Policy = McpAuthorization.ApplicationsWrite)]
    public static async Task<string> DeleteAsync(
        [Description(ClientIdDescription)] string clientId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null)
    {
        return McpToolResults.Success(await backend.DeleteApplicationAsync(
            GetActor(context, organizationId), McpToolResults.RequiredId(clientId), cancellationToken));
    }

    [McpServerTool(Name = "list_application_roles", ReadOnly = true)]
    [Description("List an application's roles and their member counts.")]
    [Authorize(Policy = McpAuthorization.ApplicationsRead)]
    public static async Task<JsonElement> ListRolesAsync(
        [Description(ClientIdDescription)] string clientId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null)
    {
        return McpToolResults.Json(await backend.GetApplicationRolesAsync(
            GetActor(context, organizationId), McpToolResults.RequiredId(clientId), cancellationToken));
    }

    [McpServerTool(Name = "create_application_role", Destructive = false)]
    [Description("Create a role in an application.")]
    [Authorize(Policy = McpAuthorization.ApplicationsWrite)]
    public static async Task<JsonElement> CreateRoleAsync(
        [Description(ClientIdDescription)] string clientId,
        [Description("The role identifier, using lowercase letters and digits with optional . _ : or - separators.")] string roleId,
        [Description("The role's display name.")] string name,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null)
    {
        var form = new CreateApplicationRoleForm { Id = roleId, Name = name };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        return McpToolResults.Json(await backend.CreateApplicationRoleAsync(
            GetActor(context, organizationId), McpToolResults.RequiredId(clientId), form, cancellationToken));
    }

    [McpServerTool(Name = "delete_application_role")]
    [Description("Delete a role from an application.")]
    [Authorize(Policy = McpAuthorization.ApplicationsWrite)]
    public static async Task<string> DeleteRoleAsync(
        [Description(ClientIdDescription)] string clientId,
        [Description(RoleIdDescription)] string roleId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null)
    {
        return McpToolResults.Success(await backend.DeleteApplicationRoleAsync(
            GetActor(context, organizationId),
            McpToolResults.RequiredId(clientId),
            McpToolResults.RequiredId(roleId),
            cancellationToken));
    }

    [McpServerTool(Name = "list_application_role_members", ReadOnly = true)]
    [Description("List members assigned to an application role, with pagination.")]
    [Authorize(Policy = McpAuthorization.ApplicationsRead)]
    public static async Task<JsonElement> ListRoleMembersAsync(
        [Description(ClientIdDescription)] string clientId,
        [Description(RoleIdDescription)] string roleId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null,
        [Description("The page number, starting at 1.")] int page = 1,
        [Description("The number of members to return per page, from 1 to 100.")] int pageSize = ApplicationRoleMemberPage.DefaultPageSize)
    {
        if (page <= 0 || pageSize <= 0 || pageSize > ApplicationRoleMemberPage.MaxPageSize)
        {
            throw new McpException($"Page must be at least 1 and pageSize must be between 1 and {ApplicationRoleMemberPage.MaxPageSize}.");
        }

        return McpToolResults.Json(await backend.GetApplicationRoleMembersAsync(
            GetActor(context, organizationId),
            McpToolResults.RequiredId(clientId),
            McpToolResults.RequiredId(roleId),
            page,
            pageSize,
            cancellationToken));
    }

    [McpServerTool(Name = "add_application_role_member", Destructive = false)]
    [Description("Assign an account to an application role.")]
    [Authorize(Policy = McpAuthorization.ApplicationsWrite)]
    public static async Task<string> AddRoleMemberAsync(
        [Description(ClientIdDescription)] string clientId,
        [Description(RoleIdDescription)] string roleId,
        [Description("The account ID or email address of the member to assign.")] string accountId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null)
    {
        var form = new AddApplicationRoleMemberForm { AccountId = accountId };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        return McpToolResults.Success(await backend.AddApplicationRoleMemberAsync(
            GetActor(context, organizationId),
            McpToolResults.RequiredId(clientId),
            McpToolResults.RequiredId(roleId),
            form,
            cancellationToken));
    }

    [McpServerTool(Name = "remove_application_role_member")]
    [Description("Remove an account's assignment to an application role.")]
    [Authorize(Policy = McpAuthorization.ApplicationsWrite)]
    public static async Task<string> RemoveRoleMemberAsync(
        [Description(ClientIdDescription)] string clientId,
        [Description(RoleIdDescription)] string roleId,
        [Description("The member's account ID returned by list_application_role_members.")] string accountId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description(OrganizationIdDescription)] string? organizationId = null)
    {
        return McpToolResults.Success(await backend.DeleteApplicationRoleMemberAsync(
            GetActor(context, organizationId),
            McpToolResults.RequiredId(clientId),
            McpToolResults.RequiredId(roleId),
            McpToolResults.RequiredId(accountId),
            cancellationToken));
    }

    private static ApplicationActor GetActor(IHttpContextAccessor context, string? organizationId)
    {
        if (organizationId is not null && string.IsNullOrWhiteSpace(organizationId))
        {
            throw new McpException("organizationId must be a non-empty ID.");
        }

        return new ApplicationActor(McpToolResults.AccountId(context), organizationId);
    }
}
