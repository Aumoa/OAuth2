using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OAuth2.DataTransfer;
using OAuth2.Mcp;
using OAuth2.OpenId;
using OAuth2.Services;
using BffSessionOptions = OAuth2.Options.SessionOptions;

namespace OAuth2.Controllers;

[Route(McpSecretRequests.BrowserPath)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class McpSecretRequestsController(
    ISessionsRepository sessions, IBackendClient backend, IOptions<BffSessionOptions> sessionOptions,
    IOptions<OidcProviderOptions> oidc) : BackendProxyControllerBase
{
    private static readonly JsonSerializerOptions s_Json = new(JsonSerializerDefaults.Web);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> ShowAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!McpAuthorization.IsEnabled(oidc.Value))
        {
            return NotFound();
        }
        var accountId = await GetCurrentAccountIdAsync(sessions, sessionOptions.Value.CookieName, cancellationToken);
        if (accountId is null)
        {
            return Page("Sign in to continue",
                """<p><a href="/api/v1/auth/login">Sign in to SSO</a> with the account that requested the secret, then reopen this page.</p>""",
                StatusCodes.Status401Unauthorized);
        }

        var requests = HttpContext.RequestServices.GetRequiredService<McpSecretRequests>();
        var target = await requests.ReadAsync(accountId, id, consume: false, cancellationToken);
        if (target is null)
        {
            return NotFound();
        }
        return Page("Create client secret", $$"""
            <p>Issue a new secret for <code>{{WebUtility.HtmlEncode(target.ClientId)}}</code>.</p>
            <button type="button" id="confirm-secret">Create secret</button>
            <p id="secret-status" role="status"></p>
            <pre id="secret-value"></pre>
            <script>
              const confirm = document.querySelector('#confirm-secret');
              const status = document.querySelector('#secret-status');
              confirm.addEventListener('click', async () => {
                confirm.disabled = true;
                try {
                  const response = await fetch(location.pathname, {
                    method: 'POST',
                    credentials: 'same-origin',
                    headers: { 'X-OAuth2-Action': '1' }
                  });
                  if (!response.ok) throw new Error('Request failed');
                  const result = await response.json();
                  document.querySelector('#secret-value').textContent = result.secret;
                  status.textContent = 'Copy this value into the application\'s secret store. It is displayed only once.';
                } catch {
                  status.textContent = 'SSO could not issue a secret for this request.';
                }
              }, { once: true });
            </script>
            """);
    }

    [HttpPost("{id:guid}")]
    public async Task<IActionResult> ConfirmAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!McpAuthorization.IsEnabled(oidc.Value))
        {
            return NotFound();
        }
        if (!BrowserActionRequest.IsValid(Request))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        var accountId = await GetCurrentAccountIdAsync(sessions, sessionOptions.Value.CookieName, cancellationToken);
        if (accountId is null)
        {
            return Unauthorized();
        }

        var requests = HttpContext.RequestServices.GetRequiredService<McpSecretRequests>();
        var target = await requests.ReadAsync(accountId, id, consume: true, cancellationToken);
        if (target is null)
        {
            return NotFound();
        }

        var response = await backend.CreateApplicationSecretAsync(
            new ApplicationActor(accountId, target.OrganizationId), target.ClientId, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Created || response.Content is null
            || JsonSerializer.Deserialize<CreatedApplicationSecret>(response.Content, s_Json) is not { } secret)
        {
            return Page("Client secret unavailable", "<p>SSO could not issue a secret for this request.</p>",
                (int)response.StatusCode >= 400 ? (int)response.StatusCode : StatusCodes.Status502BadGateway);
        }
        return Ok(new { secret.Id, secret.Secret });
    }

    private ContentResult Page(string title, string html, int status = StatusCodes.Status200OK)
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return new ContentResult
        {
            StatusCode = status,
            ContentType = "text/html; charset=utf-8",
            Content = $"""
                <!doctype html>
                <html lang="en">
                  <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>{title}</title></head>
                  <body><main><h1>{title}</h1>{html}</main></body>
                </html>
                """
        };
    }
}
