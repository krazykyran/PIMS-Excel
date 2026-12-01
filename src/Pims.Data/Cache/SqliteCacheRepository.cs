using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.Data.Cache;

public sealed class SqliteCacheRepository : ILocalCacheRepository
{
    private readonly IDbContextFactory<NcrCacheDbContext> _contextFactory;

    public SqliteCacheRepository(IDbContextFactory<NcrCacheDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        await db.Database.EnsureCreatedAsync(ct);
        await db.EnsureFts5SchemaAsync(ct);
        await db.EnsureConnectionProfileSchemaAsync(ct);
        await db.EnsureStarredSchemaAsync(ct);

        if (!await db.UserPreferences.AnyAsync(ct))
        {
            db.UserPreferences.Add(new UserPreferences { Id = 1 });
        }

        if (!await db.LookupOptions.AnyAsync(ct))
        {
            db.LookupOptions.AddRange(DefaultSeedData.GetDefaultLookups());
        }
        else
        {
            await EnsureMissingDefaultLookupsAsync(db, ct);
        }

        if (!await db.SignatoryPresets.AnyAsync(ct))
        {
            db.SignatoryPresets.AddRange(DefaultSeedData.GetDefaultSignatoryPresets());
        }

        if (!await db.WizardTemplates.AnyAsync(ct))
        {
            db.WizardTemplates.AddRange(DefaultSeedData.GetDefaultWizardTemplates());
        }

        if (!await db.ConnectionProfiles.AnyAsync(ct))
        {
            db.ConnectionProfiles.Add(new ConnectionProfile
            {
                Name = "Local / OneDrive Excel (SCADA)",
                ProviderType = RemoteProviderType.LocalExcel,
                IsActive = true,
                WorksheetName = "SCADA",
                DropdownWorksheetName = "DropDown",
                HeaderRow = 2,
                MaxColumn = "M"
            });
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<NcrItem>> GetAllItemsAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        return await db.NcrItems
            .AsNoTracking()
            .OrderBy(x => x.ExcelRowNumber ?? int.MaxValue)
            .ThenBy(x => x.ItemNo)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<NcrItem>> SearchAndFilterAsync(NcrFilterCriteria criteria, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);

        IQueryable<NcrItem> query = db.NcrItems.AsNoTracking();

        var itemNoTokens = ItemNoListMatcher.ParseTokens(criteria.ItemNoListQuery);
        if (itemNoTokens.Count > 0)
        {
            var candidates = await db.NcrItems.AsNoTracking()
                .Select(x => new { x.Id, x.ItemNo })
                .ToListAsync(ct);
            var matchedIds = candidates
                .Where(x => ItemNoListMatcher.MatchesAny(x.ItemNo, itemNoTokens))
                .Select(x => x.Id)
                .ToList();

            if (matchedIds.Count == 0)
            {
                return [];
            }

            query = query.Where(x => matchedIds.Contains(x.Id));
        }

        // FTS5 full-text search when query text is provided
        if (!string.IsNullOrWhiteSpace(criteria.SearchQuery))
        {
            var ftsIds = await QueryFtsIdsAsync(db, criteria.SearchQuery, ct);
            if (ftsIds.Count == 0)
            {
                // Fallback substring match for partial symbols/codes not tokenized as word prefixes
                var term = criteria.SearchQuery.Trim();
                query = query.Where(x =>
                    EF.Functions.Like(x.ItemNo, $"%{term}%") ||
                    EF.Functions.Like(x.Section, $"%{term}%") ||
                    EF.Functions.Like(x.Details, $"%{term}%") ||
                    EF.Functions.Like(x.ChangesMade, $"%{term}%") ||
                    EF.Functions.Like(x.Signed, $"%{term}%"));
            }
            else
            {
                query = query.Where(x => ftsIds.Contains(x.Id));
            }
        }

        var categories = NcrFilterCriteria.Normalize(criteria.Categories);
        if (categories.Count > 0)
        {
            query = query.Where(x => categories.Contains(x.Category));
        }

        var types = NcrFilterCriteria.Normalize(criteria.Types);
        if (types.Count > 0)
        {
            query = query.Where(x => types.Contains(x.Type));
        }

        var responsibles = NcrFilterCriteria.Normalize(criteria.Responsibles);
        if (responsibles.Count > 0)
        {
            query = query.Where(x => responsibles.Contains(x.Responsible));
        }

        var owners = NcrFilterCriteria.Normalize(criteria.ToBeActionedBy);
        if (owners.Count > 0)
        {
            query = query.Where(x => owners.Contains(x.ToBeActionedBy));
        }

        var priorities = NcrFilterCriteria.Normalize(criteria.Priorities);
        if (priorities.Count > 0)
        {
            query = query.Where(x => priorities.Contains(x.Priority));
        }

        var sections = NcrFilterCriteria.Normalize(criteria.Sections);
        if (sections.Count > 0)
        {
            var includeUnspecified = sections.Any(s =>
                string.Equals(s, NcrFilterCriteria.UnspecifiedSection, StringComparison.OrdinalIgnoreCase));
            var concrete = sections
                .Where(s => !string.Equals(s, NcrFilterCriteria.UnspecifiedSection, StringComparison.OrdinalIgnoreCase))
                .ToList();

            query = query.Where(x =>
                (includeUnspecified && (x.Section == null || x.Section == "")) ||
                concrete.Contains(x.Section));
        }

        var statuses = NcrFilterCriteria.Normalize(criteria.WitnessedStatuses);
        if (statuses.Count > 0)
        {
            query = query.Where(x => statuses.Contains(x.WitnessedStatus));
        }

        if (criteria.OnlyOpen)
        {
            query = query.Where(x =>
                x.WitnessedStatus == "Not Ready" ||
                x.WitnessedStatus == "Ready" ||
                x.WitnessedStatus == "Waiting" ||
                x.WitnessedStatus == "RFIP" ||
                x.WitnessedStatus == "");
        }

        if (criteria.OnlyDirty)
        {
            query = query.Where(x => x.IsDirty || x.IsNew);
        }

        if (criteria.OnlyStarred)
        {
            var starredNos = await db.StarredNcrItems
                .AsNoTracking()
                .Select(x => x.ItemNo)
                .ToListAsync(ct);
            if (starredNos.Count == 0)
            {
                return [];
            }

            query = query.Where(x => starredNos.Contains(x.ItemNo));
        }

        var results = await query
            .OrderBy(x => x.ExcelRowNumber ?? int.MaxValue)
            .ThenBy(x => x.ItemNo)
            .ToListAsync(ct);

        await HydrateStarredAsync(db, results, ct);
        return results;
    }

    public async Task<IReadOnlySet<string>> GetStarredItemNosAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var nos = await db.StarredNcrItems.AsNoTracking().Select(x => x.ItemNo).ToListAsync(ct);
        return new HashSet<string>(nos, StringComparer.OrdinalIgnoreCase);
    }

