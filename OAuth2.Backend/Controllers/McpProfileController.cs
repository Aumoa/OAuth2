using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Repositories;
using OAuth2.Services;

namespace OAuth2.Controllers;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/v1/mcp/profile")]
public sealed class McpProfileController(
    OidcTokenIssuer tokenIssuer,
    IOptions<OidcProviderOptions> options,
    IAuthorizationCodes authorizationCodes,
    IApplications applications,
    IAccounts accounts,
    IAccountProfiles profiles) : ControllerBase
{
    [HttpPost("identity")]
    public async Task<IActionResult> ResolveIdentityAsync(
        [FromBody] OidcAccessTokenRequest request, CancellationToken cancellationToken)
    {
        var configuration = options.Value;
        if (!McpAuthorization.IsEnabled(configuration))
        {
            return NotFound();
        }

        if (!tokenIssuer.TryValidateMcpToken(request.Token, out var claims)
            || claims is null
            || ReadClaim(claims, "jti") is not { Length: > 0 } tokenId
            || ReadClaim(claims, "sub") is not { Length: > 0 } subject
            || ReadClaim(claims, "scope") is not { Length: > 0 } scope
            || await authorizationCodes.IsAccessTokenRevokedAsync(tokenId, cancellationToken)
            || await applications.GetApplicationAsync(configuration.McpClientId!, cancellationToken) is null)
        {
            return Unauthorized();
        }

        var accountId = await accounts.GetVerifiedAccountIdBySubjectAsync(subject, cancellationToken);
        return accountId is null ? Unauthorized() : Ok(new McpProfileIdentity(accountId, scope));
    }

    [HttpPut("nickname")]
    public async Task<IActionResult> UpdateNicknameAsync(
        [FromQuery] string accountId, [FromBody] string nickname, CancellationToken cancellationToken)
    {
        if (!McpAuthorization.IsEnabled(options.Value))
        {
            return NotFound();
        }
        if (nickname.Trim().Length > UpdateAccountProfileForm.NicknameMaxLength)
        {
            return BadRequest();
        }

        var result = await profiles.UpdateNicknameAsync(accountId, nickname, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPatch]
    public async Task<IActionResult> PatchAsync(
        [FromQuery] string accountId, [FromBody] PatchAccountProfileForm form, CancellationToken cancellationToken)
    {
        if (!McpAuthorization.IsEnabled(options.Value))
        {
            return NotFound();
        }
        if (!form.Verify(out var error))
        {
            return BadRequest(error);
        }

        var result = await profiles.PatchAsync(accountId, form, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    private static string? ReadClaim(Dictionary<string, JsonElement> claims, string name) =>
        claims.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
