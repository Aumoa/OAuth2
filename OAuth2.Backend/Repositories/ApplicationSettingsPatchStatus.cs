namespace OAuth2.Repositories;

public enum ApplicationSettingsPatchStatus
{
    Updated,
    NotFound,
    RedirectUriUnsupportedForApplicationType,
    GroupClaimScopeRequired
}
