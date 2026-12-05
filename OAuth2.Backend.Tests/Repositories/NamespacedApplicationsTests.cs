using Dapper;
using Microsoft.Extensions.Options;
using MySql.Data.MySqlClient;
using OAuth2.Data;
using OAuth2.DataTransfer;
using OAuth2.Options;
using OAuth2.Repositories;
using OAuth2.SQL;

namespace OAuth2.Backend.Tests.Repositories;

public sealed class NamespacedApplicationsTests
{
    [MySqlFact]
    public async Task MigrationAndRepositories_PreserveLegacyAppsAndSeparateOrganizationGenerations()
    {
        var port = int.Parse(Environment.GetEnvironmentVariable("OAUTH2_TEST_MYSQL_PORT")!);
        var database = "oauth2_test_" + Guid.NewGuid().ToString("N");
        using var admin = new MySqlConnection($"Server=127.0.0.1;Port={port};User=root;Password=");
        await admin.OpenAsync();
        await admin.ExecuteAsync($"CREATE DATABASE `{database}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci");
        try
        {
            var options = Microsoft.Extensions.Options.Options.Create(new MySqlOptions { Server = "127.0.0.1", Port = port, Database = database, User = "root", Password = "" });
            using var db = new MySqlConnection(options.Value.ConnectionString);
            await db.OpenAsync();
            var scripts = new Scripts().GetScripts().OrderBy(s => s.InstalledRank).ToArray();
            foreach (var script in scripts.Where(s => s.InstalledRank < 23)) await db.ExecuteAsync(script.UpSql);
            await db.ExecuteAsync("""
            INSERT INTO account (id,password,sub,name,email) VALUES
            ('alice','unused','alice-sub','Alice','alice@example.test'),
            ('bob','unused','bob-sub','Bob','bob@example.test');
            INSERT INTO organization (id,name,created_by) VALUES ('acme','Acme','alice');
            INSERT INTO organization_member (organization_id,account_id,role) VALUES ('acme','alice','owner');
            INSERT INTO client (id,owner_id,name,application_type) VALUES
            ('legacy-personal','alice','Legacy personal','web'),
            ('legacy-org',CONCAT('organization:',LOWER(SHA2('acme',256))),'Legacy organization','web');
            INSERT INTO client_role (client_id,id,name) VALUES ('legacy-org','admin','Admin');
            INSERT INTO client_role_assignment (client_id,role_id,account_id) VALUES ('legacy-org','admin','alice');
            """);
            await db.ExecuteAsync(scripts.Single(s => s.InstalledRank == 23).UpSql);
            Check(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM client WHERE id IN ('legacy-personal','legacy-org')") == 2, "migration preserves legacy client IDs");
            var assembly = typeof(Scripts).Assembly;
            var applications = (IApplications)Activator.CreateInstance(assembly.GetType("OAuth2.Repositories.MySqlApplications")!, options)!;
            var organizations = (IOrganizations)Activator.CreateInstance(assembly.GetType("OAuth2.Repositories.MySqlOrganizations")!, options)!;
            var org = (await organizations.GetOrganizationAsync("acme", "alice"))!.Organization;
            var owner = new ApplicationActor("alice", "acme");
            var alice = new ApplicationActor("alice");
            var bob = new ApplicationActor("bob");
            Check((await applications.GetOwnedApplicationsAsync(owner)).Single().Id == "legacy-org", "migration moves organization ownership and retains app lookup");
            Check(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM client_role_assignment WHERE client_id='legacy-org'") == 1, "migration preserves role foreign keys and assignments");
            Check(await applications.AddApplicationAsync("legacy-personal", alice, "duplicate", "web") is null, "legacy app IDs participate in owner uniqueness");
            var a = (await applications.AddApplicationAsync("portal", alice, "A", "web"))!;
            var b = (await applications.AddApplicationAsync("portal", bob, "B", "web"))!;
            var c = (await applications.AddApplicationAsync("portal", owner, "C", "web"))!;
            Check(new[] { a.Id, b.Id, c.Id }.Distinct().Count() == 3, "same app ID is allowed across personal and organization owners");
            Check(await applications.AddApplicationAsync("portal", alice, "duplicate", "web") is null, "same owner cannot register duplicate app IDs");
            Check((await applications.GetApplicationAsync(c.Id))!.Application.OwnerId == ApplicationOwnerIds.CreateForOrganization(org.Sub), "OAuth lookup uses generated client ID");
            Check(await applications.GetOwnedApplicationAsync(c.Id, alice) is null, "personal owner cannot read organization app");
            var max = (await applications.AddApplicationAsync(new string('x', 128), owner, "Long", "web"))!;
            Check(max.Id.Length > 128 && await applications.GetApplicationAsync(max.Id) is not null, "long namespaced IDs fit database and claims");
            Check(await organizations.DeleteOrganizationAsync("acme", "alice", "Acme") == OrganizationMutationStatus.Succeeded, "organization deletion succeeds");
            Check(await applications.GetApplicationAsync(c.Id) is null && await applications.GetApplicationAsync("legacy-org") is null, "organization deletion removes new and legacy apps");
            await Assert.ThrowsAsync<ApplicationAccessDeniedException>(() => applications.AddApplicationAsync("orphan", owner, "orphan", "web"));
            var replacement = (await organizations.AddOrganizationAsync("acme", "New Acme", "alice"))!.Organization;
            Check(replacement.Sub != org.Sub, "reused organization ID receives a fresh subject");
            var replacementApp = (await applications.AddApplicationAsync("portal", owner, "new portal", "web"))!;
            Check(replacementApp.Id != c.Id, "recreated organization receives a distinct OAuth client ID");
            Check((await applications.GetOwnedApplicationsAsync(owner)).Count == 1, "replacement organization does not inherit old apps");
            Check(await applications.GetApplicationAsync("legacy-personal") is not null, "unrelated personal legacy app survives");

        }
        finally
        {
            MySqlConnection.ClearAllPools();
            await admin.ExecuteAsync($"DROP DATABASE IF EXISTS `{database}`");
        }
    }

    private static void Check(bool condition, string message) => Assert.True(condition, message);
}
