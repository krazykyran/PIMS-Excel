using CommunityToolkit.Mvvm.ComponentModel;
using Pims.Core.Interfaces;
using Pims.Core.Models;

namespace Pims.App.Services;

/// <summary>
/// Shared observable state coordinating header connection pills, cross-page drill-down navigation,
/// and global notifications across all WinUI 3 pages.
/// </summary>
public sealed partial class AppStateService : ObservableObject
{
    private readonly ILocalCacheRepository _cache;

    public AppStateService(ILocalCacheRepository cache)
    {
        _cache = cache;
    }

    [ObservableProperty]
    private ConnectionProfile? _activeProfile;

    [ObservableProperty]
    private UserPreferences _preferences = new();

    [ObservableProperty]
    private int _pendingChangesCount;

    [ObservableProperty]
    private int _cachedItemCount;

    [ObservableProperty]
    private string _connectionBadgeText = "Local SQLite Cache (Not Linked)";

    [ObservableProperty]
    private string _statusBannerMessage = string.Empty;

    [ObservableProperty]
    private bool _isStatusBannerOpen;

    [ObservableProperty]
    private bool _isStatusError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    public NcrFilterCriteria? PendingRegisterFilter { get; set; }

    public event EventHandler<NcrFilterCriteria>? NavigateToRegisterRequested;
    public event EventHandler? NavigateToCacheRequested;
    public event EventHandler? DataChanged;
    public event EventHandler<string>? ThemeChangeRequested;

    public async Task RefreshHeaderStateAsync()
    {
        ActiveProfile = await _cache.GetActiveConnectionProfileAsync();
        Preferences = await _cache.GetUserPreferencesAsync();
        var pending = await _cache.GetPendingChangesAsync();
        var all = await _cache.GetAllItemsAsync();

        PendingChangesCount = pending.Count;
        CachedItemCount = all.Count;

        if (ActiveProfile is null)
        {
            ConnectionBadgeText = "Offline SQLite Cache";
        }
        else
        {
            var providerLabel = ActiveProfile.ProviderType switch
            {
                RemoteProviderType.SharePointExcel => "SharePoint (Excel)",
                RemoteProviderType.SqlServer => "SQL Database",
                _ => "Excel (Local/OneDrive)"
            };

            var syncInfo = ActiveProfile.LastSyncedUtc.HasValue
                ? $"Synced {ActiveProfile.LastSyncedUtc.Value.ToLocalTime():HH:mm}"
                : "Not synced yet";

            var pendingSuffix = PendingChangesCount > 0 ? $" • {PendingChangesCount} pending" : string.Empty;
            ConnectionBadgeText = $"{providerLabel}: {ActiveProfile.Name} ({syncInfo}{pendingSuffix})";
        }
    }

    public void ShowStatus(string message, bool isError = false)
    {
        StatusBannerMessage = message;
        IsStatusError = isError;
        IsStatusBannerOpen = !string.IsNullOrWhiteSpace(message);
    }

    public void RequestNavigateToRegister(NcrFilterCriteria filter)
    {
        PendingRegisterFilter = filter;
        NavigateToRegisterRequested?.Invoke(this, filter);
    }

    public void RequestNavigateToCache() => NavigateToCacheRequested?.Invoke(this, EventArgs.Empty);

    public void NotifyDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);

    public void NotifyThemeChanged(string theme) => ThemeChangeRequested?.Invoke(this, theme);
}
