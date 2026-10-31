using System.Text;

namespace OAuth2.Data;

public static class PasswordPolicy
{
    public const int MinimumLength = 10;

    public static bool IsValid(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return false;
        }

        var length = 0;
        var uppercase = false;
        var lowercase = false;
        var digit = false;
        var special = false;
        foreach (var character in password.EnumerateRunes())
        {
            length++;
            uppercase |= character.Value is >= 'A' and <= 'Z';
            lowercase |= character.Value is >= 'a' and <= 'z';
            digit |= character.Value is >= '0' and <= '9';
            special |= Rune.IsPunctuation(character) || Rune.IsSymbol(character);
        }

        return length >= MinimumLength && uppercase && lowercase && digit && special;
    }
}
