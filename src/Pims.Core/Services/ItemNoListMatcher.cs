using System.Globalization;
using System.Text.RegularExpressions;

namespace Pims.Core.Services;

/// <summary>
/// Parses comma/newline Item No lists and matches against full Item Nos or trailing numbers.
/// </summary>
public static partial class ItemNoListMatcher
{
    [GeneratedRegex(@"^(?<prefix>.*?)(?<num>\d+)$", RegexOptions.Compiled)]
    private static partial Regex TrailingDigitsRegex();

    public static IReadOnlyList<string> ParseTokens(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw
            .Split([',', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool MatchesAny(string? itemNo, IReadOnlyList<string> tokens)
    {
        if (string.IsNullOrWhiteSpace(itemNo) || tokens.Count == 0)
        {
            return false;
        }

        var trimmedItemNo = itemNo.Trim();
        var itemTrailing = TryGetTrailingNumber(trimmedItemNo, out var itemNumber) ? itemNumber : (int?)null;

        foreach (var token in tokens)
        {
            if (string.Equals(trimmedItemNo, token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (IsDigitsOnly(token) &&
                int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tokenNumber) &&
                itemTrailing == tokenNumber)
            {
                return true;
            }
        }

        return false;
    }

    public static bool TryGetTrailingNumber(string? itemNo, out int number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(itemNo))
        {
            return false;
        }

        var match = TrailingDigitsRegex().Match(itemNo.Trim());
        if (!match.Success)
        {
            return false;
        }

        return int.TryParse(match.Groups["num"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
    }

    private static bool IsDigitsOnly(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
