using Pims.Core.Models;

namespace Pims.Core.Services;

/// <summary>
/// Computes close-out progress metrics matching and expanding the "NCR Stats" worksheet.
/// </summary>
public static class NcrStatsCalculator
{
    private static readonly string[] CanonicalOwners = ["SGA", "CRC", "GHD/WTA", "JHG", "Other"];

    private static readonly string[] CanonicalStatuses =
    [
        "Witnessed",
        "Witnessed / Doc Only",
        "Doc Only",
        "Not Ready",
        "Ready",
        "TBC @ SAT",
        "N/A",
        "RFIP"
    ];

    public static NcrDashboardStats Calculate(IEnumerable<NcrItem> sourceItems, int topSectionLimit = 10)
    {
        var items = sourceItems.ToList();
        var total = items.Count;

        var totalRow = BuildOwnerRow("Total", items, isTotalRow: true);

        var ownerRows = new List<OwnerStatsRow> { totalRow };
        var matchedOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var owner in CanonicalOwners)
        {
            var bucket = items
                .Where(x => string.Equals(x.ToBeActionedBy?.Trim(), owner, StringComparison.OrdinalIgnoreCase))
                .ToList();
            ownerRows.Add(BuildOwnerRow(owner, bucket, isTotalRow: false));
            matchedOwners.Add(owner);
        }

        // Include any additional or unassigned action owners so totals always reconcile 100%
        var extraGroups = items
            .Where(x => string.IsNullOrWhiteSpace(x.ToBeActionedBy) || !matchedOwners.Contains(x.ToBeActionedBy.Trim()))
            .GroupBy(x => string.IsNullOrWhiteSpace(x.ToBeActionedBy) ? "(Unassigned)" : x.ToBeActionedBy.Trim(), StringComparer.OrdinalIgnoreCase);

        foreach (var group in extraGroups.OrderByDescending(g => g.Count()))
        {
            ownerRows.Add(BuildOwnerRow(group.Key, group.ToList(), isTotalRow: false));
        }

        var openItems = items.Where(x => x.IsOpen).ToList();
        var topOpenSections = openItems
            .GroupBy(x => string.IsNullOrWhiteSpace(x.Section) ? "(Unspecified)" : x.Section.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Take(topSectionLimit)
            .Select(g => new NamedCount
            {
                Name = g.Key,
                Count = g.Count(),
                Percentage = openItems.Count == 0 ? 0d : Math.Round((double)g.Count() / openItems.Count * 100d, 1)
            })
            .ToList();

        var statusCounts = new List<NamedCount>();
        foreach (var status in CanonicalStatuses)
        {
            var count = items.Count(x => Eq(x.WitnessedStatus, status));
            if (count > 0)
            {
                statusCounts.Add(new NamedCount
                {
                    Name = status,
                    Count = count,
                    Percentage = total == 0 ? 0d : Math.Round((double)count / total * 100d, 1)
                });
            }
        }

        var uncategorizedStatusCount = items.Count(x =>
            string.IsNullOrWhiteSpace(x.WitnessedStatus) ||
            !CanonicalStatuses.Any(s => Eq(s, x.WitnessedStatus)));

        if (uncategorizedStatusCount > 0)
        {
            statusCounts.Add(new NamedCount
            {
                Name = "(Other / Blank)",
                Count = uncategorizedStatusCount,
                Percentage = total == 0 ? 0d : Math.Round((double)uncategorizedStatusCount / total * 100d, 1)
            });
        }

        var highPriorityOpen = openItems.Count(x => Eq(x.Priority, "High"));
        var notReadySat = items.Count(x => Eq(x.WitnessedStatus, "Not Ready") && Eq(x.Type, "SAT"));

        return new NcrDashboardStats
        {
            TotalItems = total,
            ClosedItems = totalRow.ClosedCount,
            NotReadyTotal = totalRow.NotReady,
            NotReadyNc = totalRow.NotReadyNc,
            NotReadyCr = totalRow.NotReadyCr,
            NotReadyNote = totalRow.NotReadyNote,
            NotReadySat = notReadySat,
            ReadyCount = totalRow.Ready,
            WitnessedCount = totalRow.Witnessed,
            WitnessedDocOnlyCount = totalRow.WitnessedDocOnly,
            DocOnlyCount = totalRow.DocOnly,
            TbcAtSatCount = totalRow.TbcAtSat,
            NotApplicableCount = totalRow.NotApplicable,
            RfipCount = totalRow.Rfip,
            HighPriorityOpenCount = highPriorityOpen,
            OwnerBreakdown = ownerRows,
            TopOpenSections = topOpenSections,
            StatusDistribution = statusCounts,
            BurnDownSeries = BuildBurnDown(items)
        };
    }

    private static OwnerStatsRow BuildOwnerRow(string owner, IReadOnlyList<NcrItem> bucket, bool isTotalRow)
    {
        var notReady = bucket.Where(x => Eq(x.WitnessedStatus, "Not Ready")).ToList();

        return new OwnerStatsRow
        {
            Owner = owner,
            IsTotalRow = isTotalRow,
            NotReady = notReady.Count,
            NotReadyNc = notReady.Count(x => Eq(x.Type, "NC")),
            NotReadyCr = notReady.Count(x => Eq(x.Type, "CR")),
            NotReadyNote = notReady.Count(x => Eq(x.Type, "Note")),
            Ready = bucket.Count(x => Eq(x.WitnessedStatus, "Ready")),
            Witnessed = bucket.Count(x => Eq(x.WitnessedStatus, "Witnessed")),
            WitnessedDocOnly = bucket.Count(x => Eq(x.WitnessedStatus, "Witnessed / Doc Only")),
            DocOnly = bucket.Count(x => Eq(x.WitnessedStatus, "Doc Only")),
            TbcAtSat = bucket.Count(x => Eq(x.WitnessedStatus, "TBC @ SAT")),
            NotApplicable = bucket.Count(x => Eq(x.WitnessedStatus, "N/A")),
            Rfip = bucket.Count(x => Eq(x.WitnessedStatus, "RFIP")),
            Total = bucket.Count
        };
    }

    private static IReadOnlyList<BurnDownPoint> BuildBurnDown(IReadOnlyList<NcrItem> items)
    {
        var raisedByDate = items
            .Where(x => x.Date.HasValue)
            .GroupBy(x => x.Date!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        var closedByDate = items
            .Where(x => x.IsClosed && (x.CompletedDate.HasValue || x.Date.HasValue))
            .GroupBy(x => x.CompletedDate ?? x.Date!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        var allDates = raisedByDate.Keys.Union(closedByDate.Keys).OrderBy(d => d).ToList();
        var points = new List<BurnDownPoint>(allDates.Count);
        var cumRaised = 0;
        var cumClosed = 0;

        foreach (var date in allDates)
        {
            if (raisedByDate.TryGetValue(date, out var r)) cumRaised += r;
            if (closedByDate.TryGetValue(date, out var c)) cumClosed += c;
            points.Add(new BurnDownPoint
            {
                Date = date,
                CumulativeRaised = cumRaised,
                CumulativeClosed = cumClosed
            });
        }

        return points;
    }

    private static bool Eq(string? a, string b) =>
        string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);
}
