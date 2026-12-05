using OAuth2.Data;
using OAuth2.DataTransfer;

namespace OAuth2.Repositories;

public interface IApplicationRoles
{
    const int MaxRoles = 100;

    Task<IReadOnlyList<(OAuthApplicationRole Role, long MemberCount)>?> GetRolesAsync(
        string clientId,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<(ApplicationRoleMutationStatus Status, OAuthApplicationRole? Role)> AddRoleAsync(
        string clientId,
        ApplicationActor actor,
        string roleId,
        string name,
        CancellationToken cancellationToken = default);

    Task<ApplicationRoleMutationStatus> DeleteRoleAsync(
        string clientId,
        ApplicationActor actor,
        string roleId,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<OAuthApplicationRoleMember> Items, long TotalCount)?> GetMembersAsync(
        string clientId,
        ApplicationActor actor,
        string roleId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<ApplicationRoleMutationStatus> AddMemberAsync(
        string clientId,
        ApplicationActor actor,
        string roleId,
        string accountIdentifier,
        CancellationToken cancellationToken = default);

    Task<ApplicationRoleMutationStatus> DeleteMemberAsync(
        string clientId,
        ApplicationActor actor,
        string roleId,
        string accountId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetAssignedRoleIdsAsync(
        string clientId,
        string accountId,
        CancellationToken cancellationToken = default);
}
