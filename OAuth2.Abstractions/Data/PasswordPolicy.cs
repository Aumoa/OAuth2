namespace OAuth2.Data;

public static class PasswordPolicy
{
    public const int MinimumLength = 10;

    public static bool IsValid(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumLength)
        {
            return false;
        }

        var uppercase = false;
        var lowercase = false;
        var digit = false;
        var special = false;
        foreach (var character in password)
        {
            if (character is < '!' or > '~')
            {
                return false;
            }

            uppercase |= character is >= 'A' and <= 'Z';
            lowercase |= character is >= 'a' and <= 'z';
            digit |= character is >= '0' and <= '9';
            special |= !char.IsAsciiLetterOrDigit(character);
        }

        return uppercase && lowercase && digit && special;
    }
}
