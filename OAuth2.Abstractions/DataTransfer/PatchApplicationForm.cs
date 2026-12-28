using System.Diagnostics.CodeAnalysis;
using OAuth2.Data;

namespace OAuth2.DataTransfer;

public sealed record PatchApplicationForm
{
    public IReadOnlyList<string>? RedirectUris { get; init; }

    public IReadOnlyList<string>? AllowedScopes { get; init; }

    public GroupClaimMapping? GroupClaimMapping { get; init; }

    public bool ClearGroupClaimMapping { get; init; }

    public bool Verify([NotNullWhen(false)] out string? error)
    {
        if (RedirectUris is null && AllowedScopes is null && GroupClaimMapping is null && !ClearGroupClaimMapping)
        {
            error = "body must specify at least one application setting to update";
            return false;
        }

        if (GroupClaimMapping is not null && ClearGroupClaimMapping)
        {
            error = "body cannot set and clear groupClaimMapping together";
            return false;
        }

        if (RedirectUris is not null && !UpdateApplicationForm.VerifyRedirectUris(RedirectUris, out error))
        {
            return false;
        }

        if (AllowedScopes is not null && !UpdateApplicationForm.VerifyAllowedScopes(AllowedScopes, out error))
        {
            return false;
        }

        return UpdateApplicationForm.VerifyGroupClaimMapping(GroupClaimMapping, AllowedScopes, out error);
    }
}
