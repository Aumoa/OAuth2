using Dapper;
using MySql.Data.MySqlClient;
using OAuth2.Data;
using OAuth2.DataTransfer;

namespace OAuth2.Repositories;

internal static class MySqlApplicationAccess
{
    // Management writes hold the membership lock until the resource update commits.
    public static async Task<string> ResolveOwnerAsync(
        MySqlConnection connection,
        MySqlTransaction? writeTransaction,
        ApplicationActor actor,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(actor.ActorAccountId)
            || ApplicationOwnerIds.IsReservedAccountId(actor.ActorAccountId))
        {
            throw new ApplicationAccessDeniedException();
        }

        if (actor.OrganizationId is null)
        {
            return actor.ActorAccountId;
        }

        const string query = """
            SELECT o.sub, m.role
            FROM organization o
            JOIN organization_member m ON m.organization_id = o.id
            WHERE o.id = @OrganizationId AND m.account_id = @ActorAccountId
            """;
        var membership = await connection.QuerySingleOrDefaultAsync<Membership>(new CommandDefinition(
            writeTransaction is null ? query : query + " FOR UPDATE",
            actor, writeTransaction, cancellationToken: cancellationToken));
        if (membership is null || !OrganizationRoles.IsSupported(membership.Role)
            || (writeTransaction is not null && !OrganizationRoles.CanManageApplications(membership.Role)))
        {
            throw new ApplicationAccessDeniedException();
        }

        return ApplicationOwnerIds.CreateForOrganization(membership.Sub);
    }

    private sealed record Membership(string Sub, string Role);
}
