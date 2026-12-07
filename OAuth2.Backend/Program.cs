using Amazon;
using Amazon.SimpleEmail;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Options;
using OAuth2;
using OAuth2.Localizational;
using OAuth2.OpenId;
using OAuth2.Options;
using OAuth2.Repositories;
using OAuth2.Security;
using OAuth2.Services;
using OAuth2.SQL;
using SQLMigration;

var builder = WebApplication.CreateBuilder(args);
var tls = builder.Configuration.GetSection("BackendTls");
using var tlsCertificates = builder.Environment.IsDevelopment() && !tls.Exists()
    ? null
    : BackendTlsCertificates.Load(tls["CertificatePath"], tls["PrivateKeyPath"], tls["CaCertificatePath"]);

if (tlsCertificates is not null)
{
    if (builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
    {
        throw new InvalidOperationException("Use BackendTls:Port to configure the Backend mTLS listener.");
    }

    var port = tls.GetValue<int?>("Port") ?? 8443;
    var frontendName = tls["FrontendDnsName"] ?? "oauth2-frontend";
    if (Uri.CheckHostName(frontendName) != UriHostNameType.Dns)
    {
        throw new InvalidOperationException("BackendTls:FrontendDnsName must be a DNS name.");
    }

    var frontendCertificate = new FrontendClientCertificate(tlsCertificates, frontendName);
    builder.WebHost.ConfigureKestrel(server => server.ListenAnyIP(port, listener => listener.UseHttps(https =>
    {
        https.ServerCertificate = tlsCertificates.Certificate;
        https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
        https.ClientCertificateValidation = (certificate, _, _) => frontendCertificate.IsAllowed(certificate);
    })));
}

// Add services to the container.
Configure(builder.Services, builder.Configuration);
builder.Services.AddControllers(options => options.Filters.Add<OAuth2.Controllers.ApplicationAccessDeniedFilter>());

var app = builder.Build();

ValidateEmailLocalization(app.Services);
_ = app.Services.GetRequiredService<OidcSigningKey>();

app.UseRequestLocalization();
if (tlsCertificates is null)
{
    app.UseHttpsRedirection();
}

app.UseAuthorization();

app.MapControllers();

await StartMigrationAsync(app.Lifetime.ApplicationStopping);

app.Run();

return;

static IServiceCollection Configure(IServiceCollection s, IConfiguration config)
{
    s.Configure<MySqlOptions>(config.GetRequiredSection(nameof(MySqlOptions)));
    s.Configure<MigrationOptions>(config.GetRequiredSection(nameof(MigrationOptions)));
    s.Configure<RedisOptions>(config.GetRequiredSection(nameof(RedisOptions)));
    s.AddOptions<OAuthOptions>()
        .Bind(config.GetRequiredSection("OAuth2"))
        .Validate(static options => !string.IsNullOrWhiteSpace(options.ClientId), "OAuth2:ClientId is required.")
        .ValidateOnStart();
    s.AddOptions<OidcProviderOptions>()
        .Bind(config.GetRequiredSection("OpenId"))
        .Validate(
            static options => OidcEndpointUris.TryNormalizeIssuer(options.Issuer, out _),
            "OpenId:Issuer must be an HTTPS origin (HTTP is allowed only for loopback).")
        .Validate(
            static options => options.AccessTokenLifetimeMinutes > 0,
            "OpenId:AccessTokenLifetimeMinutes must be positive.")
        .Validate(
            static options => options.RefreshTokenLifetimeDays > 0,
            "OpenId:RefreshTokenLifetimeDays must be positive.")
        .ValidateOnStart();
    s.AddOptions<SESOptions>()
        .Bind(config.GetRequiredSection(nameof(SESOptions)))
        .ValidateDataAnnotations()
        .ValidateOnStart();
    s.AddOptions<RememberedSessionOptions>()
        .Bind(config.GetRequiredSection(nameof(RememberedSessionOptions)))
        .Validate(static options => options.LifetimeDays > 0, "RememberedSessionOptions:LifetimeDays must be positive.")
        .ValidateOnStart();

    // The marker type namespace matches the embedded resource base name:
    // OAuth2.Localizational.Strings.
    s.AddLocalization();
    s.Configure<RequestLocalizationOptions>(options =>
    {
        string[] supportedCultures = ["en", "ko", "ja"];
        options.SetDefaultCulture("en")
            .AddSupportedCultures(supportedCultures)
            .AddSupportedUICultures(supportedCultures);
    });

    s.AddSingleton<IAmazonSimpleEmailService>(services =>
    {
        var sesOptions = services.GetRequiredService<IOptions<SESOptions>>().Value;
        return new AmazonSimpleEmailServiceClient(
            sesOptions.AccessKey,
            sesOptions.SecretKey,
            RegionEndpoint.GetBySystemName(sesOptions.Region));
    });

    s.AddScoped<PasswordHasher>();
    s.AddScoped<ProfileImageProcessor>();
    s.AddScoped<OidcAuthorizationRequestValidator>();
    s.AddScoped<OidcTokenIssuer>();
    s.AddScoped<IAccounts, MySqlAccounts>();
    s.AddScoped<IAccountProfiles, MySqlAccountProfiles>();
    s.AddScoped<IAccountProfileImages, MySqlAccountProfileImages>();
    s.AddScoped<IAccountClaims, MySqlAccountClaims>();
    s.AddScoped<IApplications, MySqlApplications>();
    s.AddScoped<IApplicationRoles, MySqlApplicationRoles>();
    s.AddScoped<IApplicationSecrets, MySqlApplicationSecrets>();
    s.AddScoped<IRefreshTokens, MySqlRefreshTokens>();
    s.AddScoped<IOfflineConsents, MySqlOfflineConsents>();
    s.AddScoped<IOrganizations, MySqlOrganizations>();
    s.AddScoped<IOrganizationMembers, MySqlOrganizationMembers>();
    s.AddScoped<IOrganizationGroups, MySqlOrganizationGroups>();
    s.AddScoped<IAuthorizationCodes, RedisAuthorizationCodes>();
    s.AddScoped<IRememberedSessions, RedisRememberedSessions>();
    s.AddScoped<IEmailVerify, SESEmailVerify>();
    s.AddSingleton<RedisConnection>();
    s.AddSingleton<OidcSigningKey>();
    s.AddHostedService(services => services.GetRequiredService<RedisConnection>());
    return s;
}

async ValueTask StartMigrationAsync(CancellationToken cancellationToken)
{
    var migrationOptions = app.Services.GetRequiredService<IOptions<MigrationOptions>>().Value;
    if (!migrationOptions.RunOnStartup)
    {
        app.Logger.LogInformation("Database migration on startup is disabled.");
        return;
    }

    var options = app.Services.GetRequiredService<IOptions<MySqlOptions>>();
    var scripts = new Scripts();
    var logger = new LoggerTextWriter(app.Logger);
    var mismatchBehavior = app.Environment.IsDevelopment()
        ? AppliedMigrationMismatchBehavior.RevertAndApply
        : AppliedMigrationMismatchBehavior.Fail;
    await Executor.RunAsync(
        options.Value.ConnectionString,
        options.Value.Database,
        [.. scripts.GetScripts()],
        logger,
        mismatchBehavior,
        cancellationToken);
}

static void ValidateEmailLocalization(IServiceProvider services)
{
    var localizer = services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<Strings>>();
    var originalCulture = System.Globalization.CultureInfo.CurrentUICulture;

    try
    {
        foreach (var cultureName in new[] { "en", "ko", "ja" })
        {
            System.Globalization.CultureInfo.CurrentUICulture =
                System.Globalization.CultureInfo.GetCultureInfo(cultureName);
            var heading = localizer["SEND_EMAILVERIFY_BODY_HTML_HEAD"];
            if (heading.ResourceNotFound)
            {
                throw new InvalidOperationException(
                    $"Email localization resource was not found for culture '{cultureName}'.");
            }
        }
    }
    finally
    {
        System.Globalization.CultureInfo.CurrentUICulture = originalCulture;
    }
}
