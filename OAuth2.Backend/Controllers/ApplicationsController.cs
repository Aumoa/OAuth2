using Microsoft.AspNetCore.Mvc;
using OAuth2.Data;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Repositories;

namespace OAuth2.Controllers;

[ApiController]
[Route("api/v1/applications")]
public sealed class ApplicationsController(IApplications applications) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> CreateAsync(
        [FromQuery] ApplicationActor actor,
        [FromBody] CreateApplicationForm form,
        CancellationToken cancellationToken)
    {
        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var application = await applications.AddApplicationAsync(
            form.ClientId.Trim(),
            actor,
            form.Name.Trim(),
            form.ApplicationType,
            cancellationToken);
        if (application is null)
        {
            return Conflict();
        }

        return CreatedAtAction(
            "GetOwnedApplication",
            new { id = application.Id, actor.ActorAccountId, actor.OrganizationId },
            ToSummary(application));
    }

    [HttpGet]
    public async Task<IActionResult> GetOwnedApplicationsAsync(
        [FromQuery] ApplicationActor actor,
        [FromQuery] string? clientId,
        CancellationToken cancellationToken)
    {
        if (Request.Query.ContainsKey(nameof(clientId)))
        {
            return clientId is null
                ? BadRequest()
                : await GetOwnedApplicationAsync(clientId, actor, cancellationToken);
        }

        var ownedApplications = await applications.GetOwnedApplicationsAsync(
            actor,
            cancellationToken);
        return Ok(ownedApplications
            .Select(ToSummary)
            .ToArray());
    }

    [HttpGet("{**id}")]
    public async Task<IActionResult> GetOwnedApplicationAsync(
        [FromRoute] string id,
        [FromQuery] ApplicationActor actor,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return BadRequest();
        }

        var configuration = await applications.GetOwnedApplicationAsync(
            id,
            actor,
            cancellationToken);
        return configuration is null ? NotFound() : Ok(ToDetails(configuration));
    }

    [HttpPut("{**id}")]
    public async Task<IActionResult> UpdateAsync(
        [FromRoute] string id,
        [FromQuery] ApplicationActor actor,
        [FromBody] UpdateApplicationForm form,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return BadRequest();
        }

        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var configuration = await applications.GetOwnedApplicationAsync(
            id,
            actor,
            cancellationToken);
        if (configuration is null)
        {
            return NotFound();
        }

        if (form.RedirectUris.Any(value =>
            !OidcRedirectUriPolicy.IsValidRegistration(
                value.Trim(),
                configuration.Application.ApplicationType)))
        {
            return BadRequest(
                "body.redirectUris contains a URI unsupported for the application type");
        }

        var updated = await applications.UpdateApplicationAsync(
            id,
            actor,
            form.RedirectUris.Select(static value => value.Trim()).ToArray(),
            form.AllowedScopes.Select(static value => value.Trim()).ToArray(),
            form.GroupClaimMapping,
            cancellationToken);
        return updated ? NoContent() : NotFound();
    }

    [HttpPatch]
    public async Task<IActionResult> PatchAsync(
        [FromQuery] string clientId,
        [FromQuery] ApplicationActor actor,
        [FromBody] PatchApplicationForm form,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return BadRequest();
        }

        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var status = await applications.PatchApplicationAsync(clientId, actor, form, cancellationToken);
        return status switch
        {
            ApplicationSettingsPatchStatus.Updated => NoContent(),
            ApplicationSettingsPatchStatus.NotFound => NotFound(),
            ApplicationSettingsPatchStatus.RedirectUriUnsupportedForApplicationType =>
                BadRequest("body.redirectUris contains a URI unsupported for the application type"),
            ApplicationSettingsPatchStatus.GroupClaimScopeRequired =>
                BadRequest("body.groupClaimMapping requires the groups or organization scope"),
            _ => throw new InvalidOperationException($"Unexpected application settings patch status: {status}")
        };
    }

    [HttpDelete]
    public Task<IActionResult> DeleteByClientIdAsync(
        [FromQuery] string clientId,
        [FromQuery] ApplicationActor actor,
        CancellationToken cancellationToken) =>
        DeleteAsync(clientId, actor, cancellationToken);

    [HttpDelete("{**id}")]
    public async Task<IActionResult> DeleteAsync(
        [FromRoute] string id,
        [FromQuery] ApplicationActor actor,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return BadRequest();
        }

        return await applications.DeleteApplicationAsync(id, actor, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    private static ApplicationSummary ToSummary(OAuthApplication application) =>
        new()
        {
            Id = application.Id,
            Name = application.Name,
            ApplicationType = application.ApplicationType,
            CreatedAt = application.CreatedAt
        };

    private static ApplicationDetails ToDetails(OAuthApplicationConfiguration configuration) =>
        new()
        {
            Id = configuration.Application.Id,
            Name = configuration.Application.Name,
            ApplicationType = configuration.Application.ApplicationType,
            RequiresSecret = configuration.Application.RequiresSecret,
            CreatedAt = configuration.Application.CreatedAt,
            RedirectUris = configuration.RedirectUris,
            AllowedScopes = configuration.AllowedScopes,
            GroupClaimMapping = configuration.AllowedScopes.Contains(
                    OidcScopePolicy.GroupsScope,
                    StringComparer.Ordinal)
                || configuration.AllowedScopes.Contains(
                    OidcScopePolicy.OrganizationScope,
                    StringComparer.Ordinal)
                ? configuration.GroupClaimMapping
                : null
        };
}
