namespace Pims.Core.Models;

public sealed class NcrFilterCriteria
{
    public const string UnspecifiedSection = "(Unspecified)";

    public string? SearchQuery { get; set; }

    /// <summary>
    /// Comma/newline-separated Item No list (numbers or full ids). Empty/null = no Item No list filter.
    /// </summary>
    public string? ItemNoListQuery { get; set; }

    /// <summary>Empty/null = no filter. Match any selected value (OR).</summary>
    public IReadOnlyList<string>? Categories { get; set; }
    public IReadOnlyList<string>? Types { get; set; }
    public IReadOnlyList<string>? Responsibles { get; set; }
    public IReadOnlyList<string>? ToBeActionedBy { get; set; }
    public IReadOnlyList<string>? Priorities { get; set; }
    public IReadOnlyList<string>? Sections { get; set; }
    public IReadOnlyList<string>? WitnessedStatuses { get; set; }

    public bool OnlyOpen { get; set; }
    public bool OnlyDirty { get; set; }
    public bool OnlyStarred { get; set; }

    public bool HasAnyFilter =>
        !string.IsNullOrWhiteSpace(SearchQuery) ||
        !string.IsNullOrWhiteSpace(ItemNoListQuery) ||
        HasValues(Categories) ||
        HasValues(Types) ||
        HasValues(Responsibles) ||
        HasValues(ToBeActionedBy) ||
        HasValues(Priorities) ||
        HasValues(Sections) ||
        HasValues(WitnessedStatuses) ||
        OnlyOpen ||
        OnlyDirty ||
        OnlyStarred;

    public static IReadOnlyList<string>? One(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : new[] { value.Trim() };

    public static bool HasValues(IReadOnlyList<string>? values) =>
        values is { Count: > 0 } && values.Any(v => !string.IsNullOrWhiteSpace(v));

    public static List<string> Normalize(IReadOnlyList<string>? values) =>
        values?
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList()
        ?? [];
}

public sealed class OwnerStatsRow
{
    public string Owner { get; set; } = string.Empty;
    public bool IsTotalRow { get; set; }
    public int NotReady { get; set; }
    public int NotReadyNc { get; set; }
    public int NotReadyCr { get; set; }
    public int NotReadyNote { get; set; }
    public int Ready { get; set; }
    public int Waiting { get; set; }
    public int Witnessed { get; set; }
    public int WitnessedDocOnly { get; set; }
    public int DocOnly { get; set; }
    public int TbcAtSat { get; set; }
    public int NotApplicable { get; set; }
    public int Rfip { get; set; }
    public int Total { get; set; }

    public int ClosedCount => Witnessed + WitnessedDocOnly + DocOnly + NotApplicable;
    public double ClosedPercentage => Total == 0 ? 0d : Math.Round((double)ClosedCount / Total * 100d, 1);
}

public sealed class NamedCount
{
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
    public double Percentage { get; set; }
}

public sealed class BurnDownPoint
{
    public DateOnly Date { get; set; }
    public int CumulativeRaised { get; set; }
    public int CumulativeClosed { get; set; }
    public int RemainingOpen => Math.Max(0, CumulativeRaised - CumulativeClosed);
}

/// <summary>
/// Indicative close-out forecast from recent CompletedDate close rate (not a hard schedule).
/// </summary>
public sealed class BurnDownForecast
{
    public const int DefaultLookbackDays = 30;

    public int LookbackDays { get; set; }
    public int ClosesInLookback { get; set; }
    public int CurrentOpen { get; set; }
    /// <summary>CompletedDate closes in lookback / lookback days.</summary>
    public double ClosedPerDay { get; set; }
    public DateOnly? EstimatedClearDate { get; set; }
    public string StatusMessage { get; set; } = string.Empty;

    /// <summary>Projected points from the day after history through ETA (or horizon cap).</summary>
    public IReadOnlyList<BurnDownPoint> ForecastPoints { get; set; } = [];
}

public sealed class NcrDashboardStats
{
    public int TotalItems { get; set; }
    public int ClosedItems { get; set; }
    public double CloseOutPercentage => TotalItems == 0 ? 0d : Math.Round((double)ClosedItems / TotalItems * 100d, 1);

    public int NotReadyTotal { get; set; }
    public int NotReadyNc { get; set; }
    public int NotReadyCr { get; set; }
    public int NotReadyNote { get; set; }
    public int NotReadySat { get; set; }
    public int ReadyCount { get; set; }
    public int WaitingCount { get; set; }
    public int WitnessedCount { get; set; }
    public int WitnessedDocOnlyCount { get; set; }
    public int DocOnlyCount { get; set; }
    public int TbcAtSatCount { get; set; }
    public int NotApplicableCount { get; set; }
    public int RfipCount { get; set; }
    public int HighPriorityOpenCount { get; set; }

    public IReadOnlyList<OwnerStatsRow> OwnerBreakdown { get; set; } = [];
    public IReadOnlyList<NamedCount> TopOpenSections { get; set; } = [];
    public IReadOnlyList<NamedCount> StatusDistribution { get; set; } = [];
    public IReadOnlyList<BurnDownPoint> BurnDownSeries { get; set; } = [];
    public BurnDownForecast Forecast { get; set; } = new();
}
