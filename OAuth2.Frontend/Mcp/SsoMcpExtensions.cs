using System.Reflection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Server;
using OAuth2.Services;
using ModelContextProtocol.AspNetCore;
using OAuth2.OpenId;

namespace OAuth2.Mcp;

internal static class SsoMcpExtensions
{
    private static readonly Type[] s_ToolTypes =
    [
        typeof(McpProfileTools), typeof(McpProfileImageTools), typeof(McpApplicationTools),
        typeof(McpApplicationSecretTools), typeof(McpOrganizationTools), typeof(McpOfflineAccessTools)
    ];

    private static readonly IReadOnlyDictionary<string, string?> s_ToolScopes = s_ToolTypes
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
        .Where(method => method.IsDefined(typeof(McpServerToolAttribute)))
        .ToDictionary(method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name!,
            method => method.GetCustomAttribute<AuthorizeAttribute>()?.Policy, StringComparer.Ordinal);

    public static void AddSsoMcp(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped(provider => new McpSecretRequests(provider.GetRequiredService<RedisConnection>()));
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, McpProfileAuthenticationHandler>(
            McpProfileAuthenticationHandler.SchemeName, null);
        var authorization = services.AddAuthorizationBuilder()
            .AddPolicy(McpProfileAuthenticationHandler.SchemeName, policy => policy
                .AddAuthenticationSchemes(McpProfileAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser());
        foreach (var scope in McpAuthorization.ToolScopes)
        {
            authorization.AddPolicy(scope, policy => policy.RequireAuthenticatedUser().RequireClaim("scope", scope));
        }
        services.AddMcpServer()
            .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools(toolTypes: s_ToolTypes)
            .AddAuthorizationFilters();
    }

    public static void UseSsoMcpOriginValidation(this WebApplication app, OidcProviderOptions options)
    {
        OidcEndpointUris.TryNormalizeIssuer(options.Issuer, out var issuer);
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == McpAuthorization.ResourcePath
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
            if (request.Path == McpAuthorization.ResourcePath
                && HttpMethods.IsPost(request.Method)
                && request.Headers["Mcp-Method"].ToString() == "tools/call"
                && s_ToolScopes.TryGetValue(request.Headers["Mcp-Name"].ToString(), out var scope)
                && scope is not null && !context.User.HasClaim("scope", scope))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.Headers.WWWAuthenticate =
                    $"Bearer error=\"insufficient_scope\", scope=\"openid {scope}\", resource_metadata=\"{issuer}{McpAuthorization.MetadataPath}\"";
                return;
            }
            // The SDK checks the authorization policy on the actual tool, including clients without these headers.
            await next(context);
        });
    }

    public static void MapSsoMcp(this WebApplication app, OidcProviderOptions options)
    {
        OidcEndpointUris.TryNormalizeIssuer(options.Issuer, out var issuer);
        app.MapGet(McpAuthorization.MetadataPath, () => Results.Json(new
        {
            resource = McpAuthorization.Resource(issuer!),
            authorization_servers = new[] { issuer },
            scopes_supported = McpAuthorization.SupportedScopes,
            bearer_methods_supported = new[] { "header" }
        }));
        app.MapMcp(McpAuthorization.ResourcePath)
            .RequireAuthorization(McpProfileAuthenticationHandler.SchemeName);
    }
}
