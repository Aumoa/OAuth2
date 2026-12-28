using Microsoft.AspNetCore.Authentication;
using ModelContextProtocol.AspNetCore;
using OAuth2.OpenId;

namespace OAuth2.Mcp;

internal static class SsoMcpExtensions
{
    public static void AddSsoMcp(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, McpProfileAuthenticationHandler>(
            McpProfileAuthenticationHandler.SchemeName, null);
        services.AddAuthorizationBuilder()
            .AddPolicy(McpProfileAuthenticationHandler.SchemeName, policy => policy
                .AddAuthenticationSchemes(McpProfileAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser())
            .AddPolicy(McpProfileAuthorization.ReadScope, policy => policy
                .RequireAuthenticatedUser().RequireClaim("scope", McpProfileAuthorization.ReadScope))
            .AddPolicy(McpProfileAuthorization.WriteScope, policy => policy
                .RequireAuthenticatedUser().RequireClaim("scope", McpProfileAuthorization.WriteScope));
        services.AddMcpServer()
            .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<McpProfileTools>()
            .AddAuthorizationFilters();
    }

    public static void UseSsoMcpOriginValidation(this WebApplication app, OidcProviderOptions options)
    {
        OidcEndpointUris.TryNormalizeIssuer(options.Issuer, out var issuer);
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == McpProfileAuthorization.ResourcePath
                && context.Request.Headers.TryGetValue("Origin", out var origin)
                && (origin.Count != 1 || origin[0] != issuer))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next(context);
        });
    }

    public static void UseSsoMcpScopeChallenge(this WebApplication app, OidcProviderOptions options)
    {
        OidcEndpointUris.TryNormalizeIssuer(options.Issuer, out var issuer);
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (request.Path == McpProfileAuthorization.ResourcePath
                && HttpMethods.IsPost(request.Method)
                && request.Headers["Mcp-Method"].ToString() == "tools/call")
            {
                var scope = request.Headers["Mcp-Name"].ToString() switch
                {
                    McpProfileTools.ReadToolName => McpProfileAuthorization.ReadScope,
                    McpProfileTools.WriteToolName => McpProfileAuthorization.WriteScope,
                    _ => null
                };
                if (scope is not null && !context.User.HasClaim("scope", scope))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.Headers.WWWAuthenticate =
                        $"Bearer error=\"insufficient_scope\", scope=\"openid {scope}\", resource_metadata=\"{issuer}{McpProfileAuthorization.MetadataPath}\"";
                    return;
                }
            }
            // The SDK checks the authorization policy on the actual tool, including clients without these headers.
            await next(context);
        });
    }

    public static void MapSsoMcp(this WebApplication app, OidcProviderOptions options)
    {
        OidcEndpointUris.TryNormalizeIssuer(options.Issuer, out var issuer);
        app.MapGet(McpProfileAuthorization.MetadataPath, () => Results.Json(new
        {
            resource = McpProfileAuthorization.Resource(issuer!),
            authorization_servers = new[] { issuer },
            scopes_supported = new[] { OidcScopePolicy.OpenIdScope, McpProfileAuthorization.ReadScope, McpProfileAuthorization.WriteScope },
            bearer_methods_supported = new[] { "header" }
        }));
        app.MapMcp(McpProfileAuthorization.ResourcePath)
            .RequireAuthorization(McpProfileAuthenticationHandler.SchemeName);
    }
}
