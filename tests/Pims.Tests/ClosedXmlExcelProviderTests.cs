using ClosedXML.Excel;
using Pims.Core.Models;
using Pims.Data.Providers;
using Xunit;

namespace Pims.Tests;

public sealed class ClosedXmlExcelProviderTests : IDisposable
{
    private readonly string _tempWorkbookPath;

    public ClosedXmlExcelProviderTests()
    {
        _tempWorkbookPath = Path.Combine(Path.GetTempPath(), $"pims_excel_test_{Guid.NewGuid():N}.xlsx");
        CreateSampleWorkbook(_tempWorkbookPath);
    }

    [Fact]
    public async Task ReadAndUpsert_ReadsColumnsAM_ExtractsDropDowns_AndPreservesColumnN()
    {
        var provider = new ClosedXmlExcelProvider();
        var profile = new ConnectionProfile
        {
            Name = "Temp Test Excel",
            ProviderType = RemoteProviderType.LocalExcel,
            LocalFilePath = _tempWorkbookPath,
            WorksheetName = "SCADA",
            DropdownWorksheetName = "DropDown",
            HeaderRow = 2
        };

        // 1. Read items & lookups
        var items = await provider.ReadAllItemsAsync(profile);
        Assert.Equal(2, items.Count);
        Assert.Equal("SFAT-NCR-100", items[0].ItemNo);
        Assert.Equal("JH\nKM", items[0].Signed);

        var lookups = await provider.ReadLookupsAsync(profile);
        Assert.Equal(["CR", "NC", "Note", "SAT"], lookups[LookupField.Type]);
        Assert.Equal(["Low", "Medium", "High", "TBD"], lookups[LookupField.Priority]);
        Assert.Equal(["PLC / SCADA", "FS", "PEFD", "Other"], lookups[LookupField.Category]);
        Assert.Equal(["SGA", "CRC", "GHD/WTA", "JHG", "Other"], lookups[LookupField.ToBeActionedBy]);

        // 2. Update row 3 and append row 5
        var modified = items[0].Clone();
        modified.WitnessedStatus = "Witnessed";
        modified.CompletedDate = new DateOnly(2026, 11, 27);
        modified.Signed = "JH\nKM\nOM";

        var added = new NcrItem
        {
            ItemNo = "SFAT-NCR-102",
            Date = new DateOnly(2026, 11, 27),
            Category = "PEFD",
            Type = "CR",
            Responsible = "GHD/WTA",
            Priority = "High",
            Section = "DAF",
            Details = "Control narrative clarification.",
            ToBeActionedBy = "GHD/WTA",
            WitnessedStatus = "Not Ready"
        };

        var updated = await provider.UpsertItemsAsync(profile, [modified, added]);
        Assert.Equal(2, updated.Count);
        Assert.Equal(3, updated[0].ExcelRowNumber);
        Assert.Equal(5, updated[1].ExcelRowNumber);

        // 3. Verify Column N ("Approved Variation") was NOT touched!
        using var verifyWb = new XLWorkbook(_tempWorkbookPath);
        var scada = verifyWb.Worksheet("SCADA");
        Assert.Equal("VAR-KEEP-ME", scada.Cell(3, 14).GetString());
        Assert.Equal("Witnessed", scada.Cell(3, 11).GetString());
        Assert.Equal("SFAT-NCR-102", scada.Cell(5, 1).GetString());
    }

    [Fact]
    public async Task ReadAllItems_SkipsBlankRowsBelowPopulatedData()
    {
        var provider = new ClosedXmlExcelProvider();
        var profile = new ConnectionProfile
        {
            Name = "Temp Test Excel",
            ProviderType = RemoteProviderType.LocalExcel,
            LocalFilePath = _tempWorkbookPath,
            WorksheetName = "SCADA",
            DropdownWorksheetName = "DropDown",
            HeaderRow = 2
        };

        var result = await provider.TestConnectionAsync(profile);
        Assert.True(result.Succeeded);
        Assert.Equal(2, result.DetectedRowCount);
        Assert.True(result.DetectedLookupCount >= 20);
    }

    private static void CreateSampleWorkbook(string path)
    {
        using var wb = new XLWorkbook();
        var scada = wb.AddWorksheet("SCADA");
        scada.Cell(1, 1).Value = "CWSS1 Software FAT Non-Conformance Register";

        string[] headers =
        [
            "Item No.", "Date", "Category", "Type", "Responsible", "Priority",
            "Section", "NC / CR Details", "Changes Made", "To be Actioned By",
            "Witnessed Status", "Completed Date", "Signed", "Approved Variation"
        ];
        for (var c = 0; c < headers.Length; c++)
        {
            scada.Cell(2, c + 1).Value = headers[c];
        }

        // Row 3 (with extra Column N value that must remain untouched)
        scada.Cell(3, 1).Value = "SFAT-NCR-100";
        scada.Cell(3, 2).Value = new DateTime(2026, 9, 1);
        scada.Cell(3, 3).Value = "PLC / SCADA";
        scada.Cell(3, 4).Value = "NC";
        scada.Cell(3, 5).Value = "SGA";
        scada.Cell(3, 6).Value = "High";
        scada.Cell(3, 7).Value = "Filtration";
        scada.Cell(3, 8).Value = "Outlet valve display issue.";
        scada.Cell(3, 9).Value = "28/10/2026 OM: Fixed.";
        scada.Cell(3, 10).Value = "SGA";
        scada.Cell(3, 11).Value = "Ready";
        scada.Cell(3, 13).Value = "JH_x000D_\nKM";
        scada.Cell(3, 14).Value = "VAR-KEEP-ME";

        // Row 4
        scada.Cell(4, 1).Value = "SFAT-NCR-101";
        scada.Cell(4, 2).Value = new DateTime(2026, 9, 2);
        scada.Cell(4, 3).Value = "FS";
        scada.Cell(4, 4).Value = "CR";
        scada.Cell(4, 5).Value = "CRC";
        scada.Cell(4, 6).Value = "Medium";
        scada.Cell(4, 7).Value = "Backwash";
        scada.Cell(4, 8).Value = "Hide unused flowmeter.";
        scada.Cell(4, 10).Value = "CRC";
        scada.Cell(4, 11).Value = "Not Ready";

        var dd = wb.AddWorksheet("DropDown");
        string[] colB = ["CR", "NC", "Note", "SAT"];
        string[] colC = ["Low", "Medium", "High", "TBD"];
        string[] colD = ["PLC / SCADA", "FS", "PEFD", "Other"];
        string[] colE = ["SGA", "CRC", "GHD/WTA", "JHG", "Other"];
        string[] colF = ["Not Ready", "Ready", "Witnessed", "Witnessed / Doc Only", "Doc Only", "TBC @ SAT", "N/A", "RFIP"];

        for (var i = 0; i < colB.Length; i++) dd.Cell(i + 1, 2).Value = colB[i];
        for (var i = 0; i < colC.Length; i++) dd.Cell(i + 1, 3).Value = colC[i];
        for (var i = 0; i < colD.Length; i++) dd.Cell(i + 1, 4).Value = colD[i];
        for (var i = 0; i < colE.Length; i++) dd.Cell(i + 1, 5).Value = colE[i];
        for (var i = 0; i < colF.Length; i++) dd.Cell(i + 1, 6).Value = colF[i];

        wb.SaveAs(path);
    }

    public void Dispose()
    {
        if (File.Exists(_tempWorkbookPath))
        {
            try { File.Delete(_tempWorkbookPath); } catch { }
        }
    }
}
