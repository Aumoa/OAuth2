using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.StaticFiles;
using OAuth2.Options;
using OAuth2.OpenId;
using OAuth2.Mcp;
using OAuth2.Security;
using OAuth2.Services;
using BffSessionOptions = OAuth2.Options.SessionOptions;

var builder = WebApplication.CreateBuilder(args);
var tls = builder.Configuration.GetSection("BackendTls");
using var tlsCertificates = builder.Environment.IsDevelopment() && !tls.Exists()
    ? null
    : BackendTlsCertificates.Load(tls["CertificatePath"], tls["PrivateKeyPath"], tls["CaCertificatePath"]);

// Add services to the container.
Configure(builder.Services, builder.Configuration, tlsCertificates);
builder.Services.AddControllers();
var openId = builder.Configuration.GetRequiredSection("OpenId").Get<OidcProviderOptions>()!;
if (McpAuthorization.IsEnabled(openId))
{
    builder.Services.AddSsoMcp();
}
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);

var app = builder.Build();

app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'none'";
        context.Response.Headers.XFrameOptions = "DENY";
        return Task.CompletedTask;
    });
    await next(context);
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseResponseCompression();
app.UseDefaultFiles();
app.UseStaticFiles(CreateStaticFileOptions());

if (McpAuthorization.IsEnabled(openId))
{
    app.UseSsoMcpOriginValidation(openId);
    app.UseAuthentication();
}
app.UseAuthorization();

app.MapControllers();
if (McpAuthorization.IsEnabled(openId))
{
    app.UseSsoMcpScopeChallenge(openId);
    app.MapSsoMcp(openId);
}
MapSpaFallback(app);

app.Run();

static StaticFileOptions CreateStaticFileOptions()
{
    return new StaticFileOptions
    {
        OnPrepareResponse = static context =>
        {
            var path = context.Context.Request.Path;
            if (path.StartsWithSegments("/assets"))
            {
                context.Context.Response.Headers.CacheControl = "public,max-age=31536000,immutable";
            }
            else if (path.Equals("/index.html"))
            {
                context.Context.Response.Headers.CacheControl = "no-cache";
            }
        }
    };
}

static void MapSpaFallback(WebApplication app)
{
    PathString[] serverPaths =
    [
        "/api",
        "/.well-known",
        "/authorize",
        "/token",
        "/revoke",
        "/userinfo",
        "/jwks",
        McpAuthorization.ResourcePath,
        McpSecretRequests.BrowserPath
    ];

    app.MapFallback(async context =>
    {
        var request = context.Request;
        if ((!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            || serverPaths.Any(request.Path.StartsWithSegments))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var indexFile = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
        if (!indexFile.Exists)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-cache";
        await context.Response.SendFileAsync(indexFile, context.RequestAborted);
    });
}

static IServiceCollection Configure(IServiceCollection s, IConfiguration config, BackendTlsCertificates? tlsCertificates)
{
    s.Configure<RedisOptions>(config.GetRequiredSection(nameof(RedisOptions)));
    s.AddOptions<OAuthOptions>()
        .Bind(config.GetRequiredSection("OAuth2"))
        .Validate(static options => Uri.TryCreate(options.BackendUrl, UriKind.Absolute, out _), "OAuth2:BackendUrl must be an absolute URI.")
        .Validate(static options => !string.IsNullOrWhiteSpace(options.ClientId), "OAuth2:ClientId is required.")
        .ValidateOnStart();
    s.AddOptions<OidcProviderOptions>()
        .Bind(config.GetRequiredSection("OpenId"))
        .Validate(
            static options => OidcEndpointUris.TryNormalizeIssuer(options.Issuer, out _),
            "OpenId:Issuer must be an HTTPS origin (HTTP is allowed only for loopback).")
        .ValidateOnStart();
    s.AddOptions<BffSessionOptions>()
        .Bind(config.GetRequiredSection("SessionOptions"))
        .Validate(static options => !string.IsNullOrWhiteSpace(options.CookieName), "SessionOptions:CookieName is required.")
        .Validate(static options => options.CookieName.StartsWith("__Host-", StringComparison.Ordinal), "SessionOptions:CookieName must use the __Host- prefix.")
        .Validate(static options => options.LifetimeMinutes > 0, "SessionOptions:LifetimeMinutes must be positive.")
        .Validate(static options => options.BrowserLifetimeDays > 0, "SessionOptions:BrowserLifetimeDays must be positive.")
        .Validate(static options => options.BrowserLifetime > options.Lifetime, "SessionOptions:BrowserLifetimeDays must exceed the active session lifetime.")
        .Validate(static options => options.MaxRememberedAccounts > 0, "SessionOptions:MaxRememberedAccounts must be positive.")
        .ValidateOnStart();

    s.AddSingleton<RedisConnection>();
    s.AddHostedService(services => services.GetRequiredService<RedisConnection>());
    s.AddScoped<ISessionsRepository, RedisSessionsRepository>();
    s.AddScoped<BrowserSessionSignIn>();

    var backendUrl = new Uri(config["OAuth2:BackendUrl"] ?? throw new InvalidOperationException("OAuth2:BackendUrl is not configured."));
    var backendClient = s.AddHttpClient<IBackendClient, HttpBackendClient>(client => client.BaseAddress = backendUrl);
    if (tlsCertificates is not null)
    {
        if (backendUrl.Scheme != Uri.UriSchemeHttps || backendUrl.UserInfo.Length != 0)
        {
            throw new InvalidOperationException("OAuth2:BackendUrl must be an HTTPS URL without user information when BackendTls is configured.");
        }

        backendClient.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            SslOptions = new SslClientAuthenticationOptions
            {
                ClientCertificates = new X509CertificateCollection { tlsCertificates.Certificate },
                CertificateChainPolicy = tlsCertificates.CreateChainPolicy()
            }
        });
    }
    return s;
}
