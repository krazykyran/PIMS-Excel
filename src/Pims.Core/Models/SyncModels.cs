namespace Pims.Core.Models;

public enum SyncChangeType
{
    Added = 0,
    Modified = 1
}

public sealed class PendingSyncChange
{
    public int Id { get; set; }
    public string ItemNo { get; set; } = string.Empty;
    public SyncChangeType ChangeType { get; set; }
    public DateTime ChangedUtc { get; set; } = DateTime.UtcNow;
    public string Summary { get; set; } = string.Empty;
}

public sealed class SyncConflict
{
    public string ItemNo { get; set; } = string.Empty;
    public NcrItem LocalItem { get; set; } = new();
    public NcrItem RemoteItem { get; set; } = new();
    public IReadOnlyList<string> DifferingFields { get; set; } = [];
}

public enum ConflictResolutionChoice
{
    KeepLocal = 0,
    TakeRemote = 1
}

public sealed class SyncResult
{
    public bool Succeeded { get; set; }
    public int PulledCount { get; set; }
    public int PushedCount { get; set; }
    public int LookupsUpdatedCount { get; set; }
    public IReadOnlyList<SyncConflict> Conflicts { get; set; } = [];
    public string Message { get; set; } = string.Empty;
    public DateTime SyncedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ConnectionTestResult
{
    public bool Succeeded { get; set; }
    public string Message { get; set; } = string.Empty;
    public int DetectedRowCount { get; set; }
    public int DetectedLookupCount { get; set; }
}
