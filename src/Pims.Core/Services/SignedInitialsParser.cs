namespace Pims.Core.Services;

/// <summary>
/// Normalizes Column M ("Signed") signatory initial lists, cleaning Excel _x000D_ artifacts,
/// stray carriage returns, tabs, commas, and whitespace.
/// </summary>
public static class SignedInitialsParser
{
    private static readonly char[] Separators = ['\r', '\n', ',', ';', '\t'];

    public static IReadOnlyList<string> Parse(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return [];
        }

        var cleaned = rawValue
            .Replace("_x000D_", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("_x000A_", "\n", StringComparison.OrdinalIgnoreCase);

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var token in cleaned.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = token.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }

            // Normalize to uppercase initials (e.g. "km" -> "KM")
            var normalized = trimmed.ToUpperInvariant();
            if (seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    public static string Format(IEnumerable<string> initials)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in initials)
        {
            foreach (var parsed in Parse(raw))
            {
                if (seen.Add(parsed))
                {
                    list.Add(parsed);
                }
            }
        }

        return string.Join("\n", list);
    }

    public static string Normalize(string? rawValue) => Format(Parse(rawValue));

    public static string Toggle(string? currentSigned, string initial)
    {
        var normalizedTarget = initial.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(normalizedTarget))
        {
            return Normalize(currentSigned);
        }

        var list = Parse(currentSigned).ToList();
        var existingIndex = list.FindIndex(x => string.Equals(x, normalizedTarget, StringComparison.OrdinalIgnoreCase));
        if (existingIndex >= 0)
        {
            list.RemoveAt(existingIndex);
        }
        else
        {
            list.Add(normalizedTarget);
        }

        return Format(list);
    }

    public static string AddGroup(string? currentSigned, IEnumerable<string> groupInitials)
    {
        var list = Parse(currentSigned).ToList();
        list.AddRange(groupInitials);
        return Format(list);
    }
}
