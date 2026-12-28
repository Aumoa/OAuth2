using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OAuth2.Data;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Services;

namespace OAuth2.Mcp;

[McpServerToolType]
internal sealed class McpApplicationSecretTools
{
    private static readonly JsonSerializerOptions s_Json = new(JsonSerializerDefaults.Web);

    [McpServerTool(Name = "list_application_secrets", ReadOnly = true)]
    [Description("List the active client secret identifiers and prefixes for an accessible application.")]
    [Authorize(Policy = McpAuthorization.SecretsRead)]
    public static async Task<JsonElement> ListAsync(
        string clientId, IBackendClient backend, IHttpContextAccessor context, CancellationToken cancellationToken,
        string? organizationId = null) =>
        McpToolResults.Json(await backend.GetApplicationSecretsAsync(
            new ApplicationActor(McpToolResults.AccountId(context), ValidateOrganization(organizationId)),
            McpToolResults.RequiredId(clientId), cancellationToken));

    [McpServerTool(Name = "create_application_secret", Destructive = false)]
    [Description("Request a new client secret. Open the returned SSO page as the same user to confirm issuance and view the secret once.")]
    [Authorize(Policy = McpAuthorization.SecretsWrite)]
    public static async Task<SecretRequest> CreateAsync(
        string clientId, IBackendClient backend, IHttpContextAccessor context, McpSecretRequests requests,
        IOptions<OidcProviderOptions> options, CancellationToken cancellationToken, string? organizationId = null)
    {
        var accountId = McpToolResults.AccountId(context);
        organizationId = ValidateOrganization(organizationId);
        var actor = new ApplicationActor(accountId, organizationId);
        clientId = McpToolResults.RequiredId(clientId);
        var application = McpToolResults.Json(await backend.GetOwnedApplicationAsync(actor, clientId, cancellationToken))
            .Deserialize<ApplicationDetails>(s_Json);
        if (application?.ApplicationType != OAuthApplicationTypes.Web)
        {
            throw new McpException("Client secrets can be issued for web applications.");
        }
        if (organizationId is not null)
        {
            var organization = McpToolResults.Json(await backend.GetOrganizationAsync(
                    accountId, McpToolResults.RouteId(organizationId), cancellationToken))
                .Deserialize<OrganizationSummary>(s_Json);
            if (!OrganizationRoles.CanManageApplications(organization?.Role))
            {
                throw new McpException("You do not have permission to issue an application secret.");
            }
        }

        var requestId = await requests.CreateAsync(
            accountId, new McpSecretRequests.Target(clientId, organizationId), cancellationToken);
        OidcEndpointUris.TryNormalizeIssuer(options.Value.Issuer, out var issuer);
        return new SecretRequest("pending_browser_confirmation",
            $"{issuer}{McpSecretRequests.BrowserPath}/{requestId:N}", (int)McpSecretRequests.Lifetime.TotalSeconds);
    }

    [McpServerTool(Name = "revoke_application_secret", Destructive = true)]
    [Description("Revoke an active client secret. Services using that secret must switch credentials first.")]
    [Authorize(Policy = McpAuthorization.SecretsWrite)]
    public static async Task<string> RevokeAsync(
        string clientId, long secretId, IBackendClient backend, IHttpContextAccessor context,
        CancellationToken cancellationToken, string? organizationId = null)
    {
        if (secretId <= 0)
        {
            throw new McpException("Supply a valid secret ID from the application's secret list.");
        }
        return McpToolResults.Success(await backend.DeleteApplicationSecretAsync(
            new ApplicationActor(McpToolResults.AccountId(context), ValidateOrganization(organizationId)),
            McpToolResults.RequiredId(clientId), secretId, cancellationToken));
    }

    private static string? ValidateOrganization(string? organizationId) =>
        organizationId is null ? null : McpToolResults.RouteId(organizationId);

    public sealed record SecretRequest(string Status, string ConfirmationUrl, int ExpiresInSeconds);
}
