using Pims.Core.Models;
using Pims.Core.Services;
using Xunit;

namespace Pims.Tests;

public class SharePointWorkbookMatcherTests
{
    [Fact]
    public void NormalizeLocation_StripsQueryAndDecodesUrlSpaces()
    {
        var raw = "https://Contoso.sharepoint.com/sites/CWSS1/Shared%20Documents/Software%20FAT%20NCR%20Items.xlsx?web=1&d=w1234";
        var normalized = SharePointWorkbookMatcher.NormalizeLocation(raw);

        Assert.Equal("https://contoso.sharepoint.com/sites/CWSS1/Shared Documents/Software FAT NCR Items.xlsx", normalized);
    }

    [Fact]
    public void IsSharePointSharingLink_DistinguishesShortLinksFromDirectWorkbookUrls()
    {
        Assert.True(SharePointWorkbookMatcher.IsSharePointSharingLink(
            "https://contoso.sharepoint.com/:x:/s/CWSS1/EaBcDeFgHiJkLmNoPqRsTuVwXyZ?e=AbCdEf"));
        Assert.False(SharePointWorkbookMatcher.IsSharePointSharingLink(
            "https://contoso.sharepoint.com/sites/CWSS1/Shared%20Documents/Software%20FAT%20NCR%20Items.xlsx?web=1"));
    }

    [Fact]
    public void IsWorkbookMatch_MatchesDirectUrlEncodedOrDecoded_AndShortLinkByHostAndFilename()
    {
        var directProfile = new ConnectionProfile
        {
            SharePointLinkUrl = "https://contoso.sharepoint.com/sites/CWSS1/Shared%20Documents/Software%20FAT%20NCR%20Items.xlsx?web=1"
        };

        Assert.True(SharePointWorkbookMatcher.IsWorkbookMatch(
            directProfile,
            "Software FAT NCR Items.xlsx",
            "https://contoso.sharepoint.com/sites/CWSS1/Shared Documents/Software FAT NCR Items.xlsx"));

        // Short sharing link profile with cached display name matches open workbook on same host
        var shortLinkProfile = new ConnectionProfile
        {
            SharePointLinkUrl = "https://contoso.sharepoint.com/:x:/s/CWSS1/EaBcDeFgHiJkLmNoPqRs?e=123",
            WorkbookDisplayName = "Software FAT NCR Items.xlsx"
        };

        Assert.True(SharePointWorkbookMatcher.IsWorkbookMatch(
            shortLinkProfile,
            "Software FAT NCR Items.xlsx",
            "https://contoso.sharepoint.com/sites/CWSS1/Shared Documents/Software FAT NCR Items.xlsx"));

        // Different host must NOT match
        Assert.False(SharePointWorkbookMatcher.IsWorkbookMatch(
            shortLinkProfile,
            "Software FAT NCR Items.xlsx",
            "https://otherorg.sharepoint.com/sites/CWSS1/Shared Documents/Software FAT NCR Items.xlsx"));
    }

    [Fact]
    public void GetPreferredOpenUrl_PrefersResolvedDirectUrlAndKeepsSharingLinkQueryTokens()
    {
        var unresolvedShort = new ConnectionProfile
        {
            SharePointLinkUrl = "https://contoso.sharepoint.com/:x:/s/CWSS1/EaBcDeFg?e=abc123"
        };
        Assert.Equal("https://contoso.sharepoint.com/:x:/s/CWSS1/EaBcDeFg?e=abc123",
            SharePointWorkbookMatcher.GetPreferredOpenUrl(unresolvedShort));

        var resolvedProfile = new ConnectionProfile
        {
            SharePointLinkUrl = "https://contoso.sharepoint.com/:x:/s/CWSS1/EaBcDeFg?e=abc123",
            ResolvedWorkbookUrl = "https://contoso.sharepoint.com/sites/CWSS1/Shared Documents/Software FAT NCR Items.xlsx?web=1"
        };
        Assert.Equal("https://contoso.sharepoint.com/sites/CWSS1/Shared Documents/Software FAT NCR Items.xlsx",
            SharePointWorkbookMatcher.GetPreferredOpenUrl(resolvedProfile));
    }

