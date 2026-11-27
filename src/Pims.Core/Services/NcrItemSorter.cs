using System.Globalization;
using System.Text.RegularExpressions;
using Pims.Core.Models;

namespace Pims.Core.Services;

public enum NcrSortDirection
{
    None = 0,
    Ascending = 1,
    Descending = 2
}

/// <summary>
/// Provides 3-state (Ascending, Descending, None) domain-aware sorting for SCADA NCR items.
/// </summary>
public static partial class NcrItemSorter
{
    [GeneratedRegex(@"(?<num>\d+)$", RegexOptions.Compiled)]
    private static partial Regex TrailingNumberRegex();

    public static IReadOnlyList<NcrItem> Sort(
        IEnumerable<NcrItem> items,
        string? columnKey,
        NcrSortDirection direction)
    {
        if (direction == NcrSortDirection.None || string.IsNullOrWhiteSpace(columnKey))
        {
            return items
                .OrderBy(x => x.ExcelRowNumber ?? int.MaxValue)
                .ThenBy(x => ExtractItemSortTuple(x.ItemNo))
                .ToList();
        }

        var asc = direction == NcrSortDirection.Ascending;

        IOrderedEnumerable<NcrItem> ordered = columnKey switch
        {
            "ItemNo" => asc
                ? items.OrderBy(x => ExtractItemSortTuple(x.ItemNo))
                : items.OrderByDescending(x => ExtractItemSortTuple(x.ItemNo)),

            "Date" => asc
                ? items.OrderBy(x => x.Date.HasValue ? 0 : 1).ThenBy(x => x.Date)
                : items.OrderBy(x => x.Date.HasValue ? 0 : 1).ThenByDescending(x => x.Date),

            "Category" => asc
                ? items.OrderBy(x => x.Category, StringComparer.OrdinalIgnoreCase)
                : items.OrderByDescending(x => x.Category, StringComparer.OrdinalIgnoreCase),

            "Type" => asc
                ? items.OrderBy(x => x.Type, StringComparer.OrdinalIgnoreCase)
                : items.OrderByDescending(x => x.Type, StringComparer.OrdinalIgnoreCase),

            "Priority" => asc
                ? items.OrderBy(x => PriorityRank(x.Priority))
                : items.OrderByDescending(x => PriorityRank(x.Priority)),

            "Section" => asc
                ? items.OrderBy(x => string.IsNullOrWhiteSpace(x.Section) ? 1 : 0)
                       .ThenBy(x => x.Section, StringComparer.OrdinalIgnoreCase)
                : items.OrderBy(x => string.IsNullOrWhiteSpace(x.Section) ? 1 : 0)
                       .ThenByDescending(x => x.Section, StringComparer.OrdinalIgnoreCase),

            "ToBeActionedBy" => asc
                ? items.OrderBy(x => string.IsNullOrWhiteSpace(x.ToBeActionedBy) ? 1 : 0)
                       .ThenBy(x => x.ToBeActionedBy, StringComparer.OrdinalIgnoreCase)
                : items.OrderBy(x => string.IsNullOrWhiteSpace(x.ToBeActionedBy) ? 1 : 0)
                       .ThenByDescending(x => x.ToBeActionedBy, StringComparer.OrdinalIgnoreCase),

            "WitnessedStatus" => asc
                ? items.OrderBy(x => x.WitnessedStatus, StringComparer.OrdinalIgnoreCase)
                : items.OrderByDescending(x => x.WitnessedStatus, StringComparer.OrdinalIgnoreCase),

            "CompletedDate" => asc
                ? items.OrderBy(x => x.CompletedDate.HasValue ? 0 : 1).ThenBy(x => x.CompletedDate)
                : items.OrderBy(x => x.CompletedDate.HasValue ? 0 : 1).ThenByDescending(x => x.CompletedDate),

            "IsDirty" => asc
                ? items.OrderByDescending(x => x.IsDirty || x.IsNew)
                : items.OrderBy(x => x.IsDirty || x.IsNew),

            _ => items.OrderBy(x => x.ExcelRowNumber ?? int.MaxValue)
        };

        return ordered
            .ThenBy(x => ExtractItemSortTuple(x.ItemNo))
            .ToList();
    }

    private static (string Prefix, int Number, string Raw) ExtractItemSortTuple(string? itemNo)
    {
        var raw = (itemNo ?? string.Empty).Trim();
        var match = TrailingNumberRegex().Match(raw);
        if (match.Success && int.TryParse(match.Groups["num"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
        {
            var prefix = raw[..match.Index];
            return (prefix.ToUpperInvariant(), num, raw);
        }

        return (raw.ToUpperInvariant(), int.MaxValue, raw);
    }

    private static int PriorityRank(string? priority) =>
        (priority ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "HIGH" => 1,
            "MEDIUM" => 2,
            "LOW" => 3,
            "TBD" => 4,
            _ => 5
        };
}
