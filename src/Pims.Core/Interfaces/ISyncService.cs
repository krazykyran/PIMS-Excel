using Pims.Core.Models;

namespace Pims.Core.Interfaces;

public interface ISyncService
{
    Task<SyncResult> PullAsync(ConnectionProfile profile, CancellationToken ct = default);
    Task<SyncResult> PushAsync(ConnectionProfile profile, CancellationToken ct = default);
    Task<SyncResult> SyncAsync(ConnectionProfile profile, CancellationToken ct = default);
    Task<SyncResult> ResolveConflictsAsync(
        ConnectionProfile profile,
        IReadOnlyDictionary<string, ConflictResolutionChoice> resolutions,
        IReadOnlyList<SyncConflict> conflicts,
        CancellationToken ct = default);
    Task<SyncResult> MigrateCacheToTargetAsync(ConnectionProfile targetProfile, CancellationToken ct = default);

    // Per-item diff & selective sync operations for the Cache page
    Task<CacheDiffReport> CompareWithRemoteAsync(ConnectionProfile? profile, CancellationToken ct = default);
    Task<SyncResult> PushItemAsync(ConnectionProfile profile, string itemNo, CancellationToken ct = default);
    Task<SyncResult> PullItemAsync(ConnectionProfile profile, NcrItem remoteItem, CancellationToken ct = default);
    Task<SyncResult> DiscardLocalItemAsync(string itemNo, NcrItem? remoteSnapshot = null, CancellationToken ct = default);
}