    public async Task SetStarredAsync(string itemNo, bool starred, CancellationToken ct = default)
    {
        var trimmed = (itemNo ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var existing = await db.StarredNcrItems.FirstOrDefaultAsync(x => x.ItemNo == trimmed, ct);

        if (starred)
        {
            if (existing is null)
            {
                db.StarredNcrItems.Add(new StarredNcrItem
                {
                    ItemNo = trimmed,
                    StarredUtc = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);
            }
        }
        else if (existing is not null)
        {
            db.StarredNcrItems.Remove(existing);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task ClearAllStarsAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        await db.StarredNcrItems.ExecuteDeleteAsync(ct);
    }

    private static async Task HydrateStarredAsync(
        NcrCacheDbContext db,
        IReadOnlyList<NcrItem> items,
        CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return;
        }

        var starred = await db.StarredNcrItems.AsNoTracking().Select(x => x.ItemNo).ToListAsync(ct);
        if (starred.Count == 0)
        {
            return;
        }

        var set = new HashSet<string>(starred, StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            item.IsStarred = set.Contains(item.ItemNo);
        }
    }

    public async Task<NcrItem?> GetByItemNoAsync(string itemNo, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        return await db.NcrItems.AsNoTracking().FirstOrDefaultAsync(x => x.ItemNo == itemNo, ct);
    }

    public async Task<NcrItem> SaveItemLocallyAsync(NcrItem item, bool markDirty = true, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);

        item.Signed = SignedInitialsParser.Normalize(item.Signed);
        item.LastModifiedUtc = DateTime.UtcNow;

        var existing = await db.NcrItems.FirstOrDefaultAsync(x => x.ItemNo == item.ItemNo, ct);
        SyncChangeType changeType;

        if (existing is null)
        {
            item.IsNew = markDirty;
            item.IsDirty = markDirty;
            db.NcrItems.Add(item);
            changeType = SyncChangeType.Added;
        }
        else
        {
            CopyFields(item, existing);
            existing.LastModifiedUtc = item.LastModifiedUtc;
            if (markDirty)
            {
                existing.IsDirty = true;
            }
            item = existing;
            changeType = existing.IsNew ? SyncChangeType.Added : SyncChangeType.Modified;
        }

        if (markDirty)
        {
            var pending = await db.PendingSyncChanges.FirstOrDefaultAsync(x => x.ItemNo == item.ItemNo, ct);
            var summary = $"{item.Section} | {item.Type} | {item.WitnessedStatus}".Trim(' ', '|');
            if (pending is null)
            {
                db.PendingSyncChanges.Add(new PendingSyncChange
                {
                    ItemNo = item.ItemNo,
                    ChangeType = changeType,
                    ChangedUtc = DateTime.UtcNow,
                    Summary = summary
                });
            }
            else
            {
                pending.ChangeType = changeType;
                pending.ChangedUtc = DateTime.UtcNow;
                pending.Summary = summary;
            }
        }

        await db.SaveChangesAsync(ct);
        return item.Clone();
    }

    public async Task ReplaceFromRemoteAsync(IReadOnlyList<NcrItem> remoteItems, bool preserveDirtyItems = true, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);

        var existingMap = await db.NcrItems.ToDictionaryAsync(x => x.ItemNo, StringComparer.OrdinalIgnoreCase, ct);
        var remoteNos = new HashSet<string>(remoteItems.Select(x => x.ItemNo), StringComparer.OrdinalIgnoreCase);

        foreach (var remote in remoteItems)
        {
            remote.Signed = SignedInitialsParser.Normalize(remote.Signed);
            remote.RemoteRowHash = string.IsNullOrEmpty(remote.RemoteRowHash)
                ? NcrRowHasher.ComputeHash(remote)
                : remote.RemoteRowHash;
            remote.LastSyncedUtc = DateTime.UtcNow;

            if (existingMap.TryGetValue(remote.ItemNo, out var local))
            {
                if (preserveDirtyItems && (local.IsDirty || local.IsNew))
                {
                    // Keep user's local edits intact; only refresh row pointer
                    local.ExcelRowNumber = remote.ExcelRowNumber;
                    continue;
                }

                CopyFields(remote, local);
                local.ExcelRowNumber = remote.ExcelRowNumber;
                local.RemoteRowHash = remote.RemoteRowHash;
                local.LastSyncedUtc = remote.LastSyncedUtc;
                local.IsDirty = false;
                local.IsNew = false;
            }
            else
            {
                remote.IsDirty = false;
                remote.IsNew = false;
                db.NcrItems.Add(remote);
            }
        }

        // Remove clean items that no longer exist remotely
        foreach (var local in existingMap.Values)
        {
            if (!remoteNos.Contains(local.ItemNo) && (!preserveDirtyItems || (!local.IsDirty && !local.IsNew)))
            {
                db.NcrItems.Remove(local);
            }
        }

        // Seed discovered sections and signatories into lookups cleanly
        await MergeDiscoveredValuesAsync(db, remoteItems, ct);

        await db.SaveChangesAsync(ct);
    }

