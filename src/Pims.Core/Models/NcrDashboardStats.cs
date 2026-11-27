namespace Pims.Core.Models;

public sealed class NcrFilterCriteria
{
    public string? SearchQuery { get; set; }
    public string? Category { get; set; }
    public string? Type { get; set; }
    public string? Responsible { get; set; }
    public string? ToBeActionedBy { get; set; }
    public string? Priority { get; set; }
    public string? Section { get; set; }
    public string? WitnessedStatus { get; set; }
    public bool OnlyOpen { get; set; }
    public bool OnlyDirty { get; set; }

    public bool HasAnyFilter =>
        !string.IsNullOrWhiteSpace(SearchQuery) ||
        !string.IsNullOrWhiteSpace(Category) ||
        !string.IsNullOrWhiteSpace(Type) ||
        !string.IsNullOrWhiteSpace(Responsible) ||
        !string.IsNullOrWhiteSpace(ToBeActionedBy) ||
        !string.IsNullOrWhiteSpace(Priority) ||
        !string.IsNullOrWhiteSpace(Section) ||
        !string.IsNullOrWhiteSpace(WitnessedStatus) ||
        OnlyOpen ||
        OnlyDirty;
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
}
