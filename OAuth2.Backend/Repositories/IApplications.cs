using OAuth2.Data;
using OAuth2.DataTransfer;

namespace OAuth2.Repositories;

public interface IApplications
{
    Task<OAuthApplication?> AddApplicationAsync(
        string id,
        ApplicationActor actor,
        string name,
        string applicationType,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteApplicationAsync(
        string id,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<OAuthApplicationConfiguration?> GetApplicationAsync(
        string id,
        CancellationToken cancellationToken = default);

    Task<OAuthApplicationConfiguration?> GetOwnedApplicationAsync(
        string id,
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OAuthApplication>> GetOwnedApplicationsAsync(
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<ApplicationSettingsPatchStatus> PatchApplicationAsync(
        string id,
        ApplicationActor actor,
        PatchApplicationForm form,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateApplicationAsync(
        string id,
        ApplicationActor actor,
        IReadOnlyCollection<string> redirectUris,
        IReadOnlyCollection<string> allowedScopes,
        GroupClaimMapping? groupClaimMapping,
        CancellationToken cancellationToken = default);
}
