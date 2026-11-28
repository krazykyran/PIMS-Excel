using CommunityToolkit.Mvvm.ComponentModel;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.App.Services;

/// <summary>
/// In-session Register filter/sort snapshot so navigating away and back keeps the grid state.
/// </summary>
public sealed class RegisterViewSessionState
{
    public NcrFilterCriteria Filter { get; set; } = new();
    public string? SortColumn { get; set; }
    public NcrSortDirection SortDirection { get; set; } = NcrSortDirection.None;
    public string? SelectedItemNo { get; set; }
}

/// <summary>
/// Shared observable state coordinating header connection pills, status bar, cross-page
/// navigation, and global notifications across all WinUI 3 pages.
/// </summary>
public sealed partial class AppStateService : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly AppSettingsStore _appSettings;
    private readonly IExcelSessionManager? _excelSessions;

    public AppStateService(
        ILocalCacheRepository cache,
        AppSettingsStore appSettings,
        IExcelSessionManager? excelSessions = null)
    {
        _cache = cache;
        _appSettings = appSettings;
        _excelSessions = excelSessions;
    }

    [ObservableProperty]
    private ConnectionProfile? _activeProfile;

    [ObservableProperty]
    private AppSettings _preferences = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingChanges))]
    [NotifyPropertyChangedFor(nameof(PendingChipLabel))]
    private int _pendingChangesCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CachedChipLabel))]
    private int _cachedItemCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConflicts))]
    [NotifyPropertyChangedFor(nameof(ConflictChipLabel))]
    private int _conflictCount;

    [ObservableProperty]
    private string _connectionBadgeText = "Local SQLite Cache (Not Linked)";

    [ObservableProperty]
    private string _connectionBadgeTooltip = "No active connection";

    [ObservableProperty]
    private string _statusLinkText = "Disconnected";

    [ObservableProperty]
    private string _statusSessionModeText = "No session";

    [ObservableProperty]
    private string _statusAccessText = "—";

    [ObservableProperty]
    private string _statusLastSyncText = "Not synced yet";

    [ObservableProperty]
    private string _statusBannerMessage = string.Empty;

    [ObservableProperty]
    private bool _isStatusBannerOpen;

    [ObservableProperty]
    private bool _isStatusError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    /// <summary>
    /// True when the active remote source is currently reachable / attached
    /// (e.g. Desktop Excel session open for SharePoint).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderActionLabel))]
    [NotifyPropertyChangedFor(nameof(HeaderActionGlyph))]
    [NotifyPropertyChangedFor(nameof(HeaderActionTooltip))]
    private bool _isRemoteConnected;

    public bool IsNotBusy => !IsBusy;

    public bool HasPendingChanges => PendingChangesCount > 0;

    public bool HasConflicts => ConflictCount > 0;

    public string CachedChipLabel => $"{CachedItemCount}";

    public string PendingChipLabel => $"{PendingChangesCount}";

    public string ConflictChipLabel => $"{ConflictCount}";

    public string HeaderActionLabel => IsRemoteConnected ? "Sync" : "Connect";

    public string HeaderActionGlyph => IsRemoteConnected
        ? "\uE895"   // Sync
        : "\uE774";  // Globe / connection

    public string HeaderActionTooltip => IsRemoteConnected
        ? "Push local changes and pull latest updates"
        : "Connect to the active Excel / SharePoint / SQL source";

    public NcrFilterCriteria? PendingRegisterFilter { get; set; }

    /// <summary>
    /// Last Register filter/sort while navigating elsewhere in this session.
    /// Restored when returning to the NCR Register (unless a drill-down filter is supplied).
    /// </summary>
    public RegisterViewSessionState? RegisterSessionState { get; set; }

    public event EventHandler<NcrFilterCriteria>? NavigateToRegisterRequested;
    public event EventHandler? NavigateToCacheRequested;
    public event EventHandler? DataChanged;
    public event EventHandler<string>? ThemeChangeRequested;

    public async Task RefreshHeaderStateAsync()
    {
        ActiveProfile = await _cache.GetActiveConnectionProfileAsync();
        Preferences = _appSettings.Current;
        var pending = await _cache.GetPendingChangesAsync();
        var all = await _cache.GetAllItemsAsync();

        PendingChangesCount = pending.Count;
        CachedItemCount = all.Count;

        var details = await EvaluateConnectionDetailsAsync(ActiveProfile);
        IsRemoteConnected = details.IsConnected;

        if (ActiveProfile is null)
        {
            ConnectionBadgeText = "Offline SQLite Cache";
            ConnectionBadgeTooltip = "No active connection";
            StatusLinkText = "Disconnected";
            StatusSessionModeText = "No profile";
            StatusAccessText = "—";
            StatusLastSyncText = "Not synced yet";
            ConflictCount = 0;
            return;
        }

        var providerShort = ActiveProfile.ProviderType switch
        {
            RemoteProviderType.SharePointExcel => "SharePoint",
            RemoteProviderType.SqlServer => "SQL",
            _ => "Excel"
        };

        var linkState = details.IsConnected
            ? (details.IsManagedByPims ? "Connected (background)" : "Connected (attached)")
            : "Disconnected";
        ConnectionBadgeText = $"{providerShort}: {ActiveProfile.Name} · {linkState}";
        ConnectionBadgeTooltip = BuildConnectionSourceTooltip(ActiveProfile);

        StatusLinkText = linkState;
        StatusSessionModeText = details.SessionMode;
        StatusAccessText = details.AccessLabel;
        StatusLastSyncText = ActiveProfile.LastSyncedUtc.HasValue
            ? $"Synced {ActiveProfile.LastSyncedUtc.Value.ToLocalTime():dd/MM HH:mm}"
            : "Not synced yet";
    }

    private static string BuildConnectionSourceTooltip(ConnectionProfile profile)
    {
        switch (profile.ProviderType)
        {
            case RemoteProviderType.SharePointExcel:
            {
                var url = FirstNonEmpty(profile.SharePointLinkUrl, profile.ResolvedWorkbookUrl);
                return string.IsNullOrWhiteSpace(url)
                    ? "SharePoint link not configured — set it on the Connections page."
                    : url;
            }
            case RemoteProviderType.LocalExcel:
                return string.IsNullOrWhiteSpace(profile.LocalFilePath)
                    ? "Local Excel path not configured."
                    : profile.LocalFilePath;
            case RemoteProviderType.SqlServer:
                return string.IsNullOrWhiteSpace(profile.SqlServer) || string.IsNullOrWhiteSpace(profile.SqlDatabase)
                    ? "SQL connection not configured."
                    : $"{profile.SqlServer} / {profile.SqlDatabase}";
            default:
                return profile.Name;
        }
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    public void SetConflictCount(int count) => ConflictCount = Math.Max(0, count);

    public void ClearExcelUserDetached() => _excelSessions?.ClearUserDetached();

    private async Task<ConnectionDetails> EvaluateConnectionDetailsAsync(ConnectionProfile? profile)
    {
        if (profile is null)
        {
            return ConnectionDetails.Disconnected();
        }

        try
        {
            switch (profile.ProviderType)
            {
                case RemoteProviderType.SharePointExcel:
                    if (_excelSessions is null)
                    {
                        return ConnectionDetails.Disconnected(sessionMode: "Excel bridge unavailable");
                    }

                    var status = await _excelSessions.GetSessionStatusAsync(profile);
                    var access = status.IsReadOnly switch
                    {
                        true => "Read-only",
                        false => "Editable",
                        null => "—"
                    };

                    // User clicked Disconnect — treat as disconnected even if Excel still has the workbook.
                    if (_excelSessions.UserDetached)
                    {
                        return new ConnectionDetails(
                            IsConnected: false,
                            IsManagedByPims: false,
                            SessionMode: status.IsConnected
                                ? "Excel open — detached (click Connect)"
                                : "Detached",
                            AccessLabel: status.IsConnected ? access : "—");
                    }

                    if (!status.IsConnected)
                    {
                        return new ConnectionDetails(
                            IsConnected: false,
                            IsManagedByPims: false,
                            SessionMode: "Not open in Excel",
                            AccessLabel: "—");
                    }

                    // Workbook already open → auto-attach (Connected) without launching.
                    var mode = status.IsManagedByPims
                        ? (profile.RunExcelMinimized ? "PIMS background Excel (minimized)" : "PIMS background Excel")
                        : "Attached to your Excel";

                    return new ConnectionDetails(
                        IsConnected: true,
                        IsManagedByPims: status.IsManagedByPims,
                        SessionMode: mode,
                        AccessLabel: access);

                case RemoteProviderType.LocalExcel:
                    var path = profile.LocalFilePath;
                    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                    {
                        return new ConnectionDetails(
                            IsConnected: false,
                            IsManagedByPims: false,
                            SessionMode: "Local Excel file missing",
                            AccessLabel: "—");
                    }

                    var readOnly = (File.GetAttributes(path) & FileAttributes.ReadOnly) == FileAttributes.ReadOnly;
                    return new ConnectionDetails(
                        IsConnected: true,
                        IsManagedByPims: false,
                        SessionMode: "Local / OneDrive file",
                        AccessLabel: readOnly ? "Read-only" : "Editable");

                case RemoteProviderType.SqlServer:
                    var configured = !string.IsNullOrWhiteSpace(profile.SqlServer) &&
                                     !string.IsNullOrWhiteSpace(profile.SqlDatabase);
                    return new ConnectionDetails(
                        IsConnected: configured,
                        IsManagedByPims: false,
                        SessionMode: configured ? "SQL database" : "SQL not configured",
                        AccessLabel: configured ? "Editable" : "—");

                default:
                    return ConnectionDetails.Disconnected();
            }
        }
        catch
        {
            return ConnectionDetails.Disconnected();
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

    private sealed record ConnectionDetails(
        bool IsConnected,
        bool IsManagedByPims,
        string SessionMode,
        string AccessLabel)
    {
        public static ConnectionDetails Disconnected(string sessionMode = "No session")
            => new(false, false, sessionMode, "—");
    }
}
