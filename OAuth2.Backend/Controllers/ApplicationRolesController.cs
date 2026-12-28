using Microsoft.AspNetCore.Mvc;
using OAuth2.Data;
using OAuth2.DataTransfer;
using OAuth2.Repositories;

namespace OAuth2.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/applications/{clientId}/roles")]
public sealed class ApplicationRolesController(IApplicationRoles applicationRoles) : ControllerBase
{
    [HttpGet]
    [HttpGet("/api/v1/application-roles")]
    public async Task<IActionResult> GetAsync(
        [FromRoute] string? clientId,
        [FromQuery(Name = "clientId")] string? queryClientId,
        [FromQuery] ApplicationActor actor,
        CancellationToken cancellationToken)
    {
        clientId ??= queryClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return BadRequest();
        }

        var roles = await applicationRoles.GetRolesAsync(
            clientId,
            actor,
            cancellationToken);
        return roles is null
            ? NotFound()
            : Ok(roles.Select(static entry => ToSummary(entry.Role, entry.MemberCount)).ToArray());
    }

    [HttpPost]
    [HttpPost("/api/v1/application-roles")]
    public async Task<IActionResult> CreateAsync(
        [FromRoute] string? clientId,
        [FromQuery(Name = "clientId")] string? queryClientId,
        [FromQuery] ApplicationActor actor,
        [FromBody] CreateApplicationRoleForm form,
        CancellationToken cancellationToken)
    {
        clientId ??= queryClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return BadRequest();
        }

        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var result = await applicationRoles.AddRoleAsync(
            clientId,
            actor,
            form.Id.Trim(),
            form.Name.Trim(),
            cancellationToken);
        return result.Status switch
        {
            ApplicationRoleMutationStatus.Succeeded => Created(
                $"/api/v1/applications/{Uri.EscapeDataString(clientId)}/roles/{Uri.EscapeDataString(result.Role!.Id)}",
                ToSummary(result.Role, 0)),
            ApplicationRoleMutationStatus.ApplicationNotFound => NotFound(),
            ApplicationRoleMutationStatus.RoleExists => Conflict(),
            ApplicationRoleMutationStatus.RoleLimitReached => Conflict(
                "The application role limit has been reached."),
            _ => throw new InvalidOperationException(
                $"Unexpected application role mutation status: {result.Status}")
        };
    }

    [HttpDelete("{roleId}")]
    [HttpDelete("/api/v1/application-roles")]
    public async Task<IActionResult> DeleteAsync(
        [FromRoute] string? clientId,
        [FromQuery(Name = "clientId")] string? queryClientId,
        [FromRoute] string? roleId,
        [FromQuery(Name = "roleId")] string? queryRoleId,
        [FromQuery] ApplicationActor actor,
        CancellationToken cancellationToken)
    {
        clientId ??= queryClientId;
        roleId ??= queryRoleId;
        if (string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(roleId))
        {
            return BadRequest();
        }

        return MutationResult(await applicationRoles.DeleteRoleAsync(
            clientId,
            actor,
            roleId,
            cancellationToken));
    }

    [HttpGet("{roleId}/members")]
    [HttpGet("/api/v1/application-roles/members")]
    public async Task<IActionResult> GetMembersAsync(
        [FromRoute] string? clientId,
        [FromQuery(Name = "clientId")] string? queryClientId,
        [FromRoute] string? roleId,
        [FromQuery(Name = "roleId")] string? queryRoleId,
        [FromQuery] ApplicationActor actor,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = ApplicationRoleMemberPage.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        clientId ??= queryClientId;
        roleId ??= queryRoleId;
        if (string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(roleId)
            || page <= 0
            || pageSize <= 0
            || pageSize > ApplicationRoleMemberPage.MaxPageSize)
        {
            return BadRequest();
        }

        var result = await applicationRoles.GetMembersAsync(
            clientId,
            actor,
            roleId,
            page,
            pageSize,
            cancellationToken);
        if (!result.HasValue)
        {
            return NotFound();
        }

        return Ok(new ApplicationRoleMemberPage
        {
            Items = result.Value.Items.Select(ToSummary).ToArray(),
            Page = page,
            PageSize = pageSize,
            TotalCount = result.Value.TotalCount
        });
    }

    [HttpPost("{roleId}/members")]
    [HttpPost("/api/v1/application-roles/members")]
    public async Task<IActionResult> AddMemberAsync(
        [FromRoute] string? clientId,
        [FromQuery(Name = "clientId")] string? queryClientId,
        [FromRoute] string? roleId,
        [FromQuery(Name = "roleId")] string? queryRoleId,
        [FromQuery] ApplicationActor actor,
        [FromBody] AddApplicationRoleMemberForm form,
        CancellationToken cancellationToken)
    {
        clientId ??= queryClientId;
        roleId ??= queryRoleId;
        if (string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(roleId))
        {
            return BadRequest();
        }

        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var status = await applicationRoles.AddMemberAsync(
            clientId,
            actor,
            roleId,
            form.AccountId.Trim(),
            cancellationToken);
        return status switch
        {
            ApplicationRoleMutationStatus.Succeeded => NoContent(),
            ApplicationRoleMutationStatus.AlreadyAssigned => Conflict(),
            ApplicationRoleMutationStatus.ApplicationNotFound
                or ApplicationRoleMutationStatus.RoleNotFound
                or ApplicationRoleMutationStatus.AccountNotFound => NotFound(),
            _ => throw new InvalidOperationException(
                $"Unexpected application role mutation status: {status}")
        };
    }

    [HttpDelete("{roleId}/members/{accountId}")]
    [HttpDelete("/api/v1/application-roles/members")]
    public async Task<IActionResult> DeleteMemberAsync(
        [FromRoute] string? clientId,
        [FromQuery(Name = "clientId")] string? queryClientId,
        [FromRoute] string? roleId,
        [FromQuery(Name = "roleId")] string? queryRoleId,
        [FromRoute] string? accountId,
        [FromQuery] string? memberAccountId,
        [FromQuery] ApplicationActor actor,
        CancellationToken cancellationToken)
    {
        clientId ??= queryClientId;
        roleId ??= queryRoleId;
        accountId ??= memberAccountId;
        if (string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(roleId)
            || string.IsNullOrWhiteSpace(accountId))
        {
            return BadRequest();
        }

        return MutationResult(await applicationRoles.DeleteMemberAsync(
            clientId,
            actor,
            roleId,
            accountId,
            cancellationToken));
    }

    private IActionResult MutationResult(ApplicationRoleMutationStatus status) => status switch
    {
        ApplicationRoleMutationStatus.Succeeded => NoContent(),
        ApplicationRoleMutationStatus.ApplicationNotFound
            or ApplicationRoleMutationStatus.RoleNotFound
            or ApplicationRoleMutationStatus.AccountNotFound => NotFound(),
        _ => throw new InvalidOperationException(
            $"Unexpected application role mutation status: {status}")
    };

    private static ApplicationRoleSummary ToSummary(
        OAuthApplicationRole role,
        long memberCount) => new()
    {
        Id = role.Id,
        Name = role.Name,
        MemberCount = memberCount,
        CreatedAt = role.CreatedAt
    };

    private static ApplicationRoleMemberSummary ToSummary(
        OAuthApplicationRoleMember member) => new()
    {
        AccountId = member.AccountId,
        Name = member.Name,
        Email = member.Email,
        AssignedAt = member.AssignedAt
    };
}
