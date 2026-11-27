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
}

public interface IAuthService
{
    bool IsSignedIn { get; }
    string? SignedInUserEmail { get; }
    string? SignedInUserName { get; }

    Task<string> AcquireGraphTokenAsync(string tenantId, string clientId, bool interactiveIfNeeded = true, CancellationToken ct = default);
    Task SignOutAsync(string tenantId, string clientId, CancellationToken ct = default);
}
