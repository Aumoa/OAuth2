using System.Text;

namespace OAuth2.Data;

public static class ApplicationClientIds
{
    public static string Create(string ownerSub, string applicationId, bool isOrganization)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerSub);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        var encodedSub = Convert.ToBase64String(Encoding.UTF8.GetBytes(ownerSub))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{(isOrganization ? "o" : "p")}:{encodedSub}:{applicationId}";
    }
}
