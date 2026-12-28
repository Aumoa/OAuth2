using System.Net;
using System.Net.Http.Json;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using OAuth2.Controllers;
using OAuth2.DataTransfer;
using OAuth2.Options;
using OAuth2.Repositories;
using OAuth2.SQL;

namespace OAuth2.Backend.Tests.Repositories;

public sealed class OrganizationApplicationAccessTests
{
    [MySqlFact]
    public async Task ManagementEndpoints_EnforceCurrentMembershipForEveryOperation()
    {
        var port = int.Parse(Environment.GetEnvironmentVariable("OAUTH2_TEST_MYSQL_PORT")!);
        var database = "oauth2_test_" + Guid.NewGuid().ToString("N");
        using var admin = new MySqlConnection($"Server=127.0.0.1;Port={port};User=root;Password=");
        await admin.OpenAsync();
        await admin.ExecuteAsync($"CREATE DATABASE `{database}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci");
        try
        {
            var options = new MySqlOptions { Server = "127.0.0.1", Port = port, Database = database, User = "root", Password = "" };
            using var db = new MySqlConnection(options.ConnectionString);
            await db.OpenAsync();
            foreach (var script in new Scripts().GetScripts().OrderBy(script => script.InstalledRank))
            {
                await db.ExecuteAsync(script.UpSql);
            }
            await db.ExecuteAsync("""
                INSERT INTO account (id, password, sub, name, email) VALUES
                    ('alice','unused','alice','Alice','alice@example.test'),
                    ('bob','unused','bob','Bob','bob@example.test'),
                    ('carol','unused','carol','Carol','carol@example.test'),
                    ('dan','unused','dan','Dan','dan@example.test');
                INSERT INTO organization (id, sub, name, created_by) VALUES ('org','org-sub','Org','alice');
                INSERT INTO organization_member (organization_id, account_id, role) VALUES
                    ('org','alice','owner'), ('org','bob','admin'), ('org','carol','member');
                """);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options));
            builder.Services.AddScoped<IApplications, MySqlApplications>();
            builder.Services.AddScoped<IApplicationRoles, MySqlApplicationRoles>();
            builder.Services.AddScoped<IApplicationSecrets, MySqlApplicationSecrets>();
            builder.Services.AddControllers(filters => filters.Filters.Add<ApplicationAccessDeniedFilter>())
                .AddApplicationPart(typeof(ApplicationsController).Assembly);
            await using var app = builder.Build();
            app.MapControllers();
            await app.StartAsync();
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

