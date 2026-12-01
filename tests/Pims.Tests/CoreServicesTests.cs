using Pims.Core.Models;
using Pims.Core.Services;
using Xunit;

namespace Pims.Tests;

public sealed class CoreServicesTests
{
    [Fact]
    public void SignedInitialsParser_CleansExcelXmlArtifactsAndDeduplicates()
    {
        var raw = "MM_x000D_\nOM_x000D_\nJB_x000D_\nkm \n IR \n mm";
        var parsed = SignedInitialsParser.Parse(raw);

        Assert.Equal(["MM", "OM", "JB", "KM", "IR"], parsed);
        Assert.Equal("MM\nOM\nJB\nKM\nIR", SignedInitialsParser.Normalize(raw));
    }

    [Fact]
    public void SignedInitialsParser_ToggleAndAddGroup_WorkCleanly()
    {
        var toggledOn = SignedInitialsParser.Toggle("JH\nOM", "KM");
        Assert.Equal("JH\nOM\nKM", toggledOn);

        var toggledOff = SignedInitialsParser.Toggle(toggledOn, "OM");
        Assert.Equal("JH\nKM", toggledOff);

        var grouped = SignedInitialsParser.AddGroup(toggledOff, ["KM", "IR", "PS"]);
        Assert.Equal("JH\nKM\nIR\nPS", grouped);
    }

    [Fact]
    public void DefaultSeedData_WizardTemplates_HaveUniqueOrderPerTargetAndWaitingCoverage()
    {
        var templates = DefaultSeedData.GetDefaultWizardTemplates();

        foreach (var group in templates.GroupBy(t => t.TargetField))
        {
            var orders = group.Select(t => t.DisplayOrder).ToList();
            Assert.Equal(orders.Count, orders.Distinct().Count());
        }

        var waiting = Assert.Single(templates, t => t.Name == "Waiting on Response");
        Assert.Equal("Waiting", waiting.AutoSetWitnessedStatus);

        var noChange = Assert.Single(templates, t => t.Name == "No Change Needed");
        Assert.Equal("Waiting", noChange.AutoSetWitnessedStatus);

        var docs = Assert.Single(templates, t => t.Name == "Docs / Screenshots Uploaded");
        Assert.Equal("Ready", docs.AutoSetWitnessedStatus);

        Assert.True(new NcrItem { WitnessedStatus = "Waiting" }.IsOpen);
        Assert.False(new NcrItem { WitnessedStatus = "Waiting" }.IsClosed);
    }

    [Fact]
    public void ItemNoListMatcher_ParsesAndMatchesTrailingNumbers()
    {
        var tokens = ItemNoListMatcher.ParseTokens("100, 205\nSFAT-NCR-310,, ");
        Assert.Equal(["100", "205", "SFAT-NCR-310"], tokens);

        Assert.True(ItemNoListMatcher.MatchesAny("SFAT-NCR-100", tokens));
        Assert.True(ItemNoListMatcher.MatchesAny("SFAT-NCR-205", ["205"]));
        Assert.True(ItemNoListMatcher.MatchesAny("SFAT-NCR-310", ["SFAT-NCR-310"]));
        Assert.False(ItemNoListMatcher.MatchesAny("SFAT-NCR-1100", ["100"]));
        Assert.True(ItemNoListMatcher.MatchesAny("SFAT-NCR-100", ["0100"]));
    }

    [Fact]
    public void ItemNumberGenerator_IncrementsHighestSequenceNumber()
    {
        var next = ItemNumberGenerator.NextItemNo(["SFAT-NCR-100", "SFAT-NCR-622", "SFAT-NCR-419"]);
        Assert.Equal("SFAT-NCR-623", next);
    }

    [Fact]
    public void ItemNumberGenerator_ReturnsDefaultStartWhenEmpty()
    {
        var next = ItemNumberGenerator.NextItemNo([]);
        Assert.Equal("SFAT-NCR-100", next);
    }

