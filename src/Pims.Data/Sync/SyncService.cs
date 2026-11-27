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
    private readonly IExcelSessionManager? _excelSessions;

    public SyncService(
        ILocalCacheRepository cache,
        IRemoteDataProviderFactory providerFactory,
        IExcelSessionManager? excelSessions = null)
    {
        _cache = cache;
        _providerFactory = providerFactory;
        _excelSessions = excelSessions;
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
            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var remoteSnapshot = await provider.ReadAllItemsAsync(profile, ct);
            var remoteByItemNo = remoteSnapshot.ToDictionary(x => x.ItemNo, StringComparer.OrdinalIgnoreCase);

            var dirtyItems = await _cache.GetDirtyItemsAsync(ct);
            var safeToPush = new List<NcrItem>();
            var conflicts = new List<SyncConflict>();

            if (dirtyItems.Count > 0)
            {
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
            }
            else
            {
                // No dirty flags (e.g. after pulling from another profile) — push rows that
                // still differ from the active remote so profile switches can overwrite intentionally.
                var localItems = await _cache.GetAllItemsAsync(ct);
                foreach (var local in localItems)
                {
                    if (!remoteByItemNo.TryGetValue(local.ItemNo, out var remote))
                    {
                        safeToPush.Add(local);
                        continue;
                    }

                    if (NcrRowHasher.GetDifferingFields(local, remote).Count > 0)
                    {
                        safeToPush.Add(local);
                    }
                }

                if (safeToPush.Count == 0)
                {
                    return new SyncResult
                    {
                        Succeeded = true,
                        Message = "Local cache already matches the remote — nothing to push."
                    };
                }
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

    public async Task<CacheDiffReport> CompareWithRemoteAsync(ConnectionProfile? profile, CancellationToken ct = default)
    {
        var localItems = await _cache.GetAllItemsAsync(ct);

        if (profile is null)
        {
            return NcrCacheDiffCalculator.ComputeDiff(
                localItems,
                remoteItems: null,
                profileName: "No active connection",
                warningMessage: "No active connection profile configured. Showing local pending edits only.");
        }

        // SharePoint via Desktop Excel: never auto-launch from Cache & Diff.
        // User must Connect explicitly (title bar or Connections) before a live remote compare.
        if (profile.ProviderType == RemoteProviderType.SharePointExcel)
        {
            var live = await IsSharePointSessionLiveAsync(profile, ct);
            if (!live)
            {
                return NcrCacheDiffCalculator.ComputeDiff(
                    localItems,
                    remoteItems: null,
                    profileName: profile.Name,
                    warningMessage:
                        "Not connected to Excel. Connect from the title bar or Connections page first, " +
                        "then click Refresh Compare. Showing local pending edits only.");
            }
        }

        try
        {
            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var remoteItems = await provider.ReadAllItemsAsync(profile, ct);

            return NcrCacheDiffCalculator.ComputeDiff(
                localItems,
                remoteItems,
                profileName: profile.Name);
        }
        catch (Exception ex)
        {
            return NcrCacheDiffCalculator.ComputeDiff(
                localItems,
                remoteItems: null,
                profileName: profile.Name,
                warningMessage: $"Could not reach '{profile.Name}' ({ex.Message}). Showing local pending edits only.");
        }
    }

    private async Task<bool> IsSharePointSessionLiveAsync(ConnectionProfile profile, CancellationToken ct)
    {
        if (_excelSessions is null || _excelSessions.UserDetached)
        {
            return false;
        }

        try
        {
            var status = await _excelSessions.GetSessionStatusAsync(profile, ct);
            return status.IsConnected;
        }
        catch
        {
            return false;
        }
    }

    public async Task<SyncResult> PushItemAsync(ConnectionProfile profile, string itemNo, CancellationToken ct = default)
    {
        try
        {
            var local = await _cache.GetByItemNoAsync(itemNo, ct);
            if (local is null)
            {
                return new SyncResult
                {
                    Succeeded = false,
                    Message = $"Item '{itemNo}' was not found in the local cache."
                };
            }

            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var updated = await provider.UpsertItemsAsync(profile, [local], ct);
            await _cache.MarkItemsSyncedAsync(updated, ct);

            profile.LastSyncedUtc = DateTime.UtcNow;
            await _cache.SaveConnectionProfileAsync(profile, ct);

            return new SyncResult
            {
                Succeeded = true,
                PushedCount = updated.Count,
                Message = $"Pushed '{itemNo}' to '{profile.Name}'."
            };
        }
        catch (Exception ex)
        {
            return new SyncResult
            {
                Succeeded = false,
                Message = $"Failed to push '{itemNo}': {ex.Message}"
            };
        }
    }

    public async Task<SyncResult> PullItemAsync(ConnectionProfile profile, NcrItem remoteItem, CancellationToken ct = default)
    {
        try
        {
            var clean = remoteItem.Clone();
            clean.Signed = SignedInitialsParser.Normalize(clean.Signed);
            clean.RemoteRowHash = NcrRowHasher.ComputeHash(clean);
            clean.IsDirty = false;
            clean.IsNew = false;
            clean.LastSyncedUtc = DateTime.UtcNow;

            await _cache.DiscardPendingChangesAsync(clean.ItemNo, ct);
            await _cache.SaveItemLocallyAsync(clean, markDirty: false, ct);
            await _cache.MarkItemsSyncedAsync([clean], ct);

            profile.LastSyncedUtc = DateTime.UtcNow;
            await _cache.SaveConnectionProfileAsync(profile, ct);

            return new SyncResult
            {
                Succeeded = true,
                PulledCount = 1,
                Message = $"Pulled '{clean.ItemNo}' from '{profile.Name}' into local cache."
            };
        }
        catch (Exception ex)
        {
            return new SyncResult
            {
                Succeeded = false,
                Message = $"Failed to pull '{remoteItem.ItemNo}': {ex.Message}"
            };
        }
    }

    public async Task<SyncResult> DiscardLocalItemAsync(string itemNo, NcrItem? remoteSnapshot = null, CancellationToken ct = default)
    {
        try
        {
            var local = await _cache.GetByItemNoAsync(itemNo, ct);
            if (local is null)
            {
                return new SyncResult
                {
                    Succeeded = true,
                    Message = $"Item '{itemNo}' has no local changes."
                };
            }

            if (local.IsNew || remoteSnapshot is null)
            {
                await _cache.DiscardPendingChangesAsync(itemNo, ct);
                return new SyncResult
                {
                    Succeeded = true,
                    Message = local.IsNew
                        ? $"Discarded newly created local item '{itemNo}'."
                        : $"Cleared pending local flag for '{itemNo}'."
                };
            }

            // Revert local modified fields cleanly back to the remote snapshot
            var restored = remoteSnapshot.Clone();
            restored.Signed = SignedInitialsParser.Normalize(restored.Signed);
            restored.RemoteRowHash = NcrRowHasher.ComputeHash(restored);
            restored.IsDirty = false;
            restored.IsNew = false;
            restored.LastSyncedUtc = DateTime.UtcNow;

            await _cache.DiscardPendingChangesAsync(itemNo, ct);
            await _cache.SaveItemLocallyAsync(restored, markDirty: false, ct);
            await _cache.MarkItemsSyncedAsync([restored], ct);

            return new SyncResult
            {
                Succeeded = true,
                PulledCount = 1,
                Message = $"Reverted local edits on '{itemNo}' back to remote version."
            };
        }
        catch (Exception ex)
        {
            return new SyncResult
            {
                Succeeded = false,
                Message = $"Failed to discard local edit on '{itemNo}': {ex.Message}"
            };
        }
    }
}
