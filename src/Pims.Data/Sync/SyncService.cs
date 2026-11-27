using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.Data.Sync;

/// <summary>
/// Coordinates offline-first synchronization between the local SQLite cache and the active
/// remote provider (OneDrive Excel, SharePoint Graph Excel, or Cloud SQL), including row-hash
/// conflict detection and one-click migration from Excel to Cloud SQL.
/// </summary>
public sealed class SyncService : ISyncService
{
    private readonly ILocalCacheRepository _cache;
    private readonly IRemoteDataProviderFactory _providerFactory;

    public SyncService(ILocalCacheRepository cache, IRemoteDataProviderFactory providerFactory)
    {
        _cache = cache;
        _providerFactory = providerFactory;
    }

    public async Task<SyncResult> PullAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        try
        {
            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var remoteItems = await provider.ReadAllItemsAsync(profile, ct);
            var remoteLookups = await provider.ReadLookupsAsync(profile, ct);

            await _cache.ReplaceFromRemoteAsync(remoteItems, preserveDirtyItems: true, ct);
            await _cache.SyncRemoteLookupsAsync(remoteLookups, ct);

            profile.LastSyncedUtc = DateTime.UtcNow;
            await _cache.SaveConnectionProfileAsync(profile, ct);

            var lookupCount = remoteLookups.Values.Sum(v => v.Count);
            return new SyncResult
            {
                Succeeded = true,
                PulledCount = remoteItems.Count,
                LookupsUpdatedCount = lookupCount,
                Message = $"Pulled {remoteItems.Count} items and {lookupCount} lookup values from {profile.Name}."
            };
        }
        catch (Exception ex)
        {
            return new SyncResult
            {
                Succeeded = false,
                Message = $"Pull failed: {ex.Message}"
            };
        }
    }

    public async Task<SyncResult> PushAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        try
        {
            var dirtyItems = await _cache.GetDirtyItemsAsync(ct);
            if (dirtyItems.Count == 0)
            {
                return new SyncResult
                {
                    Succeeded = true,
                    Message = "No pending local changes to push."
                };
            }

            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var remoteSnapshot = await provider.ReadAllItemsAsync(profile, ct);
            var remoteByItemNo = remoteSnapshot.ToDictionary(x => x.ItemNo, StringComparer.OrdinalIgnoreCase);

            var safeToPush = new List<NcrItem>();
            var conflicts = new List<SyncConflict>();

            foreach (var local in dirtyItems)
            {
                if (!local.IsNew &&
                    remoteByItemNo.TryGetValue(local.ItemNo, out var remote) &&
                    !string.IsNullOrEmpty(local.RemoteRowHash) &&
                    !string.Equals(remote.RemoteRowHash, local.RemoteRowHash, StringComparison.Ordinal))
                {
                    var diffs = NcrRowHasher.GetDifferingFields(local, remote);
                    if (diffs.Count > 0)
                    {
                        conflicts.Add(new SyncConflict
                        {
                            ItemNo = local.ItemNo,
                            LocalItem = local,
                            RemoteItem = remote,
                            DifferingFields = diffs
                        });
                        continue;
                    }
                }

                safeToPush.Add(local);
            }

            var pushedCount = 0;
            if (safeToPush.Count > 0)
            {
                var updated = await provider.UpsertItemsAsync(profile, safeToPush, ct);
                await _cache.MarkItemsSyncedAsync(updated, ct);
                pushedCount = updated.Count;
            }

            if (conflicts.Count == 0)
            {
                profile.LastSyncedUtc = DateTime.UtcNow;
                await _cache.SaveConnectionProfileAsync(profile, ct);
            }

            return new SyncResult
            {
                Succeeded = conflicts.Count == 0,
                PushedCount = pushedCount,
                Conflicts = conflicts,
                Message = conflicts.Count == 0
                    ? $"Pushed {pushedCount} local change(s) to {profile.Name}."
                    : $"Pushed {pushedCount} change(s); {conflicts.Count} conflict(s) require resolution."
            };
        }
        catch (Exception ex)
        {
            return new SyncResult
            {
                Succeeded = false,
                Message = $"Push failed: {ex.Message}"
            };
        }
    }

    public async Task<SyncResult> SyncAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        var pushResult = await PushAsync(profile, ct);
        if (!pushResult.Succeeded && pushResult.Conflicts.Count > 0)
        {
            return pushResult;
        }

        if (!pushResult.Succeeded)
        {
            return pushResult;
        }

        var pullResult = await PullAsync(profile, ct);
        return new SyncResult
        {
            Succeeded = pullResult.Succeeded,
            PushedCount = pushResult.PushedCount,
            PulledCount = pullResult.PulledCount,
            LookupsUpdatedCount = pullResult.LookupsUpdatedCount,
            Message = pullResult.Succeeded
                ? $"Synced with {profile.Name}: pushed {pushResult.PushedCount}, pulled {pullResult.PulledCount} items."
                : pullResult.Message
        };
    }

    public async Task<SyncResult> ResolveConflictsAsync(
        ConnectionProfile profile,
        IReadOnlyDictionary<string, ConflictResolutionChoice> resolutions,
        IReadOnlyList<SyncConflict> conflicts,
        CancellationToken ct = default)
    {
        try
        {
            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var keepLocalItems = new List<NcrItem>();
            var takeRemoteItems = new List<NcrItem>();

            foreach (var conflict in conflicts)
            {
                if (!resolutions.TryGetValue(conflict.ItemNo, out var choice))
                {
                    continue;
                }

                if (choice == ConflictResolutionChoice.KeepLocal)
                {
                    conflict.LocalItem.ExcelRowNumber = conflict.RemoteItem.ExcelRowNumber ?? conflict.LocalItem.ExcelRowNumber;
                    keepLocalItems.Add(conflict.LocalItem);
                }
                else
                {
                    takeRemoteItems.Add(conflict.RemoteItem);
                }
            }

            if (keepLocalItems.Count > 0)
            {
                var pushed = await provider.UpsertItemsAsync(profile, keepLocalItems, ct);
                await _cache.MarkItemsSyncedAsync(pushed, ct);
            }

            foreach (var remote in takeRemoteItems)
            {
                await _cache.DiscardPendingChangesAsync(remote.ItemNo, ct);
                await _cache.SaveItemLocallyAsync(remote, markDirty: false, ct);
                await _cache.MarkItemsSyncedAsync([remote], ct);
            }

            profile.LastSyncedUtc = DateTime.UtcNow;
            await _cache.SaveConnectionProfileAsync(profile, ct);

            return new SyncResult
            {
                Succeeded = true,
                PushedCount = keepLocalItems.Count,
                PulledCount = takeRemoteItems.Count,
                Message = $"Resolved {resolutions.Count} conflict(s) ({keepLocalItems.Count} local kept, {takeRemoteItems.Count} remote accepted)."
            };
        }
        catch (Exception ex)
        {
            return new SyncResult
            {
                Succeeded = false,
                Message = $"Conflict resolution failed: {ex.Message}"
            };
        }
    }

    public async Task<SyncResult> MigrateCacheToTargetAsync(ConnectionProfile targetProfile, CancellationToken ct = default)
    {
        try
        {
            var provider = _providerFactory.GetProvider(targetProfile.ProviderType);
            var allItems = await _cache.GetAllItemsAsync(ct);
            var allLookups = await _cache.GetLookupOptionsAsync(ct: ct);

            var pushed = await provider.UpsertItemsAsync(targetProfile, allItems, ct);

            var lookupsUpdated = 0;
            foreach (var group in allLookups.Where(x => x.IsEnabled).GroupBy(x => x.Field))
            {
                var values = group.OrderBy(x => x.DisplayOrder).Select(x => x.Value).ToList();
                await provider.WriteLookupsAsync(targetProfile, group.Key, values, ct);
                lookupsUpdated += values.Count;
            }

            await _cache.MarkItemsSyncedAsync(pushed, ct);
            targetProfile.LastSyncedUtc = DateTime.UtcNow;
            targetProfile.IsActive = true;
            await _cache.SaveConnectionProfileAsync(targetProfile, ct);

            return new SyncResult
            {
                Succeeded = true,
                PushedCount = pushed.Count,
                LookupsUpdatedCount = lookupsUpdated,
                Message = $"Migrated {pushed.Count} NCR items and {lookupsUpdated} lookup options to '{targetProfile.Name}' while keeping SQLite offline cache active."
            };
        }
        catch (Exception ex)
        {
            return new SyncResult
            {
                Succeeded = false,
                Message = $"Migration failed: {ex.Message}"
            };
        }
    }
}