    [Fact]
    public void TemplateExpander_ExpandsTokensAndAppendsWithBlankLine()
    {
        var item = new NcrItem
        {
            ItemNo = "SFAT-NCR-623",
            Section = "Filtration",
            Type = "NC",
            Category = "PLC / SCADA"
        };

        var template = new WizardTemplate
        {
            Name = "Fix Ready",
            TargetField = WizardTargetField.ChangesMade,
            InsertMode = WizardInsertMode.Append,
            TemplateText = "{Date} {Initials}: Fix complete for {Section} ({ItemNo})."
        };

        var result = TemplateExpander.Apply(
            "20/11/2026 OM: Initial investigation.",
            template,
            item,
            "km",
            "dd/MM/yyyy",
            new DateOnly(2026, 11, 27));

        Assert.Equal(
            "20/11/2026 OM: Initial investigation.\n\n27/11/2026 KM: Fix complete for Filtration (SFAT-NCR-623).",
            result);
    }

    [Fact]
    public void NcrStatsCalculator_ComputesAccurateMatrixAndBurnDown()
    {
        var items = new List<NcrItem>
        {
            new() { ItemNo = "SFAT-NCR-100", Date = new DateOnly(2026, 9, 1), Type = "NC", Priority = "High", Section = "Filtration", ToBeActionedBy = "SGA", WitnessedStatus = "Not Ready" },
            new() { ItemNo = "SFAT-NCR-101", Date = new DateOnly(2026, 9, 1), Type = "CR", Priority = "Medium", Section = "Filtration", ToBeActionedBy = "SGA", WitnessedStatus = "Not Ready" },
            new() { ItemNo = "SFAT-NCR-102", Date = new DateOnly(2026, 9, 2), Type = "NC", Priority = "High", Section = "DAF", ToBeActionedBy = "CRC", WitnessedStatus = "Witnessed", CompletedDate = new DateOnly(2026, 9, 10) },
            new() { ItemNo = "SFAT-NCR-103", Date = new DateOnly(2026, 9, 2), Type = "Note", Priority = "Low", Section = "Backwash", ToBeActionedBy = "GHD/WTA", WitnessedStatus = "N/A", CompletedDate = new DateOnly(2026, 9, 5) },
            new() { ItemNo = "SFAT-NCR-104", Date = new DateOnly(2026, 9, 3), Type = "CR", Priority = "High", Section = "Backwash", ToBeActionedBy = "SGA", WitnessedStatus = "Ready" }
        };

        var stats = NcrStatsCalculator.Calculate(items);

        Assert.Equal(5, stats.TotalItems);
        Assert.Equal(2, stats.ClosedItems);
        Assert.Equal(40.0, stats.CloseOutPercentage);
        Assert.Equal(2, stats.NotReadyTotal);
        Assert.Equal(1, stats.NotReadyNc);
        Assert.Equal(1, stats.NotReadyCr);
        Assert.Equal(1, stats.ReadyCount);
        Assert.Equal(1, stats.WitnessedCount);
        Assert.Equal(1, stats.NotApplicableCount);
        Assert.Equal(2, stats.HighPriorityOpenCount);

        var sga = stats.OwnerBreakdown.Single(r => r.Owner == "SGA");
        Assert.Equal(3, sga.Total);
        Assert.Equal(2, sga.NotReady);
        Assert.Equal(1, sga.Ready);

        Assert.Equal("Filtration", stats.TopOpenSections[0].Name);
        Assert.Equal(2, stats.TopOpenSections[0].Count);
        Assert.NotEmpty(stats.BurnDownSeries);
        Assert.Equal(5, stats.BurnDownSeries[^1].CumulativeRaised);
        Assert.Equal(2, stats.BurnDownSeries[^1].CumulativeClosed);
        Assert.False(string.IsNullOrWhiteSpace(stats.Forecast.StatusMessage));
    }

