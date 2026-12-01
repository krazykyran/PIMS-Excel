using Pims.Core.Models;

namespace Pims.Core.Interfaces;

public interface ILocalCacheRepository
{
    Task InitializeAsync(CancellationToken ct = default);

    // NCR items
    Task<IReadOnlyList<NcrItem>> GetAllItemsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<NcrItem>> SearchAndFilterAsync(NcrFilterCriteria criteria, CancellationToken ct = default);
    Task<NcrItem?> GetByItemNoAsync(string itemNo, CancellationToken ct = default);
    Task<NcrItem> SaveItemLocallyAsync(NcrItem item, bool markDirty = true, CancellationToken ct = default);
    Task ReplaceFromRemoteAsync(IReadOnlyList<NcrItem> remoteItems, bool preserveDirtyItems = true, CancellationToken ct = default);
    Task MarkItemsSyncedAsync(IReadOnlyList<NcrItem> syncedItems, CancellationToken ct = default);
    Task DiscardPendingChangesAsync(string? itemNo = null, CancellationToken ct = default);
    Task<IReadOnlyList<NcrItem>> GetDirtyItemsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PendingSyncChange>> GetPendingChangesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetDistinctSectionsAsync(CancellationToken ct = default);

    // Local-only stars (never synced)
    Task<IReadOnlySet<string>> GetStarredItemNosAsync(CancellationToken ct = default);
    Task SetStarredAsync(string itemNo, bool starred, CancellationToken ct = default);
    Task ClearAllStarsAsync(CancellationToken ct = default);

    // Lookups & Signatories
    Task<IReadOnlyList<LookupOption>> GetLookupOptionsAsync(LookupField? field = null, CancellationToken ct = default);
    Task SyncRemoteLookupsAsync(IReadOnlyDictionary<LookupField, IReadOnlyList<string>> remoteLookups, CancellationToken ct = default);
    Task SaveLookupOptionAsync(LookupOption option, CancellationToken ct = default);
    Task DeleteLookupOptionAsync(int id, CancellationToken ct = default);
    Task<IReadOnlyList<SignatoryPreset>> GetSignatoryPresetsAsync(CancellationToken ct = default);
    Task SaveSignatoryPresetAsync(SignatoryPreset preset, CancellationToken ct = default);
    Task DeleteSignatoryPresetAsync(int id, CancellationToken ct = default);

    // Wizard Templates
    Task<IReadOnlyList<WizardTemplate>> GetWizardTemplatesAsync(WizardTargetField? targetField = null, CancellationToken ct = default);
    Task SaveWizardTemplateAsync(WizardTemplate template, CancellationToken ct = default);
    Task DeleteWizardTemplateAsync(int id, CancellationToken ct = default);

    // Connection Profiles & User Preferences
    Task<IReadOnlyList<ConnectionProfile>> GetConnectionProfilesAsync(CancellationToken ct = default);
    Task<ConnectionProfile?> GetActiveConnectionProfileAsync(CancellationToken ct = default);
    Task<ConnectionProfile> SaveConnectionProfileAsync(ConnectionProfile profile, CancellationToken ct = default);
    Task SetActiveConnectionProfileAsync(int profileId, CancellationToken ct = default);
    Task DeleteConnectionProfileAsync(int profileId, CancellationToken ct = default);

    Task<UserPreferences> GetUserPreferencesAsync(CancellationToken ct = default);
    Task SaveUserPreferencesAsync(UserPreferences preferences, CancellationToken ct = default);
}