    [Fact]
    public void ParseScadaChunk_ParsesOneBasedComArrayAndNormalizesSignedAndDates()
    {
        // Simulate Excel COM 1-based 2D array [1..2, 1..13]
        var comArr = Array.CreateInstance(typeof(object), [2, 13], [1, 1]);
        comArr.SetValue("SFAT-NCR-100", 1, 1);
        comArr.SetValue(new DateTime(2026, 10, 15).ToOADate(), 1, 2);
        comArr.SetValue("PLC / SCADA", 1, 3);
        comArr.SetValue("NC", 1, 4);
        comArr.SetValue("SGA", 1, 5);
        comArr.SetValue("High", 1, 6);
        comArr.SetValue("Filtration", 1, 7);
        comArr.SetValue("Valve fails to open", 1, 8);
        comArr.SetValue("Fixed in PLC logic", 1, 9);
        comArr.SetValue("SGA", 1, 10);
        comArr.SetValue("Witnessed", 1, 11);
        comArr.SetValue(new DateTime(2026, 10, 20).ToOADate(), 1, 12);
        comArr.SetValue("KM_x000D_\nJH ", 1, 13);
        // Row 2 intentionally blank

        var (items, hadData) = SharePointWorkbookMatcher.ParseScadaChunk(comArr, chunkStartRow: 3);

        Assert.True(hadData);
        var item = Assert.Single(items);
        Assert.Equal(3, item.ExcelRowNumber);
        Assert.Equal("SFAT-NCR-100", item.ItemNo);
        Assert.Equal(new DateOnly(2026, 10, 15), item.Date);
        Assert.Equal(new DateOnly(2026, 10, 20), item.CompletedDate);
        Assert.Equal("KM\nJH", item.Signed);
        Assert.False(string.IsNullOrWhiteSpace(item.RemoteRowHash));

        // Verify BuildRowWriteValues round-trips 13 columns cleanly
        var writeRow = SharePointWorkbookMatcher.BuildRowWriteValues(item);
        Assert.Equal(1, writeRow.GetLength(0));
        Assert.Equal(13, writeRow.GetLength(1));
        Assert.Equal("SFAT-NCR-100", writeRow[0, 0]);
        Assert.Equal("KM\nJH", writeRow[0, 12]);
    }

    [Fact]
    public void ParseDropDownRange_ExtractsUniqueListsFromOneBasedComArray()
    {
        var ddArr = Array.CreateInstance(typeof(object), [3, 5], [1, 1]);
        ddArr.SetValue("NC", 1, 1);
        ddArr.SetValue("High", 1, 2);
        ddArr.SetValue("PLC / SCADA", 1, 3);
        ddArr.SetValue("SGA", 1, 4);
        ddArr.SetValue("Not Ready", 1, 5);

        ddArr.SetValue("CR", 2, 1);
        ddArr.SetValue("Medium", 2, 2);
        ddArr.SetValue("FS", 2, 3);
        ddArr.SetValue("CRC", 2, 4);
        ddArr.SetValue("Witnessed", 2, 5);

        var lookups = SharePointWorkbookMatcher.ParseDropDownRange(ddArr);

        Assert.Equal(["NC", "CR"], lookups[LookupField.Type]);
        Assert.Equal(["High", "Medium"], lookups[LookupField.Priority]);
        Assert.Equal(["PLC / SCADA", "FS"], lookups[LookupField.Category]);
        Assert.Equal(["SGA", "CRC"], lookups[LookupField.Responsible]);
        Assert.Equal(["SGA", "CRC"], lookups[LookupField.ToBeActionedBy]);
        Assert.Equal(["Not Ready", "Witnessed"], lookups[LookupField.WitnessedStatus]);
    }
}