    [Fact]
    public void NcrStatsCalculator_Forecast_ProjectsCloseRateFromOpenBacklog()
    {
        // Last CompletedDate = 10 Sep. 10 completes in the 30-day window, 10 still open.
        // Rate = 10/30 → days = ceil(10 / (10/30)) = 30 → clear 10 Oct.
        var items = new List<NcrItem>();
        for (var i = 0; i < 20; i++)
        {
            items.Add(new NcrItem
            {
                ItemNo = $"SFAT-NCR-{200 + i}",
                Date = new DateOnly(2026, 8, 1),
                Type = "NC",
                Priority = "Medium",
                Section = "Plant",
                ToBeActionedBy = "SGA",
                WitnessedStatus = i < 10 ? "Witnessed" : "Not Ready",
                CompletedDate = i < 10 ? new DateOnly(2026, 9, 1).AddDays(i) : null
            });
        }

        var stats = NcrStatsCalculator.Calculate(items);
        var forecast = NcrStatsCalculator.BuildForecast(items, stats.BurnDownSeries, lookbackDays: 30);

        Assert.Equal(10, forecast.ClosesInLookback);
        Assert.Equal(10, forecast.CurrentOpen);
        Assert.Equal(10 / 30.0, forecast.ClosedPerDay, precision: 6);
        Assert.Equal(new DateOnly(2026, 10, 10), forecast.EstimatedClearDate);
        Assert.Equal(0, forecast.ForecastPoints[^1].RemainingOpen);
        Assert.Contains("open 10", forecast.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void NcrStatsCalculator_Forecast_IgnoresRaisedDatesAfterLastCompletedEvent()
    {
        // Last CompletedDate = 10 Sep. A later raise on 20 Sep must NOT move the rate window.
        var items = new List<NcrItem>();
        for (var i = 0; i < 10; i++)
        {
            items.Add(new NcrItem
            {
                ItemNo = $"SFAT-NCR-{300 + i}",
                Date = new DateOnly(2026, 8, 1),
                Type = "NC",
                ToBeActionedBy = "SGA",
                WitnessedStatus = "Witnessed",
                CompletedDate = new DateOnly(2026, 9, 1).AddDays(i)
            });
        }

        items.Add(new NcrItem
        {
            ItemNo = "SFAT-NCR-350",
            Date = new DateOnly(2026, 9, 20),
            Type = "NC",
            ToBeActionedBy = "SGA",
            WitnessedStatus = "Not Ready"
        });

        var stats = NcrStatsCalculator.Calculate(items);
        Assert.Equal(new DateOnly(2026, 9, 20), stats.BurnDownSeries[^1].Date); // raise is last chart event

        var forecast = NcrStatsCalculator.BuildForecast(items, stats.BurnDownSeries, lookbackDays: 30);

        Assert.Equal(10, forecast.ClosesInLookback);
        Assert.Equal(1, forecast.CurrentOpen);
        Assert.Equal(10 / 30.0, forecast.ClosedPerDay, precision: 6);
        // Anchored on last CompletedDate (10 Sep), not the later raise (20 Sep).
        Assert.Equal(new DateOnly(2026, 9, 13), forecast.EstimatedClearDate);
    }

    [Fact]
    public void NcrStatsCalculator_Forecast_ReportsNoEtaWhenNoRecentCloses()
    {
        var items = new List<NcrItem>
        {
            new()
            {
                ItemNo = "SFAT-NCR-400",
                Date = new DateOnly(2026, 9, 1),
                Type = "NC",
                ToBeActionedBy = "SGA",
                WitnessedStatus = "Not Ready"
            },
            new()
            {
                ItemNo = "SFAT-NCR-401",
                Date = new DateOnly(2026, 9, 15),
                Type = "NC",
                ToBeActionedBy = "SGA",
                WitnessedStatus = "Not Ready"
            }
        };

        var burnDown = NcrStatsCalculator.Calculate(items).BurnDownSeries;
        var forecast = NcrStatsCalculator.BuildForecast(items, burnDown, lookbackDays: 30);

        Assert.Null(forecast.EstimatedClearDate);
        Assert.Contains("No clear ETA", forecast.StatusMessage, StringComparison.Ordinal);
        Assert.Empty(forecast.ForecastPoints);
    }

    [Fact]
    public void NcrStatsCalculator_IgnoresFutureCompletedDatesWhenBuildingBurnDown()
    {
        var items = new List<NcrItem>
        {
            new()
            {
                ItemNo = "SFAT-NCR-1",
                Date = new DateOnly(2026, 10, 1),
                WitnessedStatus = "Witnessed",
                CompletedDate = new DateOnly(2026, 11, 1),
                ToBeActionedBy = "SGA",
                Type = "NC"
            },
            new()
            {
                ItemNo = "SFAT-NCR-2",
                Date = new DateOnly(2026, 10, 2),
                WitnessedStatus = "Witnessed",
                CompletedDate = new DateOnly(2027, 11, 17), // data-entry error
                ToBeActionedBy = "SGA",
                Type = "NC"
            },
            new()
            {
                ItemNo = "SFAT-NCR-3",
                Date = new DateOnly(2026, 10, 3),
                WitnessedStatus = "Not Ready",
                ToBeActionedBy = "SGA",
                Type = "NC"
            }
        };

        var burnDown = NcrStatsCalculator.Calculate(items).BurnDownSeries;
        Assert.Equal(new DateOnly(2026, 11, 1), burnDown[^1].Date);
        Assert.True(burnDown[^1].Date.Year <= DateTime.Today.Year + 1);
    }

    [Fact]
    public void NcrItemSorter_SupportsAscDescNone_AndNaturalItemNoAndPriorityOrder()
    {
        var items = new List<NcrItem>
        {
            new() { ItemNo = "SFAT-NCR-100", Priority = "Low", ExcelRowNumber = 3, CompletedDate = null },
            new() { ItemNo = "SFAT-NCR-99", Priority = "High", ExcelRowNumber = 4, CompletedDate = new DateOnly(2026, 10, 15) },
            new() { ItemNo = "SFAT-NCR-101", Priority = "Medium", ExcelRowNumber = 5, CompletedDate = new DateOnly(2026, 10, 10) }
        };

        // Natural numeric ItemNo ascending: 99, 100, 101
        var byItemAsc = NcrItemSorter.Sort(items, "ItemNo", NcrSortDirection.Ascending);
        Assert.Equal(["SFAT-NCR-99", "SFAT-NCR-100", "SFAT-NCR-101"], byItemAsc.Select(x => x.ItemNo));

        // Priority ascending (High -> Medium -> Low)
        var byPriAsc = NcrItemSorter.Sort(items, "Priority", NcrSortDirection.Ascending);
        Assert.Equal(["High", "Medium", "Low"], byPriAsc.Select(x => x.Priority));

        // Priority descending (Low -> Medium -> High)
        var byPriDesc = NcrItemSorter.Sort(items, "Priority", NcrSortDirection.Descending);
        Assert.Equal(["Low", "Medium", "High"], byPriDesc.Select(x => x.Priority));

        // CompletedDate ascending keeps null at bottom
        var byCompletedAsc = NcrItemSorter.Sort(items, "CompletedDate", NcrSortDirection.Ascending);
        Assert.Equal(["SFAT-NCR-101", "SFAT-NCR-99", "SFAT-NCR-100"], byCompletedAsc.Select(x => x.ItemNo));

        // None restores default Excel row order (3, 4, 5)
        var restored = NcrItemSorter.Sort(byPriDesc, "Priority", NcrSortDirection.None);
        Assert.Equal(["SFAT-NCR-100", "SFAT-NCR-99", "SFAT-NCR-101"], restored.Select(x => x.ItemNo));
    }
}
