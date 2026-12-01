namespace Pims.Core.Models;

/// <summary>
/// Local-only star marker keyed by Item No. Never synced to Excel / SharePoint / SQL.
/// </summary>
public sealed class StarredNcrItem
{
    public string ItemNo { get; set; } = string.Empty;
    public DateTime StarredUtc { get; set; } = DateTime.UtcNow;
}
