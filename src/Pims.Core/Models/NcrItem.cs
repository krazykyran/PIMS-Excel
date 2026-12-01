using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Pims.Core.Models;

/// <summary>
/// Represents a single row in the CWSS1 Software FAT NCR Register (SCADA worksheet, columns A-M).
/// </summary>
public sealed class NcrItem : INotifyPropertyChanged
{
    private bool _isStarred;

    public int Id { get; set; }

    // Column A: Item No. (e.g., SFAT-NCR-100)
    public string ItemNo { get; set; } = string.Empty;

    // Column B: Date raised
    public DateOnly? Date { get; set; }

    // Column C: Category (PLC / SCADA, FS, PEFD, Other)
    public string Category { get; set; } = string.Empty;

    // Column D: Type (NC, CR, Note, SAT)
    public string Type { get; set; } = string.Empty;

    // Column E: Responsible (SGA, CRC, GHD/WTA, JHG, Other)
    public string Responsible { get; set; } = string.Empty;

    // Column F: Priority (High, Medium, Low, TBD)
    public string Priority { get; set; } = string.Empty;

    // Column G: Section (e.g., Filtration, Backwash, WTP Main Plant, DAF)
    public string Section { get; set; } = string.Empty;

    // Column H: NC / CR Details
    public string Details { get; set; } = string.Empty;

    // Column I: Changes Made
    public string ChangesMade { get; set; } = string.Empty;

    // Column J: To be Actioned By (SGA, CRC, GHD/WTA, JHG, Other)
    public string ToBeActionedBy { get; set; } = string.Empty;

    // Column K: Witnessed Status (Not Ready, Ready, Waiting, Witnessed, Witnessed / Doc Only, Doc Only, TBC @ SAT, N/A, RFIP, Variation)
    public string WitnessedStatus { get; set; } = string.Empty;

    // Column L: Completed Date
    public DateOnly? CompletedDate { get; set; }

    // Column M: Signed (newline-delimited signatory initials)
    public string Signed { get; set; } = string.Empty;

    // Sync & local cache metadata (never written to columns A-M)
    public int? ExcelRowNumber { get; set; }
    public string RemoteRowHash { get; set; } = string.Empty;
    public DateTime? LastSyncedUtc { get; set; }
    public DateTime LastModifiedUtc { get; set; } = DateTime.UtcNow;
    public bool IsDirty { get; set; }
    public bool IsNew { get; set; }

    /// <summary>
    /// Local-only projection from <see cref="StarredNcrItem"/>; not persisted on NcrItems and never synced.
    /// Raises change notifications so Register star glyphs update immediately.
    /// </summary>
    public bool IsStarred
    {
        get => _isStarred;
        set
        {
            if (_isStarred == value)
            {
                return;
            }

            _isStarred = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public bool IsClosed => WitnessedStatus is
        "Witnessed" or
        "Witnessed / Doc Only" or
        "Doc Only" or
        "N/A";

    public bool IsOpen => string.Equals(WitnessedStatus, "Not Ready", StringComparison.OrdinalIgnoreCase)
        || string.Equals(WitnessedStatus, "Ready", StringComparison.OrdinalIgnoreCase)
        || string.Equals(WitnessedStatus, "Waiting", StringComparison.OrdinalIgnoreCase)
        || string.Equals(WitnessedStatus, "RFIP", StringComparison.OrdinalIgnoreCase)
        || string.IsNullOrWhiteSpace(WitnessedStatus);

    public NcrItem Clone() => new()
    {
        Id = Id,
        ItemNo = ItemNo,
        Date = Date,
        Category = Category,
        Type = Type,
        Responsible = Responsible,
        Priority = Priority,
        Section = Section,
        Details = Details,
        ChangesMade = ChangesMade,
        ToBeActionedBy = ToBeActionedBy,
        WitnessedStatus = WitnessedStatus,
        CompletedDate = CompletedDate,
        Signed = Signed,
        ExcelRowNumber = ExcelRowNumber,
        RemoteRowHash = RemoteRowHash,
        LastSyncedUtc = LastSyncedUtc,
        LastModifiedUtc = LastModifiedUtc,
        IsDirty = IsDirty,
        IsNew = IsNew,
        IsStarred = IsStarred
    };
}
