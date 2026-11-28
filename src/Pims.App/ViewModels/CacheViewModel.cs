using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pims.App.Services;
using Pims.Core.Interfaces;
using Pims.Core.Models;

namespace Pims.App.ViewModels;

public enum CacheDiffFilter
{
    All = 0,
    Push = 1,
    Pull = 2,
    Conflicts = 3
}

public sealed partial class CacheViewModel : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly ISyncService _syncService;
    private readonly AppStateService _state;

    private IReadOnlyList<CacheDiffItem> _allDiffs = [];

    public CacheViewModel(
        ILocalCacheRepository cache,
        ISyncService syncService,
        AppStateService state)
    {
        _cache = cache;
        _syncService = syncService;
        _state = state;
        _state.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppStateService.IsBusy) or nameof(AppStateService.IsNotBusy))
            {
                IsNotBusy = _state.IsNotBusy;
            }
        };
    }

    public ObservableCollection<CacheDiffItem> VisibleDiffs { get; } = [];
    public ObservableCollection<FieldDiffEntry> SelectedFieldDiffs { get; } = [];

    public IReadOnlyList<CacheDiffFilter> FilterOptions { get; } =
        [CacheDiffFilter.All, CacheDiffFilter.Push, CacheDiffFilter.Pull, CacheDiffFilter.Conflicts];

    [ObservableProperty] private CacheDiffFilter _selectedFilter = CacheDiffFilter.All;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private CacheDiffItem? _selectedDiff;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private bool _hasDiffs;
    [ObservableProperty] private bool _isEmptyState;
    [ObservableProperty] private bool _isNotBusy = true;

    [ObservableProperty] private string _profileSummary = "No active connection";
    [ObservableProperty] private string _cacheFilePath = App.LocalCacheDbPath;
    [ObservableProperty] private string _comparedAtText = "Not compared yet";
    [ObservableProperty] private string? _warningMessage;

    [ObservableProperty] private int _pushCount;
    [ObservableProperty] private int _pullCount;
    [ObservableProperty] private int _conflictCount;
    [ObservableProperty] private int _inSyncCount;
    [ObservableProperty] private int _localCount;
    [ObservableProperty] private int _remoteCount;
    [ObservableProperty] private bool _remoteCompared;
    [ObservableProperty] private int _visibleDiffCount;
    [ObservableProperty] private string _selectedItemNo = string.Empty;
    [ObservableProperty] private string _selectedDirectionLabel = string.Empty;

    [ObservableProperty] private string _emptyStateTitle = "Everything looks in sync";
    [ObservableProperty] private string _emptyStateDetail = "Refresh the comparison against your active remote connection to scan for differences.";

    public bool CanPushSelected => SelectedDiff?.CanPush == true;
    public bool CanPullSelected => SelectedDiff?.CanPull == true;
    public bool CanDiscardSelected => SelectedDiff?.CanDiscardLocal == true;
    public bool HasPushItems => PushCount > 0;
    public bool HasPullItems => PullCount > 0;
    public bool HasConflicts => ConflictCount > 0;
    public bool HasWarning => !string.IsNullOrWhiteSpace(WarningMessage);

    partial void OnSelectedFilterChanged(CacheDiffFilter value) => ApplyFilter(preserveSelection: true);

    partial void OnSearchQueryChanged(string value) => ApplyFilter(preserveSelection: true);

    partial void OnSelectedDiffChanged(CacheDiffItem? value)
    {
        SyncCardSelectionHighlight(value);

        HasSelection = value is not null;
        SelectedItemNo = value?.ItemNo ?? string.Empty;
        SelectedDirectionLabel = value?.DirectionLabel ?? string.Empty;

        SelectedFieldDiffs.Clear();
        if (value is not null)
        {
            foreach (var field in value.FieldDiffs.Where(f => f.IsChanged || value.Kind is CacheDiffKind.LocalAdded or CacheDiffKind.RemoteAdded))
            {
                SelectedFieldDiffs.Add(field);
            }

            // If nothing changed flagged (edge case), still show the full field list
            if (SelectedFieldDiffs.Count == 0)
            {
                foreach (var field in value.FieldDiffs)
                {
                    SelectedFieldDiffs.Add(field);
                }
            }
        }

        OnPropertyChanged(nameof(CanPushSelected));
        OnPropertyChanged(nameof(CanPullSelected));
        OnPropertyChanged(nameof(CanDiscardSelected));
    }

    private void SyncCardSelectionHighlight(CacheDiffItem? selected)
    {
        foreach (var item in VisibleDiffs)
        {
            item.IsSelected = selected is not null &&
                              ReferenceEquals(item, selected);
        }
    }

    partial void OnPushCountChanged(int value) => OnPropertyChanged(nameof(HasPushItems));
    partial void OnPullCountChanged(int value) => OnPropertyChanged(nameof(HasPullItems));
    partial void OnConflictCountChanged(int value) => OnPropertyChanged(nameof(HasConflicts));
    partial void OnWarningMessageChanged(string? value) => OnPropertyChanged(nameof(HasWarning));

    [RelayCommand]
    public async Task LoadAsync()
    {
        _state.IsBusy = true;
        try
        {
            var profile = await _cache.GetActiveConnectionProfileAsync();
            var report = await _syncService.CompareWithRemoteAsync(profile);

            ApplyReport(report, preferredItemNo: SelectedDiff?.ItemNo);
            await _state.RefreshHeaderStateAsync();
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Cache compare failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PushSelectedAsync()
    {
        if (SelectedDiff is null || !SelectedDiff.CanPush)
        {
            return;
        }

        await PushItemCoreAsync(SelectedDiff);
    }

    [RelayCommand]
    public async Task PullSelectedAsync()
    {
        if (SelectedDiff is null || !SelectedDiff.CanPull)
        {
            return;
        }

        await PullItemCoreAsync(SelectedDiff);
    }

    [RelayCommand]
    public async Task DiscardSelectedAsync()
    {
        if (SelectedDiff is null || !SelectedDiff.CanDiscardLocal)
        {
            return;
        }

        await DiscardItemCoreAsync(SelectedDiff);
    }

    public async Task PushItemCoreAsync(CacheDiffItem item)
    {
        var profile = await RequireActiveProfileAsync();
        if (profile is null || !await EnsureRemoteSessionAsync(profile))
        {
            return;
        }

        _state.IsBusy = true;
        try
        {
            var result = await _syncService.PushItemAsync(profile, item.ItemNo);
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
            if (result.Succeeded)
            {
                _state.NotifyDataChanged();
                await ReloadPreservingSelectionAsync(item.ItemNo);
            }
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Push failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    public async Task PullItemCoreAsync(CacheDiffItem item)
    {
        var profile = await RequireActiveProfileAsync();
        if (profile is null || !await EnsureRemoteSessionAsync(profile))
        {
            return;
        }

        if (item.RemoteItem is null)
        {
            _state.ShowStatus($"Cannot pull '{item.ItemNo}' — no remote snapshot available.", isError: true);
            return;
        }

        _state.IsBusy = true;
        try
        {
            var result = await _syncService.PullItemAsync(profile, item.RemoteItem);
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
            if (result.Succeeded)
            {
                _state.NotifyDataChanged();
                await ReloadPreservingSelectionAsync(item.ItemNo);
            }
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Pull failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    public async Task DiscardItemCoreAsync(CacheDiffItem item)
    {
        _state.IsBusy = true;
        try
        {
            var result = await _syncService.DiscardLocalItemAsync(item.ItemNo, item.RemoteItem);
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
            if (result.Succeeded)
            {
                _state.NotifyDataChanged();
                await ReloadPreservingSelectionAsync(item.ItemNo);
            }
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Discard failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PushAllAsync()
    {
        var profile = await RequireActiveProfileAsync();
        if (profile is null || !await EnsureRemoteSessionAsync(profile))
        {
            return;
        }

        var pushTargets = _allDiffs.Where(x => x.CanPush).ToList();
        if (pushTargets.Count == 0)
        {
            // Fall back to SyncService push (dirty rows, or diverge-after-profile-switch)
            _state.IsBusy = true;
            try
            {
                var result = await _syncService.PushAsync(profile);
                _state.ShowStatus(result.Message, isError: !result.Succeeded && result.Conflicts.Count == 0);
                if (result.Conflicts.Count > 0)
                {
                    _state.ShowStatus(
                        $"{result.Message} Open each conflict below and choose Push (keep local) or Pull (take remote).",
                        isError: true);
                }

                _state.NotifyDataChanged();
                await ReloadPreservingSelectionAsync(SelectedDiff?.ItemNo);
            }
            catch (Exception ex)
            {
                _state.ShowStatus($"Push All failed: {ex.Message}", isError: true);
            }
            finally
            {
                _state.IsBusy = false;
            }

            return;
        }

        _state.IsBusy = true;
        try
        {
            var pushed = 0;
            foreach (var item in pushTargets)
            {
                var result = await _syncService.PushItemAsync(profile, item.ItemNo);
                if (result.Succeeded)
                {
                    pushed++;
                }
                else
                {
                    _state.ShowStatus(result.Message, isError: true);
                    break;
                }
            }

            _state.ShowStatus($"Pushed {pushed} local item(s) to '{profile.Name}'.");
            _state.NotifyDataChanged();
            await ReloadPreservingSelectionAsync(SelectedDiff?.ItemNo);
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Push All failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PullAllAsync()
    {
        var profile = await RequireActiveProfileAsync();
        if (profile is null || !await EnsureRemoteSessionAsync(profile))
        {
            return;
        }

        var pullTargets = _allDiffs.Where(x => x.CanPull && x.RemoteItem is not null).ToList();
        if (pullTargets.Count == 0)
        {
            _state.ShowStatus("No remote differences to pull.");
            return;
        }

        _state.IsBusy = true;
        try
        {
            var pulled = 0;
            foreach (var item in pullTargets)
            {
                var result = await _syncService.PullItemAsync(profile, item.RemoteItem!);
                if (result.Succeeded)
                {
                    pulled++;
                }
                else
                {
                    _state.ShowStatus(result.Message, isError: true);
                    break;
                }
            }

            _state.ShowStatus($"Pulled {pulled} remote update(s) into local cache.");
            _state.NotifyDataChanged();
            await ReloadPreservingSelectionAsync(SelectedDiff?.ItemNo);
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Pull All failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task DiscardAllLocalAsync()
    {
        _state.IsBusy = true;
        try
        {
            await _cache.DiscardPendingChangesAsync();
            _state.NotifyDataChanged();
            await ReloadPreservingSelectionAsync(null);
            _state.ShowStatus("Discarded all pending local edits.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Discard All failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    private async Task ReloadPreservingSelectionAsync(string? preferredItemNo)
    {
        var profile = await _cache.GetActiveConnectionProfileAsync();
        var report = await _syncService.CompareWithRemoteAsync(profile);
        ApplyReport(report, preferredItemNo);
        await _state.RefreshHeaderStateAsync();
    }

    private void ApplyReport(CacheDiffReport report, string? preferredItemNo)
    {
        _allDiffs = report.Items;
        PushCount = report.PushCount;
        PullCount = report.PullCount;
        ConflictCount = report.ConflictCount;
        InSyncCount = report.InSyncCount;
        LocalCount = report.TotalLocalCount;
        RemoteCount = report.TotalRemoteCount;
        RemoteCompared = report.RemoteCompared;
        WarningMessage = report.WarningMessage;
        ProfileSummary = report.RemoteCompared
            ? $"Comparing local SQLite ↔ {report.ProfileName}"
            : $"Local pending only — {report.ProfileName}";
        ComparedAtText = $"Compared {report.ComparedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}";

        _state.SetConflictCount(report.ConflictCount);
        ApplyFilter(preserveSelection: false, preferredItemNo);
    }

    private void ApplyFilter(bool preserveSelection, string? preferredItemNo = null)
    {
        var previousItemNo = preferredItemNo ?? (preserveSelection ? SelectedDiff?.ItemNo : null);
        var search = SearchQuery.Trim();

        IEnumerable<CacheDiffItem> filtered = SelectedFilter switch
        {
            CacheDiffFilter.Push => _allDiffs.Where(x => x.CanPush),
            CacheDiffFilter.Pull => _allDiffs.Where(x => x.CanPull),
            CacheDiffFilter.Conflicts => _allDiffs.Where(x => x.IsConflict),
            _ => _allDiffs
        };

        if (!string.IsNullOrEmpty(search))
        {
            filtered = filtered.Where(x =>
                x.ItemNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                x.Section.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        VisibleDiffs.Clear();
        foreach (var item in filtered)
        {
            VisibleDiffs.Add(item);
        }

        HasDiffs = VisibleDiffs.Count > 0;
        IsEmptyState = VisibleDiffs.Count == 0;
        VisibleDiffCount = VisibleDiffs.Count;

        if (IsEmptyState)
        {
            if (!string.IsNullOrEmpty(search))
            {
                EmptyStateTitle = "No matching differences";
                EmptyStateDetail = $"No differences match '{search}'. Clear the search or switch filter.";
            }
            else
            {
                EmptyStateTitle = SelectedFilter switch
                {
                    CacheDiffFilter.Push => "No local changes waiting to push",
                    CacheDiffFilter.Pull => "No remote updates waiting to pull",
                    CacheDiffFilter.Conflicts => "No sync conflicts",
                    _ when RemoteCompared => "Local cache and remote are in sync",
                    _ => "No pending local edits"
                };
                EmptyStateDetail = SelectedFilter switch
                {
                    CacheDiffFilter.All when !RemoteCompared =>
                        "Connect from the title bar or Connections page first, then click Refresh Compare.",
                    CacheDiffFilter.All =>
                        $"{InSyncCount} item(s) match. Local: {LocalCount} • Remote: {RemoteCount}.",
                    _ => "Switch filter or refresh the comparison."
                };
            }

            SelectedDiff = null;
            return;
        }

        SelectedDiff = VisibleDiffs.FirstOrDefault(x =>
                           !string.IsNullOrWhiteSpace(previousItemNo) &&
                           string.Equals(x.ItemNo, previousItemNo, StringComparison.OrdinalIgnoreCase))
                       ?? VisibleDiffs.FirstOrDefault();
    }

    private async Task<ConnectionProfile?> RequireActiveProfileAsync()
    {
        var profile = await _cache.GetActiveConnectionProfileAsync();
        if (profile is null)
        {
            _state.ShowStatus("Set an active connection profile on the Connections page first.", isError: true);
        }

        return profile;
    }

    /// <summary>
    /// SharePoint Excel must already be connected — Cache & Diff never auto-launches Excel.
    /// </summary>
    private async Task<bool> EnsureRemoteSessionAsync(ConnectionProfile profile)
    {
        if (profile.ProviderType != RemoteProviderType.SharePointExcel)
        {
            return true;
        }

        await _state.RefreshHeaderStateAsync();
        if (_state.IsRemoteConnected)
        {
            return true;
        }

        _state.ShowStatus(
            "Connect to Excel first (title bar Connect, or Connections Pull/Test), then try again.",
            isError: true);
        return false;
    }
}
