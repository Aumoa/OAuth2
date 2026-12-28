using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using OAuth2.DataTransfer;

namespace OAuth2.Services;

internal sealed class HttpBackendClient(HttpClient http) : IBackendClient
{
    private static readonly JsonSerializerOptions s_JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<bool> AccountExistsAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var request = new HttpRequestMessage(
            HttpMethod.Head,
            $"/api/v1/accounts/{Uri.EscapeDataString(id)}");
        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        return true;
    }

    public Task<BackendResponse<McpProfileIdentity>> ResolveMcpProfileIdentityAsync(
        string token, CancellationToken cancellationToken) =>
        SendForValueAsync<OidcAccessTokenRequest, McpProfileIdentity>(
            HttpMethod.Post, "/api/v1/mcp/profile/identity", new() { Token = token }, cancellationToken);

    public Task<BackendResponse<AccountProfile>> PatchMcpProfileAsync(
        string accountId, PatchAccountProfileForm form, CancellationToken cancellationToken) =>
        SendForValueAsync<PatchAccountProfileForm, AccountProfile>(
            HttpMethod.Patch, $"/api/v1/mcp/profile?accountId={Uri.EscapeDataString(accountId)}", form, cancellationToken);

    public async Task<BackendResponse<AccountProfile>> GetAccountProfileAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var response = await http.GetAsync(
            $"/api/v1/accounts/profile?id={Uri.EscapeDataString(id)}",
            cancellationToken);
        return await ToBackendResponseAsync<AccountProfile>(response, cancellationToken);
    }

    public Task<BackendResponse<AccountProfile>> UpdateAccountProfileAsync(
        string id,
        UpdateAccountProfileForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(form);
        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendForValueAsync<UpdateAccountProfileForm, AccountProfile>(
            HttpMethod.Put,
            $"/api/v1/accounts/profile?id={Uri.EscapeDataString(id)}",
            form,
            cancellationToken);
    }

    public async Task<BackendBinaryResponse> GetProfileImageAsync(
        string id,
        string? version,
        string? ifNoneMatch,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        var requestUri = $"/api/v1/accounts/profile-image?id={Uri.EscapeDataString(id)}";
        if (!string.IsNullOrWhiteSpace(version))
        {
            requestUri += $"&v={Uri.EscapeDataString(version)}";
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        if (!string.IsNullOrWhiteSpace(ifNoneMatch))
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        using var response = await http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        var content = response.IsSuccessStatusCode
            && response.StatusCode != HttpStatusCode.NotModified
                ? await response.Content.ReadAsByteArrayAsync(cancellationToken)
                : null;
        return new BackendBinaryResponse(
            response.StatusCode,
            content,
            response.Content.Headers.ContentType?.ToString(),
            response.Headers.ETag?.ToString(),
            response.Headers.CacheControl?.ToString());
    }

    public async Task<BackendResponse<ProfileImageReference>> UpdateProfileImageAsync(
        string id,
        Stream content,
        string? contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(content);

        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            $"/api/v1/accounts/profile-image?id={Uri.EscapeDataString(id)}")
        {
            Content = new StreamContent(content)
        };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.TryParse(
            contentType,
            out var parsedContentType)
                ? parsedContentType
                : new MediaTypeHeaderValue("application/octet-stream");
        using var response = await http.SendAsync(request, cancellationToken);
        return await ToBackendResponseAsync<ProfileImageReference>(response, cancellationToken);
    }

    public async Task<BackendResponse> DeleteProfileImageAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"/api/v1/accounts/profile-image?id={Uri.EscapeDataString(id)}");
        using var response = await http.SendAsync(request, cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public Task<BackendResponse> CreateApplicationAsync(
        ApplicationActor actor,
        CreateApplicationForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(form);

        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendAsync(
            HttpMethod.Post,
            $"/api/v1/applications?{ApplicationActorQuery(actor)}",
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> CreateApplicationSecretAsync(
        ApplicationActor actor,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        return SendAsync(
            HttpMethod.Post,
            ApplicationSecretsUri(actor, clientId),
            new { },
            null,
            cancellationToken);
    }

    public Task<BackendResponse> CreateApplicationRoleAsync(
        ApplicationActor actor,
        string clientId,
        CreateApplicationRoleForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            HttpMethod.Post,
            ApplicationRolesUri(actor, clientId),
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> AddApplicationRoleMemberAsync(
        ApplicationActor actor,
        string clientId,
        string roleId,
        AddApplicationRoleMemberForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roleId);
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            HttpMethod.Post,
            ApplicationRoleMembersUri(actor, clientId, roleId),
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> CreateOrganizationAsync(
        string accountId,
        CreateOrganizationForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(form);

        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendAsync(
            HttpMethod.Post,
            $"/api/v1/organizations?accountId={Uri.EscapeDataString(accountId)}",
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> CreateOrganizationGroupAsync(
        string actorAccountId,
        string organizationId,
        CreateOrganizationGroupForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            HttpMethod.Post,
            OrganizationGroupsUri(actorAccountId, organizationId),
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> AddOrganizationMemberAsync(
        string actorAccountId,
        string organizationId,
        AddOrganizationMemberForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            HttpMethod.Post,
            OrganizationMembersUri(actorAccountId, organizationId),
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> AddOrganizationGroupMemberAsync(
        string actorAccountId,
        string organizationId,
        string groupId,
        AddOrganizationGroupMemberForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            HttpMethod.Post,
            OrganizationGroupMembersUri(actorAccountId, organizationId, groupId),
            form,
            null,
            cancellationToken);
    }

    public async Task<BackendResponse> DeleteApplicationAsync(
        ApplicationActor actor,
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var response = await http.DeleteAsync(
            ApplicationQueryUri(actor, id),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> DeleteApplicationSecretAsync(
        ApplicationActor actor,
        string clientId,
        long secretId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(secretId);

        using var response = await http.DeleteAsync(
            ApplicationSecretUri(actor, clientId, secretId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> DeleteApplicationRoleAsync(
        ApplicationActor actor,
        string clientId,
        string roleId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roleId);

        using var response = await http.DeleteAsync(
            ApplicationRoleUri(actor, clientId, roleId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> DeleteApplicationRoleMemberAsync(
        ApplicationActor actor,
        string clientId,
        string roleId,
        string accountId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        using var response = await http.DeleteAsync(
            ApplicationRoleMemberUri(actor, clientId, roleId, accountId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> DeleteOrganizationMemberAsync(
        string actorAccountId,
        string organizationId,
        string accountId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        using var response = await http.DeleteAsync(
            OrganizationMemberUri(actorAccountId, organizationId, accountId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> DeleteOrganizationGroupMemberAsync(
        string actorAccountId,
        string organizationId,
        string groupId,
        string accountId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        using var response = await http.DeleteAsync(
            OrganizationGroupMemberUri(
                actorAccountId,
                organizationId,
                groupId,
                accountId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public Task<BackendResponse> DeleteOrganizationAsync(
        string actorAccountId,
        string organizationId,
        DeleteOrganizationForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            HttpMethod.Delete,
            $"/api/v1/organizations/{Uri.EscapeDataString(organizationId)}?accountId={Uri.EscapeDataString(actorAccountId)}",
            form,
            null,
            cancellationToken);
    }

    public async Task<BackendResponse> GetOwnedApplicationAsync(
        ApplicationActor actor,
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var response = await http.GetAsync(
            ApplicationQueryUri(actor, id),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetOwnedApplicationsAsync(
        ApplicationActor actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        using var response = await http.GetAsync(
            $"/api/v1/applications?{ApplicationActorQuery(actor)}",
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetApplicationSecretsAsync(
        ApplicationActor actor,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        using var response = await http.GetAsync(
            ApplicationSecretsUri(actor, clientId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetApplicationRolesAsync(
        ApplicationActor actor,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        using var response = await http.GetAsync(
            ApplicationRolesUri(actor, clientId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetApplicationRoleMembersAsync(
        ApplicationActor actor,
        string clientId,
        string roleId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roleId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);

        using var response = await http.GetAsync(
            ApplicationRoleMembersUri(actor, clientId, roleId)
                + $"&page={page}&pageSize={pageSize}",
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetOrganizationAsync(
        string accountId,
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var response = await http.GetAsync(
            $"/api/v1/organizations/{Uri.EscapeDataString(id)}?accountId={Uri.EscapeDataString(accountId)}",
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetOrganizationsAsync(
        string accountId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);

        using var response = await http.GetAsync(
            $"/api/v1/organizations?accountId={Uri.EscapeDataString(accountId)}",
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetOrganizationGroupsAsync(
        string actorAccountId,
        string organizationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);

        using var response = await http.GetAsync(
            OrganizationGroupsUri(actorAccountId, organizationId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetOrganizationGroupAsync(
        string actorAccountId,
        string organizationId,
        string groupId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);

        using var response = await http.GetAsync(
            OrganizationGroupUri(actorAccountId, organizationId, groupId),
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetOrganizationGroupMembersAsync(
        string actorAccountId,
        string organizationId,
        string groupId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);

        using var response = await http.GetAsync(
            OrganizationGroupMembersUri(actorAccountId, organizationId, groupId)
                + $"&page={page}&pageSize={pageSize}",
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> GetOrganizationMembersAsync(
        string actorAccountId,
        string organizationId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);

        using var response = await http.GetAsync(
            OrganizationMembersUri(actorAccountId, organizationId)
                + $"&page={page}&pageSize={pageSize}",
            cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public Task<BackendResponse> TransferOrganizationOwnershipAsync(
        string actorAccountId,
        string organizationId,
        TransferOrganizationOwnershipForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            HttpMethod.Put,
            $"/api/v1/organizations/{Uri.EscapeDataString(organizationId)}/owner?accountId={Uri.EscapeDataString(actorAccountId)}",
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> PatchApplicationAsync(
        ApplicationActor actor,
        string id,
        PatchApplicationForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(form);

        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendAsync(
            HttpMethod.Patch,
            ApplicationQueryUri(actor, id),
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> UpdateApplicationAsync(
        ApplicationActor actor,
        string id,
        UpdateApplicationForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(form);

        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendAsync(
            HttpMethod.Put,
            ApplicationUri(actor, id),
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> UpdateOrganizationMemberAsync(
        string actorAccountId,
        string organizationId,
        string accountId,
        UpdateOrganizationMemberForm form,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(form);

        return SendAsync(
            HttpMethod.Put,
            OrganizationMemberUri(actorAccountId, organizationId, accountId),
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> RegisterAccountAsync(
        RegisterForm form,
        string? acceptLanguage,
        CancellationToken cancellationToken = default)
    {
        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendAsync(
            HttpMethod.Post,
            "/api/v1/accounts",
            form,
            acceptLanguage,
            cancellationToken);
    }

    public Task<BackendResponse<LoginResponse>> CreateAuthorizationCodeAsync(
        LoginForm form,
        CancellationToken cancellationToken = default)
    {
        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendForValueAsync<LoginForm, LoginResponse>(
            HttpMethod.Post,
            "/api/v1/authorization-codes",
            form,
            cancellationToken);
    }

    public Task<BackendResponse<OidcAuthorizationValidation>> ValidateOidcAuthorizationAsync(
        OpenId.OidcAuthorizationRequest authorization,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        return SendForValueAsync<OpenId.OidcAuthorizationRequest, OidcAuthorizationValidation>(
            HttpMethod.Post,
            "/api/v1/oidc/authorization-requests/validation",
            authorization,
            cancellationToken);
    }

    public Task<BackendResponse<OidcTokenResponse>> ExchangeOidcAuthorizationCodeAsync(
        OidcTokenExchange exchange,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        return SendForValueAsync<OidcTokenExchange, OidcTokenResponse>(
            HttpMethod.Post,
            "/api/v1/oidc/token",
            exchange,
            cancellationToken);
    }

    public Task<BackendResponse<OidcTokenResponse>> ExchangeOidcRefreshTokenAsync(
        OidcRefreshTokenExchange exchange,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchange);
        return SendForValueAsync<OidcRefreshTokenExchange, OidcTokenResponse>(
            HttpMethod.Post,
            "/api/v1/oidc/token/refresh",
            exchange,
            cancellationToken);
    }

    public Task<BackendResponse> RevokeOidcTokenAsync(
        OidcTokenRevocation revocation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(revocation);
        return SendAsync(
            HttpMethod.Post,
            "/api/v1/oidc/token/revocation",
            revocation,
            null,
            cancellationToken);
    }

    public Task<BackendResponse<Dictionary<string, JsonElement>>> GetOidcUserInfoAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        return SendForValueAsync<OidcAccessTokenRequest, Dictionary<string, JsonElement>>(
            HttpMethod.Post,
            "/api/v1/oidc/userinfo",
            new OidcAccessTokenRequest { Token = accessToken },
            cancellationToken);
    }

    public async Task<BackendResponse<OidcJsonWebKeySet>> GetOidcJsonWebKeysAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync("/api/v1/oidc/jwks", cancellationToken);
        return await ToBackendResponseAsync<OidcJsonWebKeySet>(response, cancellationToken);
    }

    public Task<BackendResponse> CreateAuthorizationCodeFromRememberedSessionAsync(
        RememberedLoginForm form,
        CancellationToken cancellationToken = default)
    {
        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendAsync(
            HttpMethod.Post,
            "/api/v1/authorization-codes/remembered",
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> RevokeRememberedSessionAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        return SendAsync(
            HttpMethod.Delete,
            "/api/v1/remembered-sessions",
            new RememberedSessionRevocation { Token = token },
            null,
            cancellationToken);
    }

    public Task<BackendResponse> VerifyEmailAsync(
        EmailVerificationForm form,
        CancellationToken cancellationToken = default)
    {
        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendAsync(
            HttpMethod.Put,
            "/api/v1/email-verifications",
            form,
            null,
            cancellationToken);
    }

    public Task<BackendResponse> CreateEmailVerificationDeliveryAsync(
        EmailVerificationResendForm form,
        string? acceptLanguage,
        CancellationToken cancellationToken = default)
    {
        if (!form.Verify(out _))
        {
            throw new ArgumentException("Form verification failed.", nameof(form));
        }

        return SendAsync(
            HttpMethod.Post,
            "/api/v1/email-verification-deliveries",
            form,
            acceptLanguage,
            cancellationToken);
    }

    public async Task<BackendResponse<GrantedUserInfo>> ExchangeAuthorizationCodeAsync(
        AuthorizationCodeExchange exchange,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exchange);

        using var response = await http.PostAsJsonAsync(
            "/api/v1/authorization-grants",
            exchange,
            cancellationToken);
        var content = response.Content.Headers.ContentLength == 0
            ? null
            : await response.Content.ReadAsStringAsync(cancellationToken);
        var value = response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(content)
            ? JsonSerializer.Deserialize<GrantedUserInfo>(content, s_JsonOptions)
            : null;

        return new BackendResponse<GrantedUserInfo>(
            response.StatusCode,
            value,
            content,
            response.Content.Headers.ContentType?.ToString());
    }

    public async Task<BackendResponse> ListOfflineAccessAsync(string accountId, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync($"/api/v1/offline-access?accountId={Uri.EscapeDataString(accountId)}", cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    public async Task<BackendResponse> RevokeOfflineAccessAsync(string accountId, string clientId, CancellationToken cancellationToken = default)
    {
        var uri = $"/api/v1/offline-access?accountId={Uri.EscapeDataString(accountId)}&clientId={Uri.EscapeDataString(clientId)}";
        using var response = await http.DeleteAsync(uri, cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    private async Task<BackendResponse> SendAsync<T>(
        HttpMethod method,
        string requestUri,
        T body,
        string? acceptLanguage,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, requestUri)
        {
            Content = JsonContent.Create(body)
        };

        if (!string.IsNullOrWhiteSpace(acceptLanguage))
        {
            request.Headers.TryAddWithoutValidation("Accept-Language", acceptLanguage);
        }

        using var response = await http.SendAsync(request, cancellationToken);
        return await ToBackendResponseAsync(response, cancellationToken);
    }

    private async Task<BackendResponse<TResponse>> SendForValueAsync<TRequest, TResponse>(
        HttpMethod method,
        string requestUri,
        TRequest body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, requestUri)
        {
            Content = JsonContent.Create(body)
        };
        using var response = await http.SendAsync(request, cancellationToken);
        return await ToBackendResponseAsync<TResponse>(response, cancellationToken);
    }

    private static string ApplicationActorQuery(ApplicationActor actor)
    {
        var query = $"actorAccountId={Uri.EscapeDataString(actor.ActorAccountId)}";
        return actor.OrganizationId is null
            ? query
            : $"{query}&organizationId={Uri.EscapeDataString(actor.OrganizationId)}";
    }

    private static string ApplicationQueryUri(ApplicationActor actor, string id) =>
        $"/api/v1/applications?{ApplicationActorQuery(actor)}&clientId={Uri.EscapeDataString(id)}";

    private static string ApplicationUri(ApplicationActor actor, string id) =>
        $"/api/v1/applications/{Uri.EscapeDataString(id)}?{ApplicationActorQuery(actor)}";

    private static string ApplicationSecretsUri(ApplicationActor actor, string clientId) =>
        $"/api/v1/application-secrets?clientId={Uri.EscapeDataString(clientId)}&{ApplicationActorQuery(actor)}";

    private static string ApplicationSecretUri(ApplicationActor actor, string clientId, long secretId) =>
        $"/api/v1/application-secrets/{secretId}?clientId={Uri.EscapeDataString(clientId)}&{ApplicationActorQuery(actor)}";

    private static string ApplicationRolesUri(ApplicationActor actor, string clientId) =>
        $"/api/v1/application-roles?{ApplicationRolesQuery(actor, clientId)}";

    private static string ApplicationRoleUri(ApplicationActor actor, string clientId, string roleId) =>
        $"/api/v1/application-roles?{ApplicationRolesQuery(actor, clientId)}&roleId={Uri.EscapeDataString(roleId)}";

    private static string ApplicationRoleMembersUri(
        ApplicationActor actor,
        string clientId,
        string roleId) =>
        $"/api/v1/application-roles/members?{ApplicationRolesQuery(actor, clientId)}&roleId={Uri.EscapeDataString(roleId)}";

    private static string ApplicationRoleMemberUri(
        ApplicationActor actor,
        string clientId,
        string roleId,
        string accountId) =>
        $"{ApplicationRoleMembersUri(actor, clientId, roleId)}&memberAccountId={Uri.EscapeDataString(accountId)}";

    private static string ApplicationRolesQuery(ApplicationActor actor, string clientId) =>
        $"{ApplicationActorQuery(actor)}&clientId={Uri.EscapeDataString(clientId)}";

    private static string OrganizationMembersUri(string actorAccountId, string organizationId) =>
        $"/api/v1/organizations/{Uri.EscapeDataString(organizationId)}/members?accountId={Uri.EscapeDataString(actorAccountId)}";

    private static string OrganizationGroupsUri(string actorAccountId, string organizationId) =>
        $"/api/v1/organizations/{Uri.EscapeDataString(organizationId)}/groups?accountId={Uri.EscapeDataString(actorAccountId)}";

    private static string OrganizationGroupUri(
        string actorAccountId,
        string organizationId,
        string groupId) =>
        $"/api/v1/organizations/{Uri.EscapeDataString(organizationId)}/groups/{Uri.EscapeDataString(groupId)}?accountId={Uri.EscapeDataString(actorAccountId)}";

    private static string OrganizationGroupMembersUri(
        string actorAccountId,
        string organizationId,
        string groupId) =>
        $"/api/v1/organizations/{Uri.EscapeDataString(organizationId)}/groups/{Uri.EscapeDataString(groupId)}/members?accountId={Uri.EscapeDataString(actorAccountId)}";

    private static string OrganizationGroupMemberUri(
        string actorAccountId,
        string organizationId,
        string groupId,
        string accountId) =>
        $"{OrganizationGroupMembersUri(actorAccountId, organizationId, groupId)}&memberAccountId={Uri.EscapeDataString(accountId)}";

    private static string OrganizationMemberUri(
        string actorAccountId,
        string organizationId,
        string accountId) =>
        $"{OrganizationMembersUri(actorAccountId, organizationId)}&memberAccountId={Uri.EscapeDataString(accountId)}";

    private static async Task<BackendResponse> ToBackendResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var content = response.Content.Headers.ContentLength == 0
            ? null
            : await response.Content.ReadAsStringAsync(cancellationToken);

        return new BackendResponse(
            response.StatusCode,
            content,
            response.Content.Headers.ContentType?.ToString());
    }

    private static async Task<BackendResponse<T>> ToBackendResponseAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var content = response.Content.Headers.ContentLength == 0
            ? null
            : await response.Content.ReadAsStringAsync(cancellationToken);
        var value = response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(content)
            ? JsonSerializer.Deserialize<T>(content, s_JsonOptions)
            : default;
        return new BackendResponse<T>(
            response.StatusCode,
            value,
            content,
            response.Content.Headers.ContentType?.ToString());
    }
}
