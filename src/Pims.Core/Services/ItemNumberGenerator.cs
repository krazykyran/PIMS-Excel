using System.Globalization;
using System.Text.RegularExpressions;

namespace Pims.Core.Services;

/// <summary>
/// Generates the next sequential NCR item number (e.g., SFAT-NCR-622 -> SFAT-NCR-623).
/// </summary>
public static partial class ItemNumberGenerator
{
    [GeneratedRegex(@"^(?<prefix>.*?)(?<num>\d+)$", RegexOptions.Compiled)]
    private static partial Regex TrailingDigitsRegex();

    public static string NextItemNo(IEnumerable<string> existingItemNumbers, string defaultPrefix = "SFAT-NCR-", int defaultStart = 100)
    {
        var maxNumber = defaultStart - 1;
        var detectedPrefix = defaultPrefix;
        var minWidth = 3;

        foreach (var itemNo in existingItemNumbers)
        {
            if (string.IsNullOrWhiteSpace(itemNo))
            {
                continue;
            }

            var match = TrailingDigitsRegex().Match(itemNo.Trim());
            if (!match.Success)
            {
                continue;
            }

            if (int.TryParse(match.Groups["num"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
            {
                if (num > maxNumber)
                {
                    maxNumber = num;
                    detectedPrefix = match.Groups["prefix"].Value;
                    minWidth = Math.Max(minWidth, match.Groups["num"].Value.Length);
                }
            }
        }

        var next = maxNumber + 1;
        return $"{detectedPrefix}{next.ToString(CultureInfo.InvariantCulture).PadLeft(minWidth, '0')}";
    }
}
