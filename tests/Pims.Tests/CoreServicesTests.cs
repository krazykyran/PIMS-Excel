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
    }
}
