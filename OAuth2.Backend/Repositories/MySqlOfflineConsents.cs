using Dapper;
using Microsoft.Extensions.Options;
using MySql.Data.MySqlClient;
using OAuth2.DataTransfer;
using OAuth2.OpenId;
using OAuth2.Options;

namespace OAuth2.Repositories;

internal sealed class MySqlOfflineConsents(IOptions<MySqlOptions> mysqlOptions) : IOfflineConsents
{
    private const string OfflineScope = OidcScopePolicy.OfflineAccessScope;

    public async Task<string?> FindVersionAsync(string accountId, string clientId, string scope, CancellationToken cancellationToken)
    {
        const string query = """
            SELECT g.`scope` AS `Scope`, g.`consent_version` AS `Version`
            FROM `oauth_grant` AS offline
            INNER JOIN `oauth_grant` AS g ON g.`account_id` = offline.`account_id` AND g.`client_id` = offline.`client_id`
                AND g.`consent_version` = offline.`consent_version` AND g.`revoked_at` IS NULL
            WHERE offline.`account_id` = @accountId AND offline.`client_id` = @clientId AND offline.`scope` = @OfflineScope
                AND offline.`revoked_at` IS NULL
            """;
        using var connection = new MySqlConnection(mysqlOptions.Value.ConnectionString);
        var grants = (await connection.QueryAsync<ScopeGrant>(new CommandDefinition(query,
            new { accountId, clientId, OfflineScope }, cancellationToken: cancellationToken))).AsList();
        return grants.Count > 0 && !OidcScopePolicy.Split(scope).Except(grants.Select(grant => grant.Scope), StringComparer.Ordinal).Any()
            ? grants[0].Version
            : null;
    }

    public async Task<string?> GrantAsync(string accountId, string clientId, string scope, CancellationToken cancellationToken)
    {
        using var connection = new MySqlConnection(mysqlOptions.Value.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var activeClient = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT `id` FROM `client` WHERE `id` = @clientId AND BINARY `id` = @clientId AND `removed_at` IS NULL FOR SHARE",
            new { clientId }, transaction, cancellationToken: cancellationToken));
        if (activeClient is null)
        {
            return null;
        }

        // The offline_access row serializes grants and revocation for this account and client.
        const string upsertOffline = """
            INSERT INTO `oauth_grant` (`account_id`, `client_id`, `scope`, `consent_version`)
            VALUES (@accountId, @clientId, @OfflineScope, @version)
            ON DUPLICATE KEY UPDATE `consent_version` = COALESCE(`consent_version`, @version),
                `revoked_at` = NULL, `updated_at` = UTC_TIMESTAMP()
            """;
        await connection.ExecuteAsync(new CommandDefinition(upsertOffline, new { accountId, clientId, OfflineScope, version = NewVersion() },
            transaction, cancellationToken: cancellationToken));
        const string readVersion = """
            SELECT `consent_version` FROM `oauth_grant`
            WHERE `account_id` = @accountId AND `client_id` = @clientId AND `scope` = @OfflineScope
            """;
        var version = await connection.QuerySingleAsync<string>(new CommandDefinition(readVersion, new { accountId, clientId, OfflineScope },
            transaction, cancellationToken: cancellationToken));
        const string upsertScope = """
            INSERT INTO `oauth_grant` (`account_id`, `client_id`, `scope`, `consent_version`)
            VALUES (@accountId, @clientId, @scope, @version)
            ON DUPLICATE KEY UPDATE `consent_version` = @version, `revoked_at` = NULL, `updated_at` = UTC_TIMESTAMP()
            """;
        await connection.ExecuteAsync(new CommandDefinition(upsertScope,
            OidcScopePolicy.Split(scope).Where(scope => scope != OfflineScope).Select(scope => new { accountId, clientId, scope, version }),
            transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return version;
    }

    public async Task<IReadOnlyList<OfflineAccessApplication>> ListAsync(string accountId, CancellationToken cancellationToken)
    {
        const string query = """
            SELECT c.`id` AS `ClientId`, c.`name` AS `ClientName`
            FROM `client` AS c
            LEFT JOIN `oauth_grant` AS offline ON offline.`client_id` = c.`id`
                AND offline.`account_id` = @accountId AND offline.`scope` = @OfflineScope
            WHERE c.`removed_at` IS NULL AND (
                (offline.`consent_version` IS NOT NULL AND offline.`revoked_at` IS NULL) OR (
                    COALESCE(offline.`legacy_refresh_revoked`, FALSE) = FALSE AND EXISTS (
                        SELECT 1 FROM `oauth_refresh_token` AS t WHERE t.`account_id` = @accountId AND t.`client_id` = c.`id`
                            AND t.`consent_version` IS NULL AND t.`revoked_at` IS NULL AND t.`consumed_at` IS NULL
                            AND t.`expires_at` > UTC_TIMESTAMP()
                    )
                )
            )
            ORDER BY c.`name`, c.`id`
            """;
        using var connection = new MySqlConnection(mysqlOptions.Value.ConnectionString);
        return (await connection.QueryAsync<OfflineAccessApplication>(new CommandDefinition(query,
            new { accountId, OfflineScope }, cancellationToken: cancellationToken))).AsList();
    }

    public async Task RevokeAsync(string accountId, string clientId, CancellationToken cancellationToken)
    {
        const string query = """
            INSERT INTO `oauth_grant` (`account_id`, `client_id`, `scope`, `consent_version`, `revoked_at`, `legacy_refresh_revoked`)
            SELECT @accountId, `id`, @OfflineScope, @version, UTC_TIMESTAMP(), TRUE
            FROM `client` WHERE `id` = @clientId AND BINARY `id` = @clientId AND `removed_at` IS NULL
            ON DUPLICATE KEY UPDATE `consent_version` = @version, `revoked_at` = UTC_TIMESTAMP(),
                `updated_at` = UTC_TIMESTAMP(), `legacy_refresh_revoked` = TRUE
            """;
        using var connection = new MySqlConnection(mysqlOptions.Value.ConnectionString);
        await connection.ExecuteAsync(new CommandDefinition(query,
            new { accountId, clientId, OfflineScope, version = NewVersion() }, cancellationToken: cancellationToken));
    }

    private static string NewVersion() => Guid.NewGuid().ToString("N");

    private sealed record ScopeGrant(string Scope, string Version);
}
