using System;
using System.Linq;

namespace BookActivity.Domain.Commands.BookCommands.Validations;

public static class IsbnValidation
{
    public static string Normalize(string value) => value.Replace("-", "").Replace(" ", "").ToUpperInvariant();

    public static bool IsValid(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return true;
        if (value.Trim().Length > 17 || value.Any(c => !char.IsAsciiDigit(c) && c != '-' && c != ' ' && c != 'X' && c != 'x'))
            return false;

        var digits = Normalize(value);
        if (digits.Length == 10 && digits.Take(9).All(char.IsAsciiDigit) &&
            (char.IsAsciiDigit(digits[9]) || digits[9] == 'X'))
            return digits.Select((c, index) => (c == 'X' ? 10 : c - '0') * (10 - index)).Sum() % 11 == 0;
        if (digits.Length == 13 && digits.All(char.IsAsciiDigit) && (digits.StartsWith("978") || digits.StartsWith("979")))
            return digits.Select((c, index) => (c - '0') * (index % 2 == 0 ? 1 : 3)).Sum() % 10 == 0;
        return false;
    }
}
