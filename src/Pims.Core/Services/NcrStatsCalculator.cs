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
        "Waiting",
        "TBC @ SAT",
        "N/A",
        "RFIP",
        "Variation"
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
        var burnDown = BuildBurnDown(items);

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
            WaitingCount = totalRow.Waiting,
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
            BurnDownSeries = burnDown,
            Forecast = BuildForecast(items, burnDown)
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
            Waiting = bucket.Count(x => Eq(x.WitnessedStatus, "Waiting")),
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
        // Ignore impossible future close dates so a typo like 2027-11-17 cannot become "last event".
        var asOf = DateOnly.FromDateTime(DateTime.Today);
        var (raisedByDate, closedByDate) = BuildDailyCounts(items, asOf);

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

    /// <summary>
    /// Simple ETA from CompletedDate only (raised dates are irrelevant):
    /// 1) Last event = latest CompletedDate among closed items (≤ today)
    /// 2) Close rate = count of CompletedDates in (lastEvent − 30d, lastEvent] / 30
    /// 3) Project remaining open (!IsClosed) from lastEvent at that rate until open = 0
    /// </summary>
    public static BurnDownForecast BuildForecast(
        IReadOnlyList<NcrItem> items,
        IReadOnlyList<BurnDownPoint> burnDown,
        int lookbackDays = BurnDownForecast.DefaultLookbackDays,
        DateOnly? asOf = null)
    {
        var forecast = new BurnDownForecast { LookbackDays = lookbackDays };
        var today = asOf ?? DateOnly.FromDateTime(DateTime.Today);

        var openNow = items.Count(x => !x.IsClosed);
        forecast.CurrentOpen = openNow;

        var completedDates = items
            .Where(x => x.IsClosed && x.CompletedDate.HasValue)
            .Select(x => x.CompletedDate!.Value)
            .Where(d => d <= today && d.Year >= 2000)
            .ToList();

        if (openNow == 0)
        {
            forecast.EstimatedClearDate = completedDates.Count > 0
                ? completedDates.Max()
                : burnDown.Count > 0 ? burnDown[^1].Date : null;
            forecast.StatusMessage = "Backlog cleared";
            return forecast;
        }

        if (completedDates.Count == 0)
        {
            forecast.StatusMessage = "No clear ETA — no CompletedDate closes to measure a rate";
            return forecast;
        }

        // Anchor exclusively on the last completed-date event — never on a raised date.
        var windowEnd = completedDates.Max();
        var windowStart = windowEnd.AddDays(-lookbackDays);
        var closesInLookback = completedDates.Count(d => d > windowStart && d <= windowEnd);
        var closedPerDay = closesInLookback / (double)Math.Max(1, lookbackDays);

        forecast.ClosesInLookback = closesInLookback;
        forecast.ClosedPerDay = closedPerDay;

        if (closedPerDay <= 0)
        {
            forecast.StatusMessage =
                $"No clear ETA — 0 CompletedDate closes in the {lookbackDays} days to {windowEnd:dd MMM yyyy} (indicative)";
            return forecast;
        }

        var daysToClear = (int)Math.Ceiling(openNow / closedPerDay);
        var clearDate = windowEnd.AddDays(daysToClear);
        forecast.EstimatedClearDate = clearDate;

        // Chart overlay: hold raised flat; climb closed from history-as-of last completed event.
        var closedAtAnchor = CumulativeClosedAsOf(burnDown, windowEnd);
        var cumRaised = closedAtAnchor + openNow;
        var cumClosed = (double)closedAtAnchor;
        var points = new List<BurnDownPoint>(daysToClear);

        for (var day = 1; day <= daysToClear; day++)
        {
            cumClosed = Math.Min(cumRaised, cumClosed + closedPerDay);
            if (day == daysToClear)
            {
                cumClosed = cumRaised;
            }

            points.Add(new BurnDownPoint
            {
                Date = windowEnd.AddDays(day),
                CumulativeRaised = cumRaised,
                CumulativeClosed = (int)Math.Round(cumClosed)
            });
        }

        forecast.ForecastPoints = points;
        forecast.StatusMessage =
            $"Est. clear: {clearDate:dd MMM yyyy} " +
            $"({closesInLookback} completed / {lookbackDays} days to {windowEnd:dd MMM yyyy} " +
            $"= {closedPerDay:0.00}/day · open {openNow} · indicative)";
        return forecast;
    }

    /// <summary>Cumulative closed on <paramref name="date"/> (step-holds between sparse burn-down events).</summary>
    internal static int CumulativeClosedAsOf(IReadOnlyList<BurnDownPoint> burnDown, DateOnly date)
    {
        BurnDownPoint? last = null;
        foreach (var point in burnDown)
        {
            if (point.Date > date)
            {
                break;
            }

            last = point;
        }

        return last?.CumulativeClosed ?? 0;
    }

    private static (Dictionary<DateOnly, int> RaisedByDate, Dictionary<DateOnly, int> ClosedByDate) BuildDailyCounts(
        IReadOnlyList<NcrItem> items,
        DateOnly asOf)
    {
        var raisedByDate = items
            .Where(x => x.Date.HasValue)
            .GroupBy(x => x.Date!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        // Prefer CompletedDate; fall back to raised Date. Drop dates after asOf (data-entry errors).
        var closedByDate = items
            .Where(x => x.IsClosed)
            .Select(x => x.CompletedDate ?? x.Date)
            .Where(d => d.HasValue && d.Value <= asOf && d.Value.Year >= 2000)
            .GroupBy(d => d!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        return (raisedByDate, closedByDate);
    }

    private static bool Eq(string? a, string b) =>
        string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);
}
