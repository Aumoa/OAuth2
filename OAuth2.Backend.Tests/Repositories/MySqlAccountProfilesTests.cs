using Dapper;
using MySql.Data.MySqlClient;
using OAuth2.DataTransfer;
using OAuth2.Options;
using OAuth2.Repositories;
using OAuth2.SQL;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace OAuth2.Backend.Tests.Repositories;

public sealed class MySqlAccountProfilesTests
{
    [MySqlFact]
    public async Task UpdateNicknameAsync_ReplacesAndClearsOnlyTheRequestedAccountsNickname()
    {
        var port = int.Parse(Environment.GetEnvironmentVariable("OAUTH2_TEST_MYSQL_PORT")!);
        var database = "oauth2_test_" + Guid.NewGuid().ToString("N");
        using var admin = new MySqlConnection($"Server=127.0.0.1;Port={port};User=root;Password=");
        await admin.OpenAsync();
        await admin.ExecuteAsync($"CREATE DATABASE `{database}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci");
        try
        {
            var options = OptionsFactory.Create(new MySqlOptions
            {
                Server = "127.0.0.1", Port = port, Database = database, User = "root", Password = ""
            });
            using var connection = new MySqlConnection(options.Value.ConnectionString);
            await connection.OpenAsync();
            foreach (var script in new Scripts().GetScripts().OrderBy(s => s.InstalledRank))
            {
                await connection.ExecuteAsync(script.UpSql);
            }

            await connection.ExecuteAsync("""
                INSERT INTO account (id, password, sub, name, email, updated_at) VALUES
                    ('alice', 'unused', 'alice-sub', 'Alice Example', 'alice@example.test', '2020-01-01'),
                    ('bob', 'unused', 'bob-sub', 'Bob Example', 'bob@example.test', '2020-01-01');
                INSERT INTO account_claim (account_id, name, value) VALUES
                    ('alice', 'nickname', 'Original'),
                    ('alice', 'given_name', 'Alice'),
                    ('alice', 'website', 'https://alice.example.test'),
                    ('alice', 'email_verified', 'true'),
                    ('bob', 'nickname', 'Bobby');
                """);

            var originalOtherClaimIds = await connection.QueryAsync<long>("""
                SELECT id FROM account_claim
                WHERE account_id = 'alice' AND name <> 'nickname' AND removed_at IS NULL
                ORDER BY id
                """);
            var profiles = new MySqlAccountProfiles(options);
            var original = Assert.IsType<AccountProfile>(await profiles.GetAsync("alice"));

            var updated = Assert.IsType<AccountProfile>(
                await profiles.UpdateNicknameAsync("alice", "  Ally  "));
            Assert.Equal("Ally", updated.Nickname);
            Assert.Equal(original.FullName, updated.FullName);
            Assert.Equal(original.Claims.AsEnumerable(), updated.Claims.AsEnumerable());
            Assert.True(updated.UpdatedAt > original.UpdatedAt);

            var saved = Assert.IsType<AccountProfile>(await profiles.GetAsync("alice"));
            Assert.Equal(updated.Nickname, saved.Nickname);
            Assert.Equal(updated.UpdatedAt, saved.UpdatedAt);
            Assert.Equal("Bobby", (await profiles.GetAsync("bob"))?.Nickname);

            var cleared = Assert.IsType<AccountProfile>(
                await profiles.UpdateNicknameAsync("alice", null));
            Assert.Null(cleared.Nickname);
            Assert.Null((await profiles.GetAsync("alice"))?.Nickname);
            Assert.Equal(originalOtherClaimIds, await connection.QueryAsync<long>("""
                SELECT id FROM account_claim
                WHERE account_id = 'alice' AND name <> 'nickname' AND removed_at IS NULL
                ORDER BY id
                """));
            Assert.Equal(2, await connection.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM account_claim
                WHERE account_id = 'alice' AND name = 'nickname' AND removed_at IS NOT NULL
                """));
            var renamed = Assert.IsType<AccountProfile>(await profiles.PatchAsync("alice",
                new PatchAccountProfileForm { FullName = "  Alice Updated  " }));
            Assert.Equal("Alice Updated", renamed.FullName);
            Assert.Null(renamed.Nickname);
            Assert.Equal(original.Claims.AsEnumerable(), renamed.Claims.AsEnumerable());

            var changedClaims = Assert.IsType<AccountProfile>(await profiles.PatchAsync("alice",
                new PatchAccountProfileForm
                {
                    Claims = [new() { Name = "website", Value = " https://example.test/updated " }]
                }));
            Assert.Equal("Alice Updated", changedClaims.FullName);
            Assert.Null(changedClaims.Nickname);
            Assert.Equal("https://example.test/updated", Assert.Single(changedClaims.Claims).Value);
            Assert.Equal("Bobby", (await profiles.GetAsync("bob"))?.Nickname);
            Assert.Null(await profiles.UpdateNicknameAsync("missing", "Nobody"));
            await Assert.ThrowsAsync<ArgumentException>("nickname", () =>
                profiles.UpdateNicknameAsync("alice", new string('x', UpdateAccountProfileForm.NicknameMaxLength + 1)));
        }
        finally
        {
            await admin.ExecuteAsync($"DROP DATABASE IF EXISTS `{database}`");
        }
    }
}