    public async Task MarkItemsSyncedAsync(IReadOnlyList<NcrItem> syncedItems, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var now = DateTime.UtcNow;

        foreach (var synced in syncedItems)
        {
            var local = await db.NcrItems.FirstOrDefaultAsync(x => x.ItemNo == synced.ItemNo, ct);
            if (local is not null)
            {
                local.ExcelRowNumber = synced.ExcelRowNumber ?? local.ExcelRowNumber;
                local.RemoteRowHash = NcrRowHasher.ComputeHash(local);
                local.LastSyncedUtc = now;
                local.IsDirty = false;
                local.IsNew = false;
            }

            var outbox = await db.PendingSyncChanges.FirstOrDefaultAsync(x => x.ItemNo == synced.ItemNo, ct);
            if (outbox is not null)
            {
                db.PendingSyncChanges.Remove(outbox);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task DiscardPendingChangesAsync(string? itemNo = null, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);

        if (string.IsNullOrWhiteSpace(itemNo))
        {
            var newItems = await db.NcrItems.Where(x => x.IsNew).ToListAsync(ct);
            db.NcrItems.RemoveRange(newItems);

            var dirtyItems = await db.NcrItems.Where(x => x.IsDirty && !x.IsNew).ToListAsync(ct);
            foreach (var item in dirtyItems)
            {
                item.IsDirty = false;
            }

            var allPending = await db.PendingSyncChanges.ToListAsync(ct);
            db.PendingSyncChanges.RemoveRange(allPending);
        }
        else
        {
            var item = await db.NcrItems.FirstOrDefaultAsync(x => x.ItemNo == itemNo, ct);
            if (item is not null)
            {
                if (item.IsNew)
                {
                    db.NcrItems.Remove(item);
                }
                else
                {
                    item.IsDirty = false;
                }
            }

            var pending = await db.PendingSyncChanges.FirstOrDefaultAsync(x => x.ItemNo == itemNo, ct);
            if (pending is not null)
            {
                db.PendingSyncChanges.Remove(pending);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<NcrItem>> GetDirtyItemsAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        return await db.NcrItems
            .AsNoTracking()
            .Where(x => x.IsDirty || x.IsNew)
            .OrderBy(x => x.ItemNo)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PendingSyncChange>> GetPendingChangesAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        return await db.PendingSyncChanges
            .AsNoTracking()
            .OrderByDescending(x => x.ChangedUtc)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<string>> GetDistinctSectionsAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var fromItems = await db.NcrItems
            .AsNoTracking()
            .Where(x => x.Section != "")
            .Select(x => x.Section)
            .ToListAsync(ct);

        var fromLookups = await db.LookupOptions
            .AsNoTracking()
            .Where(x => x.Field == LookupField.Section && x.IsEnabled)
            .Select(x => x.Value)
            .ToListAsync(ct);

        return fromItems
            .Concat(fromLookups)
            .Select(x => x.Trim())
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<LookupOption>> GetLookupOptionsAsync(LookupField? field = null, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        IQueryable<LookupOption> q = db.LookupOptions.AsNoTracking();
        if (field.HasValue)
        {
            q = q.Where(x => x.Field == field.Value);
        }

        return await q
            .OrderBy(x => x.Field)
            .ThenBy(x => x.DisplayOrder)
            .ThenBy(x => x.Value)
            .ToListAsync(ct);
    }

    public async Task SyncRemoteLookupsAsync(
        IReadOnlyDictionary<LookupField, IReadOnlyList<string>> remoteLookups,
        CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);

        foreach (var (field, values) in remoteLookups)
        {
            if (values.Count == 0)
            {
                continue;
            }

            var existing = await db.LookupOptions
                .Where(x => x.Field == field)
                .ToListAsync(ct);

            var existingByValue = existing.ToDictionary(x => x.Value, StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < values.Count; i++)
            {
                var val = values[i].Trim();
                if (string.IsNullOrEmpty(val))
                {
                    continue;
                }

                if (existingByValue.TryGetValue(val, out var option))
                {
                    option.DisplayOrder = i + 1;
                    option.IsFromRemote = true;
                    option.IsEnabled = true;
                }
                else
                {
                    db.LookupOptions.Add(new LookupOption
                    {
                        Field = field,
                        Value = val,
                        DisplayOrder = i + 1,
                        IsFromRemote = true,
                        IsEnabled = true
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task SaveLookupOptionAsync(LookupOption option, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        option.Value = option.Value.Trim();

        if (option.Id == 0)
        {
            var duplicate = await db.LookupOptions.FirstOrDefaultAsync(
                x => x.Field == option.Field && x.Value == option.Value, ct);
            if (duplicate is not null)
            {
                duplicate.IsEnabled = option.IsEnabled;
                duplicate.DisplayOrder = option.DisplayOrder;
            }
            else
            {
                db.LookupOptions.Add(option);
            }
        }
        else
        {
            db.LookupOptions.Update(option);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteLookupOptionAsync(int id, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await db.LookupOptions.FindAsync([id], ct);
        if (entity is not null)
        {
            db.LookupOptions.Remove(entity);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<IReadOnlyList<SignatoryPreset>> GetSignatoryPresetsAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        return await db.SignatoryPresets
            .AsNoTracking()
            .OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);
    }

    public async Task SaveSignatoryPresetAsync(SignatoryPreset preset, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        if (preset.Id == 0)
        {
            db.SignatoryPresets.Add(preset);
        }
        else
        {
            db.SignatoryPresets.Update(preset);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteSignatoryPresetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await db.SignatoryPresets.FindAsync([id], ct);
        if (entity is not null)
        {
            db.SignatoryPresets.Remove(entity);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<IReadOnlyList<WizardTemplate>> GetWizardTemplatesAsync(WizardTargetField? targetField = null, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        IQueryable<WizardTemplate> q = db.WizardTemplates.AsNoTracking();
        if (targetField.HasValue)
        {
            q = q.Where(x => x.TargetField == targetField.Value);
        }

        return await q
            .OrderBy(x => x.TargetField)
            .ThenBy(x => x.DisplayOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);
    }

    public async Task SaveWizardTemplateAsync(WizardTemplate template, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        if (template.Id == 0)
        {
            db.WizardTemplates.Add(template);
        }
        else
        {
            db.WizardTemplates.Update(template);
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteWizardTemplateAsync(int id, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await db.WizardTemplates.FindAsync([id], ct);
        if (entity is not null)
        {
            db.WizardTemplates.Remove(entity);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<IReadOnlyList<ConnectionProfile>> GetConnectionProfilesAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        return await db.ConnectionProfiles
            .AsNoTracking()
            .OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);
    }

    public async Task<ConnectionProfile?> GetActiveConnectionProfileAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        return await db.ConnectionProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.IsActive, ct)
            ?? await db.ConnectionProfiles.AsNoTracking().FirstOrDefaultAsync(ct);
    }

    public async Task<ConnectionProfile> SaveConnectionProfileAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);

        if (profile.IsActive)
        {
            var others = await db.ConnectionProfiles.Where(x => x.Id != profile.Id && x.IsActive).ToListAsync(ct);
            foreach (var other in others)
            {
                other.IsActive = false;
            }
        }

        if (profile.Id == 0)
        {
            db.ConnectionProfiles.Add(profile);
        }
        else
        {
            db.ConnectionProfiles.Update(profile);
        }

        await db.SaveChangesAsync(ct);
        return profile;
    }

    public async Task SetActiveConnectionProfileAsync(int profileId, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var profiles = await db.ConnectionProfiles.ToListAsync(ct);
        foreach (var p in profiles)
        {
            p.IsActive = p.Id == profileId;
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteConnectionProfileAsync(int profileId, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await db.ConnectionProfiles.FindAsync([profileId], ct);
        if (entity is not null)
        {
            db.ConnectionProfiles.Remove(entity);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<UserPreferences> GetUserPreferencesAsync(CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        return await db.UserPreferences.AsNoTracking().FirstOrDefaultAsync(ct) ?? new UserPreferences();
    }

    public async Task SaveUserPreferencesAsync(UserPreferences preferences, CancellationToken ct = default)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(ct);
        preferences.Id = 1;
        var existing = await db.UserPreferences.FindAsync([1], ct);
        if (existing is null)
        {
            db.UserPreferences.Add(preferences);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(preferences);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task<List<int>> QueryFtsIdsAsync(NcrCacheDbContext db, string rawQuery, CancellationToken ct)
    {
        var ftsExpression = BuildFts5Query(rawQuery);
        if (string.IsNullOrWhiteSpace(ftsExpression))
        {
            return [];
        }

        var ids = new List<int>();
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await conn.OpenAsync(ct);
        }

        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT rowid FROM NcrItemsFts WHERE NcrItemsFts MATCH @q;";
            cmd.Parameters.Add(new SqliteParameter("@q", ftsExpression));

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                ids.Add(reader.GetInt32(0));
            }
        }
        catch (SqliteException)
        {
            return [];
        }
        finally
        {
            if (shouldClose)
            {
                await conn.CloseAsync();
            }
        }

        return ids;
    }

    /// <summary>
    /// Inserts any DefaultSeedData lookup values missing from an existing cache
    /// (e.g. new Witnessed Status options added in a later app version).
    /// </summary>
    private static async Task EnsureMissingDefaultLookupsAsync(NcrCacheDbContext db, CancellationToken ct)
    {
        var existing = await db.LookupOptions
            .Select(x => new { x.Field, x.Value })
            .ToListAsync(ct);

        var existingByField = existing
            .GroupBy(x => x.Field)
            .ToDictionary(
                g => g.Key,
                g => new HashSet<string>(g.Select(x => x.Value), StringComparer.OrdinalIgnoreCase));

        var maxOrderByField = await db.LookupOptions
            .GroupBy(x => x.Field)
            .Select(g => new { Field = g.Key, MaxOrder = g.Max(x => x.DisplayOrder) })
            .ToDictionaryAsync(x => x.Field, x => x.MaxOrder, ct);

        var added = false;
        foreach (var seed in DefaultSeedData.GetDefaultLookups())
        {
            if (existingByField.TryGetValue(seed.Field, out var values) &&
                values.Contains(seed.Value))
            {
                continue;
            }

            var nextOrder = maxOrderByField.TryGetValue(seed.Field, out var max) ? max + 1 : seed.DisplayOrder;
            maxOrderByField[seed.Field] = nextOrder;

            db.LookupOptions.Add(new LookupOption
            {
                Field = seed.Field,
                Value = seed.Value,
                DisplayOrder = nextOrder,
                IsFromRemote = false,
                IsEnabled = true
            });

            if (!existingByField.TryGetValue(seed.Field, out values))
            {
                values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                existingByField[seed.Field] = values;
            }

            values.Add(seed.Value);
            added = true;
        }

        if (added)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private static string BuildFts5Query(string input)
    {
        var tokens = input
            .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Replace("\"", string.Empty, StringComparison.Ordinal).Trim())
            .Where(t => t.Length > 0)
            .ToList();

        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (i > 0) sb.Append(" AND ");
            sb.Append('"').Append(tokens[i]).Append("\"*");
        }

        return sb.ToString();
    }

    private static async Task MergeDiscoveredValuesAsync(
        NcrCacheDbContext db,
        IReadOnlyList<NcrItem> items,
        CancellationToken ct)
    {
        var existingSections = await db.LookupOptions
            .Where(x => x.Field == LookupField.Section)
            .Select(x => x.Value)
            .ToListAsync(ct);
        var sectionSet = new HashSet<string>(existingSections, StringComparer.OrdinalIgnoreCase);

        var order = sectionSet.Count + 1;
        foreach (var sec in items.Select(x => x.Section.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (sectionSet.Add(sec))
            {
                db.LookupOptions.Add(new LookupOption
                {
                    Field = LookupField.Section,
                    Value = sec,
                    DisplayOrder = order++,
                    IsFromRemote = true,
                    IsEnabled = true
                });
            }
        }

        var existingSignatories = await db.LookupOptions
            .Where(x => x.Field == LookupField.Signatory)
            .Select(x => x.Value)
            .ToListAsync(ct);
        var sigSet = new HashSet<string>(existingSignatories, StringComparer.OrdinalIgnoreCase);

        var sigOrder = sigSet.Count + 1;
        foreach (var sig in items.SelectMany(x => SignedInitialsParser.Parse(x.Signed)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (sig.Length <= 6 && sigSet.Add(sig))
            {
                db.LookupOptions.Add(new LookupOption
                {
                    Field = LookupField.Signatory,
                    Value = sig,
                    DisplayOrder = sigOrder++,
                    IsFromRemote = true,
                    IsEnabled = true
                });
            }
        }
    }

    private static void CopyFields(NcrItem src, NcrItem dst)
    {
        dst.Date = src.Date;
        dst.Category = src.Category;
        dst.Type = src.Type;
        dst.Responsible = src.Responsible;
        dst.Priority = src.Priority;
        dst.Section = src.Section;
        dst.Details = src.Details;
        dst.ChangesMade = src.ChangesMade;
        dst.ToBeActionedBy = src.ToBeActionedBy;
        dst.WitnessedStatus = src.WitnessedStatus;
        dst.CompletedDate = src.CompletedDate;
        dst.Signed = SignedInitialsParser.Normalize(src.Signed);
    }
}
