using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Mcp;

[McpServerToolType]
internal sealed class McpOrganizationTools
{
    [McpServerTool(Name = "list_my_organizations", ReadOnly = true)]
    [Description("List organizations the authenticated user belongs to.")]
    [Authorize(Policy = McpAuthorization.OrganizationsRead)]
    public static async Task<JsonElement> ListOrganizationsAsync(
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var response = await backend.GetOrganizationsAsync(
            McpToolResults.AccountId(context),
            cancellationToken);
        return McpToolResults.Json(response);
    }

    [McpServerTool(Name = "get_organization", ReadOnly = true)]
    [Description("Get an organization the authenticated user belongs to.")]
    [Authorize(Policy = McpAuthorization.OrganizationsRead)]
    public static async Task<JsonElement> GetOrganizationAsync(
        [Description("The organization ID.")] string organizationId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var response = await backend.GetOrganizationAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            cancellationToken);
        return McpToolResults.Json(response);
    }

    [McpServerTool(Name = "create_organization", Destructive = false)]
    [Description("Create an organization owned by the authenticated user.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<JsonElement> CreateOrganizationAsync(
        [Description("The new organization ID using lowercase letters, digits, or single hyphens between them.")] string organizationId,
        [Description("The organization display name.")] string name,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var form = new CreateOrganizationForm { Id = organizationId, Name = name };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        var response = await backend.CreateOrganizationAsync(
            McpToolResults.AccountId(context),
            form,
            cancellationToken);
        return McpToolResults.Json(response);
    }

    [McpServerTool(Name = "delete_organization", Destructive = true)]
    [Description("Permanently delete an organization. Only its owner can delete it.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<string> DeleteOrganizationAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The exact current organization display name to confirm deletion.")] string name,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var form = new DeleteOrganizationForm { Name = name };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        var response = await backend.DeleteOrganizationAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            form,
            cancellationToken);
        return McpToolResults.Success(response);
    }

    [McpServerTool(Name = "transfer_organization_ownership", Destructive = true)]
    [Description("Transfer ownership of an organization the authenticated user owns to another existing member.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<string> TransferOrganizationOwnershipAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The account ID of the organization member who will become the owner.")] string newOwnerAccountId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var form = new TransferOrganizationOwnershipForm { AccountId = newOwnerAccountId };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        var response = await backend.TransferOrganizationOwnershipAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            form,
            cancellationToken);
        return McpToolResults.Success(response);
    }

    [McpServerTool(Name = "list_organization_members", ReadOnly = true)]
    [Description("List a page of members in an organization the authenticated user belongs to.")]
    [Authorize(Policy = McpAuthorization.OrganizationsRead)]
    public static async Task<JsonElement> ListOrganizationMembersAsync(
        [Description("The organization ID.")] string organizationId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description("The page number, starting at 1.")] int page = 1,
        [Description("The number of records per page.")] int pageSize = OrganizationMemberPage.DefaultPageSize)
    {
        VerifyPage(page, pageSize);
        var response = await backend.GetOrganizationMembersAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            page,
            pageSize,
            cancellationToken);
        return McpToolResults.Json(response);
    }

    [McpServerTool(Name = "add_organization_member", Destructive = false)]
    [Description("Add an account to an organization with the specified role.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<string> AddOrganizationMemberAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The account ID of the person to add.")] string memberAccountId,
        [Description("The role to assign, either admin or member.")] string role,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var form = new AddOrganizationMemberForm { AccountId = memberAccountId, Role = role };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        var response = await backend.AddOrganizationMemberAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            form,
            cancellationToken);
        return McpToolResults.Success(response);
    }

    [McpServerTool(Name = "update_organization_member_role", Destructive = true)]
    [Description("Change the role of an existing organization member.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<string> UpdateOrganizationMemberRoleAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The account ID of the member whose role will change.")] string memberAccountId,
        [Description("The new role, either admin or member.")] string role,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var form = new UpdateOrganizationMemberForm { Role = role };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        var response = await backend.UpdateOrganizationMemberAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            McpToolResults.RequiredId(memberAccountId),
            form,
            cancellationToken);
        return McpToolResults.Success(response);
    }

    [McpServerTool(Name = "remove_organization_member", Destructive = true)]
    [Description("Remove an existing member from an organization.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<string> RemoveOrganizationMemberAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The account ID of the member to remove.")] string memberAccountId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var response = await backend.DeleteOrganizationMemberAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            McpToolResults.RequiredId(memberAccountId),
            cancellationToken);
        return McpToolResults.Success(response);
    }

    [McpServerTool(Name = "list_organization_groups", ReadOnly = true)]
    [Description("List groups in an organization the authenticated user belongs to.")]
    [Authorize(Policy = McpAuthorization.OrganizationsRead)]
    public static async Task<JsonElement> ListOrganizationGroupsAsync(
        [Description("The organization ID.")] string organizationId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var response = await backend.GetOrganizationGroupsAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            cancellationToken);
        return McpToolResults.Json(response);
    }

    [McpServerTool(Name = "get_organization_group", ReadOnly = true)]
    [Description("Get a group in an organization the authenticated user belongs to.")]
    [Authorize(Policy = McpAuthorization.OrganizationsRead)]
    public static async Task<JsonElement> GetOrganizationGroupAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The group ID within the organization.")] string groupId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var response = await backend.GetOrganizationGroupAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            McpToolResults.RouteId(groupId),
            cancellationToken);
        return McpToolResults.Json(response);
    }

    [McpServerTool(Name = "create_organization_group", Destructive = false)]
    [Description("Create a group in an organization.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<JsonElement> CreateOrganizationGroupAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The new group ID using lowercase letters, digits, or single hyphens between them.")] string groupId,
        [Description("The group display name.")] string name,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var form = new CreateOrganizationGroupForm { Id = groupId, Name = name };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        var response = await backend.CreateOrganizationGroupAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            form,
            cancellationToken);
        return McpToolResults.Json(response);
    }

    [McpServerTool(Name = "list_organization_group_members", ReadOnly = true)]
    [Description("List a page of members in an organization group.")]
    [Authorize(Policy = McpAuthorization.OrganizationsRead)]
    public static async Task<JsonElement> ListOrganizationGroupMembersAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The group ID within the organization.")] string groupId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken,
        [Description("The page number, starting at 1.")] int page = 1,
        [Description("The number of records per page.")] int pageSize = OrganizationMemberPage.DefaultPageSize)
    {
        VerifyPage(page, pageSize);
        var response = await backend.GetOrganizationGroupMembersAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            McpToolResults.RouteId(groupId),
            page,
            pageSize,
            cancellationToken);
        return McpToolResults.Json(response);
    }

    [McpServerTool(Name = "add_organization_group_member", Destructive = false)]
    [Description("Add an existing organization member to a group in that organization.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<string> AddOrganizationGroupMemberAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The group ID within the organization.")] string groupId,
        [Description("The account ID of the organization member to add.")] string memberAccountId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var form = new AddOrganizationGroupMemberForm { AccountId = memberAccountId };
        if (!form.Verify(out var error))
        {
            throw new McpException(error);
        }

        var response = await backend.AddOrganizationGroupMemberAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            McpToolResults.RouteId(groupId),
            form,
            cancellationToken);
        return McpToolResults.Success(response);
    }

    [McpServerTool(Name = "remove_organization_group_member", Destructive = true)]
    [Description("Remove an existing member from an organization group.")]
    [Authorize(Policy = McpAuthorization.OrganizationsWrite)]
    public static async Task<string> RemoveOrganizationGroupMemberAsync(
        [Description("The organization ID.")] string organizationId,
        [Description("The group ID within the organization.")] string groupId,
        [Description("The account ID of the group member to remove.")] string memberAccountId,
        IBackendClient backend,
        IHttpContextAccessor context,
        CancellationToken cancellationToken)
    {
        var response = await backend.DeleteOrganizationGroupMemberAsync(
            McpToolResults.AccountId(context),
            McpToolResults.RouteId(organizationId),
            McpToolResults.RouteId(groupId),
            McpToolResults.RequiredId(memberAccountId),
            cancellationToken);
        return McpToolResults.Success(response);
    }

    private static void VerifyPage(int page, int pageSize)
    {
        if (page <= 0 || pageSize <= 0 || pageSize > OrganizationMemberPage.MaxPageSize)
        {
            throw new McpException($"Page must be at least 1 and pageSize must be between 1 and {OrganizationMemberPage.MaxPageSize}.");
        }
    }
}
