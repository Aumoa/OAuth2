using System.Diagnostics.CodeAnalysis;

namespace OAuth2.DataTransfer;

public sealed record PatchAccountProfileForm
{
    public string? FullName { get; init; }
    public string? Nickname { get; init; }
    public IReadOnlyList<AccountProfileClaim>? Claims { get; init; }

    public bool Verify([NotNullWhen(false)] out string? error)
    {
        if (FullName is null && Nickname is null && Claims is null)
        {
            error = "Supply at least one profile field.";
            return false;
        }
        return UpdateAccountProfileForm.VerifyFields(FullName, Nickname, Claims, requireAll: false, out error);
    }
}
