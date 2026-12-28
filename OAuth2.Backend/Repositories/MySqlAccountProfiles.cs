using Dapper;
using Microsoft.Extensions.Options;
using MySql.Data.MySqlClient;
using OAuth2.Data;
using OAuth2.DataTransfer;
using OAuth2.Options;

namespace OAuth2.Repositories;

internal sealed class MySqlAccountProfiles(IOptions<MySqlOptions> mysqlOptions) : IAccountProfiles
{
    private sealed record AccountProfileRow(string FullName, DateTime UpdatedAt);

    public async Task<AccountProfile?> GetAsync(
        string accountId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        using var connection = new MySqlConnection(mysqlOptions.Value.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        return await GetProfileAsync(connection, accountId, null, cancellationToken);
    }

    private static async Task<AccountProfile?> GetProfileAsync(
        MySqlConnection connection,
        string accountId,
        MySqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var account = await connection.QuerySingleOrDefaultAsync<AccountProfileRow>(
            new CommandDefinition(
                "SELECT `name` AS `FullName`, `updated_at` AS `UpdatedAt` FROM `account` WHERE `id` = @accountId",
                new { accountId },
                transaction,
                cancellationToken: cancellationToken));
        if (account is null)
        {
            return null;
        }

        var claims = await GetClaimsAsync(connection, accountId, transaction, cancellationToken);
        return CreateProfile(account.FullName, account.UpdatedAt, claims);
    }

    public async Task<AccountProfile?> UpdateAsync(
        string accountId,
        UpdateAccountProfileForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(form);
        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        var fullName = form.FullName.Trim();
        var claimValues = form.Claims
            .Select(static claim => new AccountProfileClaim
            {
                Name = claim.Name,
                Value = claim.Value.Trim()
            })
            .ToList();
        if (!string.IsNullOrWhiteSpace(form.Nickname))
        {
            claimValues.Insert(0, new AccountProfileClaim
            {
                Name = AccountProfileClaimTypes.Nickname,
                Value = form.Nickname.Trim()
            });
        }

        using var connection = new MySqlConnection(mysqlOptions.Value.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (await LockAccountAsync(connection, transaction, accountId, cancellationToken) is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        var updatedAt = DateTime.UtcNow;
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE `account` SET `name` = @fullName, `updated_at` = @updatedAt WHERE `id` = @accountId",
            new { accountId, fullName, updatedAt },
            transaction,
            cancellationToken: cancellationToken));

        await ReplaceClaimsAsync(connection, transaction, accountId, updatedAt,
            AccountProfileClaimTypes.Editable, claimValues, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return CreateProfile(fullName, updatedAt, claimValues);
    }

    public Task<AccountProfile?> UpdateNicknameAsync(
        string accountId, string? nickname, CancellationToken cancellationToken = default)
    {
        if (nickname?.Trim().Length > UpdateAccountProfileForm.NicknameMaxLength)
        {
            throw new ArgumentException(
                $"Nickname exceeds {UpdateAccountProfileForm.NicknameMaxLength} characters.", nameof(nickname));
        }
        return PatchAsync(accountId, new PatchAccountProfileForm { Nickname = nickname ?? string.Empty }, cancellationToken);
    }

    public async Task<AccountProfile?> PatchAsync(
        string accountId, PatchAccountProfileForm form, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(form);
        if (!form.Verify(out var error))
        {
            throw new ArgumentException(error, nameof(form));
        }

        using var connection = new MySqlConnection(mysqlOptions.Value.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (await LockAccountAsync(connection, transaction, accountId, cancellationToken) is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        var updatedAt = DateTime.UtcNow;
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE `account` SET `name` = COALESCE(@fullName, `name`), `updated_at` = @updatedAt WHERE `id` = @accountId",
            new { accountId, fullName = form.FullName?.Trim(), updatedAt },
            transaction,
            cancellationToken: cancellationToken));

        if (form.Nickname is not null)
        {
            var nickname = form.Nickname.Trim();
            AccountProfileClaim[] nicknameClaims = nickname.Length == 0
                ? []
                : [new AccountProfileClaim { Name = AccountProfileClaimTypes.Nickname, Value = nickname }];
            await ReplaceClaimsAsync(connection, transaction, accountId, updatedAt,
                [AccountProfileClaimTypes.Nickname], nicknameClaims, cancellationToken);
        }
        if (form.Claims is not null)
        {
            var claimValues = form.Claims.Select(claim => claim with { Value = claim.Value.Trim() }).ToArray();
            await ReplaceClaimsAsync(connection, transaction, accountId, updatedAt,
                AccountProfileClaimTypes.Additional.ToArray(), claimValues, cancellationToken);
        }

        var profile = await GetProfileAsync(connection, accountId, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return profile;
    }

    private static Task<string?> LockAccountAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string accountId,
        CancellationToken cancellationToken) =>
        connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT `id` FROM `account` WHERE `id` = @accountId FOR UPDATE",
            new { accountId },
            transaction,
            cancellationToken: cancellationToken));

    private static async Task ReplaceClaimsAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string accountId,
        DateTime updatedAt,
        IReadOnlyList<string> claimNames,
        IReadOnlyList<AccountProfileClaim> claimValues,
        CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE `account_claim` SET `removed_at` = @updatedAt WHERE `account_id` = @accountId AND `name` IN @claimNames AND `removed_at` IS NULL",
            new { accountId, updatedAt, claimNames },
            transaction,
            cancellationToken: cancellationToken));

        foreach (var claim in claimValues)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO `account_claim` (`account_id`, `name`, `value`, `created_at`) VALUES (@accountId, @name, @value, @updatedAt)",
                new { accountId, claim.Name, claim.Value, updatedAt },
                transaction,
                cancellationToken: cancellationToken));
        }
    }

    private static async Task<IReadOnlyList<AccountProfileClaim>> GetClaimsAsync(
        MySqlConnection connection,
        string accountId,
        MySqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var claims = await connection.QueryAsync<AccountProfileClaim>(new CommandDefinition(
            "SELECT `name`, `value` FROM `account_claim` WHERE `account_id` = @accountId AND `name` IN @claimNames AND `removed_at` IS NULL ORDER BY `created_at`, `id`",
            new
            {
                accountId,
                claimNames = AccountProfileClaimTypes.Editable
            },
            transaction,
            cancellationToken: cancellationToken));
        return claims
            .GroupBy(static claim => claim.Name, StringComparer.Ordinal)
            .Select(static group => group.Last())
            .ToArray();
    }

    private static AccountProfile CreateProfile(
        string fullName,
        DateTime updatedAt,
        IReadOnlyList<AccountProfileClaim> savedClaims)
    {
        var claims = savedClaims.ToDictionary(static claim => claim.Name, StringComparer.Ordinal);
        return new AccountProfile
        {
            FullName = fullName,
            Nickname = claims.GetValueOrDefault(AccountProfileClaimTypes.Nickname)?.Value,
            Claims = AccountProfileClaimTypes.Additional
                .Where(claims.ContainsKey)
                .Select(name => claims[name])
                .ToArray(),
            UpdatedAt = new DateTimeOffset(
                DateTime.SpecifyKind(updatedAt, DateTimeKind.Utc)).ToUnixTimeSeconds()
        };
    }
}
