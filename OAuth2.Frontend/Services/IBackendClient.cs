using OAuth2.DataTransfer;

namespace OAuth2.Services;

public interface IBackendClient
{
    Task<bool> AccountExistsAsync(string id, CancellationToken cancellationToken = default);

    Task<BackendResponse<McpProfileIdentity>> ResolveMcpProfileIdentityAsync(string token, CancellationToken cancellationToken);

    Task<BackendResponse<AccountProfile>> PatchMcpProfileAsync(string accountId, PatchAccountProfileForm form, CancellationToken cancellationToken);

    Task<BackendResponse<AccountProfile>> GetAccountProfileAsync(
        string id,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<AccountProfile>> UpdateAccountProfileAsync(
        string id,
        UpdateAccountProfileForm form,
        CancellationToken cancellationToken = default);

    Task<BackendBinaryResponse> GetProfileImageAsync(
        string id,
        string? version,
        string? ifNoneMatch,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<ProfileImageReference>> UpdateProfileImageAsync(
        string id,
        Stream content,
        string? contentType,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> DeleteProfileImageAsync(
        string id,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> CreateApplicationAsync(
        ApplicationActor actor,
        CreateApplicationForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> CreateApplicationSecretAsync(
        ApplicationActor actor,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> CreateApplicationRoleAsync(
        ApplicationActor actor,
        string clientId,
        CreateApplicationRoleForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> AddApplicationRoleMemberAsync(
        ApplicationActor actor,
        string clientId,
        string roleId,
        AddApplicationRoleMemberForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> CreateOrganizationAsync(
        string accountId,
        CreateOrganizationForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> CreateOrganizationGroupAsync(
        string actorAccountId,
        string organizationId,
        CreateOrganizationGroupForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> AddOrganizationMemberAsync(
        string actorAccountId,
        string organizationId,
        AddOrganizationMemberForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> AddOrganizationGroupMemberAsync(
        string actorAccountId,
        string organizationId,
        string groupId,
        AddOrganizationGroupMemberForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> DeleteApplicationAsync(
        ApplicationActor actor,
        string id,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> DeleteApplicationSecretAsync(
        ApplicationActor actor,
        string clientId,
        long secretId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> DeleteApplicationRoleAsync(
        ApplicationActor actor,
        string clientId,
        string roleId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> DeleteApplicationRoleMemberAsync(
        ApplicationActor actor,
        string clientId,
        string roleId,
        string accountId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> DeleteOrganizationMemberAsync(
        string actorAccountId,
        string organizationId,
        string accountId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> DeleteOrganizationGroupMemberAsync(
        string actorAccountId,
        string organizationId,
        string groupId,
        string accountId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> DeleteOrganizationAsync(
        string actorAccountId,
        string organizationId,
        DeleteOrganizationForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetOwnedApplicationAsync(
        ApplicationActor actor,
        string id,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetOwnedApplicationsAsync(
        ApplicationActor actor,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetApplicationSecretsAsync(
        ApplicationActor actor,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetApplicationRolesAsync(
        ApplicationActor actor,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetApplicationRoleMembersAsync(
        ApplicationActor actor,
        string clientId,
        string roleId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetOrganizationAsync(
        string accountId,
        string id,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetOrganizationsAsync(
        string accountId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetOrganizationGroupsAsync(
        string actorAccountId,
        string organizationId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetOrganizationGroupAsync(
        string actorAccountId,
        string organizationId,
        string groupId,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetOrganizationGroupMembersAsync(
        string actorAccountId,
        string organizationId,
        string groupId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> GetOrganizationMembersAsync(
        string actorAccountId,
        string organizationId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> TransferOrganizationOwnershipAsync(
        string actorAccountId,
        string organizationId,
        TransferOrganizationOwnershipForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> PatchApplicationAsync(
        ApplicationActor actor,
        string id,
        PatchApplicationForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> UpdateApplicationAsync(
        ApplicationActor actor,
        string id,
        UpdateApplicationForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> UpdateOrganizationMemberAsync(
        string actorAccountId,
        string organizationId,
        string accountId,
        UpdateOrganizationMemberForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> RegisterAccountAsync(
        RegisterForm form,
        string? acceptLanguage,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<LoginResponse>> CreateAuthorizationCodeAsync(
        LoginForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<OidcAuthorizationValidation>> ValidateOidcAuthorizationAsync(
        OpenId.OidcAuthorizationRequest authorization,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<OidcTokenResponse>> ExchangeOidcAuthorizationCodeAsync(
        OidcTokenExchange exchange,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<OidcTokenResponse>> ExchangeOidcRefreshTokenAsync(
        OidcRefreshTokenExchange exchange,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> RevokeOidcTokenAsync(
        OidcTokenRevocation revocation,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<Dictionary<string, System.Text.Json.JsonElement>>> GetOidcUserInfoAsync(
        string accessToken,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<OidcJsonWebKeySet>> GetOidcJsonWebKeysAsync(
        CancellationToken cancellationToken = default);

    Task<BackendResponse> CreateAuthorizationCodeFromRememberedSessionAsync(
        RememberedLoginForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> RevokeRememberedSessionAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> ListOfflineAccessAsync(string accountId, CancellationToken cancellationToken = default);

    Task<BackendResponse> RevokeOfflineAccessAsync(string accountId, string clientId, CancellationToken cancellationToken = default);

    Task<BackendResponse> VerifyEmailAsync(
        EmailVerificationForm form,
        CancellationToken cancellationToken = default);

    Task<BackendResponse> CreateEmailVerificationDeliveryAsync(
        EmailVerificationResendForm form,
        string? acceptLanguage,
        CancellationToken cancellationToken = default);

    Task<BackendResponse<GrantedUserInfo>> ExchangeAuthorizationCodeAsync(
        AuthorizationCodeExchange exchange,
        CancellationToken cancellationToken = default);
}
