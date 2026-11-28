using System.ComponentModel;
using System.Runtime.CompilerServices;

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

public enum CacheDiffKind
{
    LocalAdded = 0,
    LocalModified = 1,
    RemoteAdded = 2,
    RemoteModified = 3,
    Conflict = 4
}

public sealed record FieldDiffEntry(
    string FieldName,
    string LocalValue,
    string RemoteValue,
    bool IsChanged);

public sealed class CacheDiffItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public string ItemNo { get; set; } = string.Empty;
    public CacheDiffKind Kind { get; set; }
    public string Section { get; set; } = string.Empty;
    public NcrItem? LocalItem { get; set; }
    public NcrItem? RemoteItem { get; set; }
    public IReadOnlyList<FieldDiffEntry> FieldDiffs { get; set; } = [];

    /// <summary>UI selection highlight for the Differences list card.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public int ChangedFieldCount => FieldDiffs.Count(f => f.IsChanged);

    public string DirectionLabel
    {
        get
        {
            if (IsConflict)
            {
                return "Conflict";
            }

            // Both sides exist and differ — user may push or pull either way
            if (LocalItem is not null && RemoteItem is not null && ChangedFieldCount > 0)
            {
                return Kind switch
                {
                    CacheDiffKind.LocalModified => "Differ (local edited)",
                    CacheDiffKind.RemoteModified => "Differ (remote edited)",
                    _ => "Differ"
                };
            }

            return Kind switch
            {
                CacheDiffKind.LocalAdded => "Push (New)",
                CacheDiffKind.LocalModified => "Push (Edited)",
                CacheDiffKind.RemoteAdded => "Pull (New)",
                CacheDiffKind.RemoteModified => "Pull (Updated)",
                _ => Kind.ToString()
            };
        }
    }

    public string DirectionGlyph => Kind switch
    {
        CacheDiffKind.Conflict => "\uE7BA", // Warning
        CacheDiffKind.LocalAdded => "\uE898", // Upload
        CacheDiffKind.RemoteAdded => "\uE896", // Download
        _ when LocalItem is not null && RemoteItem is not null => "\uE895", // Sync / either way
        CacheDiffKind.LocalModified => "\uE898",
        CacheDiffKind.RemoteModified => "\uE896",
        _ => "\uE895"
    };

    public string ChangedFieldsSummary
    {
        get
        {
            if (Kind == CacheDiffKind.LocalAdded)
            {
                return "New item created in local cache (not yet on remote)";
            }

            if (Kind == CacheDiffKind.RemoteAdded)
            {
                return "New item on remote source (not yet in local cache)";
            }

            var changed = FieldDiffs.Where(f => f.IsChanged).Select(f => f.FieldName).ToList();
            if (changed.Count == 0)
            {
                return "Pending local sync";
            }

            var preview = string.Join(", ", changed.Take(4));
            var suffix = changed.Count > 4 ? $" +{changed.Count - 4} more" : string.Empty;
            return $"{changed.Count} field{(changed.Count == 1 ? string.Empty : "s")}: {preview}{suffix}";
        }
    }

    public bool NeedsPush => Kind is CacheDiffKind.LocalAdded or CacheDiffKind.LocalModified;
    public bool NeedsPull => Kind is CacheDiffKind.RemoteAdded or CacheDiffKind.RemoteModified;
    public bool IsConflict => Kind == CacheDiffKind.Conflict;

    /// <summary>
    /// Push is available whenever a local row exists and differs from remote (or is local-only / conflict).
    /// Allows overwriting remote after switching connection profiles even when IsDirty is false.
    /// </summary>
    public bool CanPush => LocalItem is not null &&
                           (IsConflict || NeedsPush || (RemoteItem is not null && ChangedFieldCount > 0) || RemoteItem is null);

    /// <summary>
    /// Pull is available whenever a remote row exists and differs from local (or is remote-only / conflict).
    /// </summary>
    public bool CanPull => RemoteItem is not null &&
                           (IsConflict || NeedsPull || (LocalItem is not null && ChangedFieldCount > 0) || LocalItem is null);

    public bool CanDiscardLocal => LocalItem is not null && (LocalItem.IsDirty || LocalItem.IsNew);
}

public sealed class CacheDiffReport
{
    public IReadOnlyList<CacheDiffItem> Items { get; set; } = [];
    public int TotalLocalCount { get; set; }
    public int TotalRemoteCount { get; set; }
    public int PushCount { get; set; }
    public int PullCount { get; set; }
    public int ConflictCount { get; set; }
    public int InSyncCount { get; set; }
    public bool RemoteCompared { get; set; }
    public string ProfileName { get; set; } = string.Empty;
    public string? WarningMessage { get; set; }
    public DateTime ComparedAtUtc { get; set; } = DateTime.UtcNow;
}