            foreach (var manager in new[] { "alice", "bob" })
            {
                var appId = await CreateAppAsync(http, manager);
                var path = "/api/v1/applications/" + Uri.EscapeDataString(appId);
                var roles = path + "/roles";
                var members = roles + "/editor/members";
                var secrets = path + "/secrets";
                var config = new { redirectUris = new[] { "https://rp.example.test/callback" }, allowedScopes = new[] { "openid" } };
                var role = new { id = "editor", name = "Editor" };
                var member = new { accountId = "carol" };

                await ExpectAsync(http.PutAsJsonAsync(path + Query(manager), config), HttpStatusCode.NoContent);

                var settings = "/api/v1/applications" + Query(manager) + "&clientId=" + Uri.EscapeDataString(appId);
                var mapping = new { groupClaimMapping = new { format = "path", selectors = new[] { "/org" } } };
                await ExpectAsync(http.PatchAsJsonAsync(settings, mapping), HttpStatusCode.BadRequest);
                var newRedirects = new[] { "https://rp.example.test/updated" };
                var newScopes = new[] { "openid", "groups" };
                await Task.WhenAll(
                    ExpectAsync(http.PatchAsJsonAsync(settings, new { redirectUris = newRedirects }), HttpStatusCode.NoContent),
                    ExpectAsync(http.PatchAsJsonAsync(settings, new { allowedScopes = newScopes }), HttpStatusCode.NoContent));
                await ExpectAsync(http.PatchAsJsonAsync(settings, mapping), HttpStatusCode.NoContent);
                var patched = (await http.GetFromJsonAsync<ApplicationDetails>(settings))!;
                Assert.Equal(newRedirects, patched.RedirectUris);
                Assert.Equal(newScopes, patched.AllowedScopes);
                Assert.Equal("path", patched.GroupClaimMapping!.Format);
                await ExpectAsync(http.PatchAsJsonAsync(settings, new { clearGroupClaimMapping = true }), HttpStatusCode.NoContent);
                var reset = (await http.GetFromJsonAsync<ApplicationDetails>(settings))!;
                Assert.Equal("dash", reset.GroupClaimMapping!.Format);
                Assert.Equal(newRedirects, reset.RedirectUris);
                Assert.Equal(newScopes, reset.AllowedScopes);
                await ExpectAsync(http.PutAsJsonAsync(path + Query(manager), config), HttpStatusCode.NoContent);

                await ExpectAsync(http.PostAsJsonAsync(roles + Query(manager), role), HttpStatusCode.Created);
                await ExpectAsync(http.PostAsJsonAsync(members + Query(manager), member), HttpStatusCode.NoContent);
                using var created = await http.PostAsync(secrets + Query(manager), null);
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
                var secret = (await created.Content.ReadFromJsonAsync<CreatedApplicationSecret>())!;
                var secretPath = $"{secrets}/{secret.Id}";

                foreach (var reader in new[] { "alice", "bob", "carol", "dan" })
                {
                    var expected = reader == "dan" ? HttpStatusCode.Forbidden : HttpStatusCode.OK;
                    foreach (var endpoint in new[] { "/api/v1/applications", path, roles, members, secrets })
                    {
                        await ExpectAsync(http.GetAsync(endpoint + Query(reader)), expected);
                    }
                }
                var summaries = await http.GetStringAsync(secrets + Query("carol"));
                Assert.Contains(secret.Prefix, summaries);
                Assert.DoesNotContain(secret.Secret, summaries);

                foreach (var reader in new[] { "carol", "dan" })
                {
                    var query = Query(reader);
                    await ExpectAsync(http.PostAsJsonAsync("/api/v1/applications" + query, NewApp("denied")), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.PutAsJsonAsync(path + query, new
                    {
                        redirectUris = new[] { "https://other.example.test/callback" },
                        allowedScopes = new[] { "openid", "email" }
                    }), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.PatchAsJsonAsync(
                        "/api/v1/applications" + query + "&clientId=" + Uri.EscapeDataString(appId),
                        new { redirectUris = newRedirects }), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.PostAsync(secrets + query, null), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.DeleteAsync(secretPath + query), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.PostAsJsonAsync(roles + query, new { id = "other", name = "Other" }), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.PostAsJsonAsync(members + query, new { accountId = "dan" }), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.DeleteAsync(members + "/carol" + query), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.DeleteAsync(roles + "/editor" + query), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.DeleteAsync(path + query), HttpStatusCode.Forbidden);
                }
                var after = (await http.GetFromJsonAsync<ApplicationDetails>(path + Query("carol")))!;
                Assert.Equal(config.redirectUris, after.RedirectUris);
                Assert.Equal(config.allowedScopes, after.AllowedScopes);
                Assert.Single((await http.GetFromJsonAsync<ApplicationSecretSummary[]>(secrets + Query("carol")))!);
                Assert.Equal("editor", Assert.Single((await http.GetFromJsonAsync<ApplicationRoleSummary[]>(roles + Query("carol")))!).Id);
                var assignments = (await http.GetFromJsonAsync<ApplicationRoleMemberPage>(members + Query("carol")))!;
                Assert.Equal("carol", Assert.Single(assignments.Items).AccountId);
                // Reads without organization context stay in the actor's personal namespace.
                await ExpectAsync(http.GetAsync(path + "?actorAccountId=carol"), HttpStatusCode.NotFound);
                await ExpectAsync(http.GetAsync(path + "?ownerId=org"), HttpStatusCode.BadRequest);
                if (manager == "bob")
                {
                    await db.ExecuteAsync("UPDATE organization_member SET role='member' WHERE organization_id='org' AND account_id='bob'");
                    await ExpectAsync(http.GetAsync(path + Query(manager)), HttpStatusCode.OK);
                    await ExpectAsync(http.PutAsJsonAsync(path + Query(manager), config), HttpStatusCode.Forbidden);
                    await db.ExecuteAsync("DELETE FROM organization_member WHERE organization_id='org' AND account_id='bob'");
                    await ExpectAsync(http.GetAsync(path + Query(manager)), HttpStatusCode.Forbidden);
                    await ExpectAsync(http.DeleteAsync(path + Query(manager)), HttpStatusCode.Forbidden);
                    await db.ExecuteAsync("INSERT INTO organization_member (organization_id,account_id,role) VALUES ('org','bob','admin')");
                }
                await ExpectAsync(http.DeleteAsync(members + "/carol" + Query(manager)), HttpStatusCode.NoContent);
                await ExpectAsync(http.DeleteAsync(roles + "/editor" + Query(manager)), HttpStatusCode.NoContent);
                await ExpectAsync(http.DeleteAsync(secretPath + Query(manager)), HttpStatusCode.NoContent);
                await ExpectAsync(http.DeleteAsync(path + Query(manager)), HttpStatusCode.NoContent);
            }
        }
        finally
        {
            MySqlConnection.ClearAllPools();
            await admin.ExecuteAsync($"DROP DATABASE IF EXISTS `{database}`");
        }
    }

    private static string Query(string actor) => $"?actorAccountId={actor}&organizationId=org";

    private static CreateApplicationForm NewApp(string id) => new() { ClientId = id, Name = "Portal" };

    private static async Task<string> CreateAppAsync(HttpClient http, string actor)
    {
        using var response = await http.PostAsJsonAsync("/api/v1/applications" + Query(actor), NewApp("portal"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApplicationSummary>())!.Id;
    }

    private static async Task ExpectAsync(Task<HttpResponseMessage> pending, HttpStatusCode expected)
    {
        using var response = await pending;
        Assert.True(response.StatusCode == expected,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} expected {expected}, got {response.StatusCode}");
    }
}
