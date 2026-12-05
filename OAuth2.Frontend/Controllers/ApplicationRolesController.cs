using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OAuth2.DataTransfer;
using OAuth2.Services;
using BffSessionOptions = OAuth2.Options.SessionOptions;

namespace OAuth2.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/applications/{clientId}/roles")]
public sealed class ApplicationRolesController(
    ISessionsRepository sessions,
    IBackendClient backend,
    IOptions<BffSessionOptions> sessionOptions)
    : OwnedApplicationsControllerBase(sessions, backend, sessionOptions)
{
    [HttpGet]
    public async Task<IActionResult> GetAsync(
        [FromRoute] string clientId,
        [FromQuery] string? organizationId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return BadRequest();
        }

        var actor = await GetApplicationActorAsync(organizationId, cancellationToken);
        if (actor is null)
        {
            return Unauthorized();
        }

        return FromBackend(await Backend.GetApplicationRolesAsync(
            actor,
            clientId,
            cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> CreateAsync(
        [FromRoute] string clientId,
        [FromQuery] string? organizationId,
        [FromBody] CreateApplicationRoleForm form,
        CancellationToken cancellationToken)
    {
        if (!BrowserActionRequest.IsValid(Request))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrWhiteSpace(clientId))
        {
            return BadRequest();
        }

        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var actor = await GetApplicationActorAsync(organizationId, cancellationToken);
        if (actor is null)
        {
            return Unauthorized();
        }

        return FromBackend(await Backend.CreateApplicationRoleAsync(
            actor,
            clientId,
            form,
            cancellationToken));
    }

    [HttpDelete("{roleId}")]
    public async Task<IActionResult> DeleteAsync(
        [FromRoute] string clientId,
        [FromRoute] string roleId,
        [FromQuery] string? organizationId,
        CancellationToken cancellationToken)
    {
        if (!BrowserActionRequest.IsValid(Request))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(roleId))
        {
            return BadRequest();
        }

        var actor = await GetApplicationActorAsync(organizationId, cancellationToken);
        if (actor is null)
        {
            return Unauthorized();
        }

        return FromBackend(await Backend.DeleteApplicationRoleAsync(
            actor,
            clientId,
            roleId,
            cancellationToken));
    }

    [HttpGet("{roleId}/members")]
    public async Task<IActionResult> GetMembersAsync(
        [FromRoute] string clientId,
        [FromRoute] string roleId,
        [FromQuery] string? organizationId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = ApplicationRoleMemberPage.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(roleId)
            || page <= 0
            || pageSize <= 0
            || pageSize > ApplicationRoleMemberPage.MaxPageSize)
        {
            return BadRequest();
        }

        var actor = await GetApplicationActorAsync(organizationId, cancellationToken);
        if (actor is null)
        {
            return Unauthorized();
        }

        return FromBackend(await Backend.GetApplicationRoleMembersAsync(
            actor,
            clientId,
            roleId,
            page,
            pageSize,
            cancellationToken));
    }

    [HttpPost("{roleId}/members")]
    public async Task<IActionResult> AddMemberAsync(
        [FromRoute] string clientId,
        [FromRoute] string roleId,
        [FromQuery] string? organizationId,
        [FromBody] AddApplicationRoleMemberForm form,
        CancellationToken cancellationToken)
    {
        if (!BrowserActionRequest.IsValid(Request))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(roleId))
        {
            return BadRequest();
        }

        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var actor = await GetApplicationActorAsync(organizationId, cancellationToken);
        if (actor is null)
        {
            return Unauthorized();
        }

        return FromBackend(await Backend.AddApplicationRoleMemberAsync(
            actor,
            clientId,
            roleId,
            form,
            cancellationToken));
    }

    [HttpDelete("{roleId}/members/{accountId}")]
    public async Task<IActionResult> DeleteMemberAsync(
        [FromRoute] string clientId,
        [FromRoute] string roleId,
        [FromRoute] string accountId,
        [FromQuery] string? organizationId,
        CancellationToken cancellationToken)
    {
        if (!BrowserActionRequest.IsValid(Request))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(roleId)
            || string.IsNullOrWhiteSpace(accountId))
        {
            return BadRequest();
        }

        var actor = await GetApplicationActorAsync(organizationId, cancellationToken);
        if (actor is null)
        {
            return Unauthorized();
        }

        return FromBackend(await Backend.DeleteApplicationRoleMemberAsync(
            actor,
            clientId,
            roleId,
            accountId,
            cancellationToken));
    }
}
