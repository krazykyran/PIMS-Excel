using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pims.App.Services;
using Pims.Core.Interfaces;
using Pims.Core.Models;

namespace Pims.App.ViewModels;

public sealed partial class ConnectionsViewModel : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly IRemoteDataProviderFactory _providerFactory;
    private readonly ISyncService _syncService;
    private readonly IAuthService _authService;
    private readonly AppStateService _state;

    public ConnectionsViewModel(
        ILocalCacheRepository cache,
        IRemoteDataProviderFactory providerFactory,
        ISyncService syncService,
        IAuthService authService,
        AppStateService state)
    {
        _cache = cache;
        _providerFactory = providerFactory;
        _syncService = syncService;
        _authService = authService;
        _state = state;
    }

    public ObservableCollection<ConnectionProfile> Profiles { get; } = [];
    public ObservableCollection<PendingSyncChange> PendingChanges { get; } = [];

    public IReadOnlyList<RemoteProviderType> ProviderTypes { get; } =
        [RemoteProviderType.LocalExcel, RemoteProviderType.SharePointGraph, RemoteProviderType.SqlServer];

    public IReadOnlyList<SqlAuthMode> SqlAuthModes { get; } =
        [SqlAuthMode.EntraInteractive, SqlAuthMode.WindowsIntegrated, SqlAuthMode.SqlCredentials];

    [ObservableProperty] private ConnectionProfile? _selectedProfile;
    [ObservableProperty] private string _editName = string.Empty;
    [ObservableProperty] private RemoteProviderType _editProviderType = RemoteProviderType.LocalExcel;
    [ObservableProperty] private bool _editIsActive;

    // Local Excel
    [ObservableProperty] private string _editLocalFilePath = string.Empty;
    [ObservableProperty] private string _editWorksheetName = "SCADA";
    [ObservableProperty] private string _editDropdownWorksheetName = "DropDown";
    [ObservableProperty] private double _editHeaderRow = 2;

    // SharePoint Graph
    [ObservableProperty] private string _editTenantId = string.Empty;
    [ObservableProperty] private string _editClientId = string.Empty;
    [ObservableProperty] private string _editSharePointSiteUrl = string.Empty;
    [ObservableProperty] private string _editWorkbookRelativePath = string.Empty;
    [ObservableProperty] private string _editDriveId = string.Empty;
    [ObservableProperty] private string _editDriveItemId = string.Empty;
    [ObservableProperty] private string _authStatusText = "Not signed in";

    // SQL Server / Azure SQL
    [ObservableProperty] private string _editSqlServer = string.Empty;
    [ObservableProperty] private string _editSqlDatabase = "PimsNcr";
    [ObservableProperty] private SqlAuthMode _editSqlAuthMode = SqlAuthMode.EntraInteractive;
    [ObservableProperty] private string _editSqlUsername = string.Empty;
    [ObservableProperty] private string _editSqlPassword = string.Empty;
    [ObservableProperty] private bool _editSqlTrustCert;

    // Local SQLite cache panel
    [ObservableProperty] private string _cacheFilePath = App.LocalCacheDbPath;
    [ObservableProperty] private string _cacheStatsText = "0 cached items • 0 pending sync";
    [ObservableProperty] private string _lastTestResultText = string.Empty;

    public bool IsLocalExcelSelected => EditProviderType == RemoteProviderType.LocalExcel;
    public bool IsSharePointSelected => EditProviderType == RemoteProviderType.SharePointGraph;
    public bool IsSqlSelected => EditProviderType == RemoteProviderType.SqlServer;
    public bool IsSqlCredentialsAuth => EditSqlAuthMode == SqlAuthMode.SqlCredentials;

    partial void OnEditProviderTypeChanged(RemoteProviderType value)
    {
        OnPropertyChanged(nameof(IsLocalExcelSelected));
        OnPropertyChanged(nameof(IsSharePointSelected));
        OnPropertyChanged(nameof(IsSqlSelected));
    }

    partial void OnEditSqlAuthModeChanged(SqlAuthMode value)
    {
        OnPropertyChanged(nameof(IsSqlCredentialsAuth));
    }

    partial void OnSelectedProfileChanged(ConnectionProfile? value)
    {
        if (value is null) return;

        EditName = value.Name;
        EditProviderType = value.ProviderType;
        EditIsActive = value.IsActive;
        EditLocalFilePath = value.LocalFilePath;
        EditWorksheetName = value.WorksheetName;
        EditDropdownWorksheetName = value.DropdownWorksheetName;
        EditHeaderRow = value.HeaderRow;
        EditTenantId = value.TenantId;
        EditClientId = value.ClientId;
        EditSharePointSiteUrl = value.SharePointSiteUrl;
        EditWorkbookRelativePath = value.WorkbookRelativePath;
        EditDriveId = value.DriveId;
        EditDriveItemId = value.DriveItemId;
        EditSqlServer = value.SqlServer;
        EditSqlDatabase = value.SqlDatabase;
        EditSqlAuthMode = value.SqlAuthMode;
        EditSqlUsername = value.SqlUsername;
        EditSqlPassword = value.SqlPassword;
        EditSqlTrustCert = value.SqlTrustServerCertificate;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var profiles = await _cache.GetConnectionProfilesAsync();
        var selectedId = SelectedProfile?.Id;

        Profiles.Clear();
        foreach (var p in profiles)
        {
            Profiles.Add(p);
        }

        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == selectedId)
            ?? Profiles.FirstOrDefault(p => p.IsActive)
            ?? Profiles.FirstOrDefault();

        var pending = await _cache.GetPendingChangesAsync();
        PendingChanges.Clear();
        foreach (var change in pending)
        {
            PendingChanges.Add(change);
        }

        await _state.RefreshHeaderStateAsync();
        CacheStatsText = $"{_state.CachedItemCount} cached items • {PendingChanges.Count} pending sync";
        AuthStatusText = _authService.IsSignedIn
            ? $"Signed in as {_authService.SignedInUserName ?? _authService.SignedInUserEmail}"
            : "Not signed in to Entra ID";
    }

    [RelayCommand]
    public void CreateNewProfile()
    {
        var fresh = new ConnectionProfile
        {
            Name = $"New Connection {Profiles.Count + 1}",
            ProviderType = RemoteProviderType.LocalExcel,
            WorksheetName = "SCADA",
            DropdownWorksheetName = "DropDown",
            HeaderRow = 2,
            MaxColumn = "M"
        };
        Profiles.Add(fresh);
        SelectedProfile = fresh;
    }

    [RelayCommand]
    public async Task SaveProfileAsync()
    {
        var profile = BuildProfileFromEditor();
        var saved = await _cache.SaveConnectionProfileAsync(profile);
        await LoadAsync();
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == saved.Id);
        _state.ShowStatus($"Saved connection profile '{saved.Name}'.");
    }

    [RelayCommand]
    public async Task SetActiveProfileAsync()
    {
        var profile = BuildProfileFromEditor();
        profile.IsActive = true;
        var saved = await _cache.SaveConnectionProfileAsync(profile);
        await _cache.SetActiveConnectionProfileAsync(saved.Id);
        await LoadAsync();
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == saved.Id);
        _state.ShowStatus($"Active connection set to '{saved.Name}'.");
    }

    [RelayCommand]
    public async Task DeleteProfileAsync()
    {
        if (SelectedProfile is null || SelectedProfile.Id == 0) return;
        var name = SelectedProfile.Name;
        await _cache.DeleteConnectionProfileAsync(SelectedProfile.Id);
        await LoadAsync();
        _state.ShowStatus($"Deleted profile '{name}'.");
    }

    [RelayCommand]
    public async Task TestConnectionAsync()
    {
        var profile = BuildProfileFromEditor();
        _state.IsBusy = true;
        try
        {
            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var result = await provider.TestConnectionAsync(profile);
            LastTestResultText = result.Message;
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PullNowAsync()
    {
        var profile = BuildProfileFromEditor();
        profile = await _cache.SaveConnectionProfileAsync(profile);

        _state.IsBusy = true;
        try
        {
            var result = await _syncService.PullAsync(profile);
            await LoadAsync();
            _state.NotifyDataChanged();
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PushNowAsync()
    {
        var profile = BuildProfileFromEditor();
        profile = await _cache.SaveConnectionProfileAsync(profile);

        _state.IsBusy = true;
        try
        {
            var result = await _syncService.PushAsync(profile);
            await LoadAsync();
            _state.NotifyDataChanged();
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task MigrateCacheToSelectedProfileAsync()
    {
        var profile = BuildProfileFromEditor();
        profile = await _cache.SaveConnectionProfileAsync(profile);

        _state.IsBusy = true;
        try
        {
            var result = await _syncService.MigrateCacheToTargetAsync(profile);
            await LoadAsync();
            _state.NotifyDataChanged();
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SignInEntraAsync()
    {
        _state.IsBusy = true;
        try
        {
            await _authService.AcquireGraphTokenAsync(EditTenantId, EditClientId, interactiveIfNeeded: true);
            AuthStatusText = $"Signed in as {_authService.SignedInUserName ?? _authService.SignedInUserEmail}";
            _state.ShowStatus(AuthStatusText);
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Entra ID sign-in failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SignOutEntraAsync()
    {
        await _authService.SignOutAsync(EditTenantId, EditClientId);
        AuthStatusText = "Not signed in to Entra ID";
        _state.ShowStatus("Signed out of Entra ID.");
    }

    [RelayCommand]
    public async Task DiscardAllPendingAsync()
    {
        await _cache.DiscardPendingChangesAsync();
        await LoadAsync();
        _state.NotifyDataChanged();
        _state.ShowStatus("Discarded all pending local changes.");
    }

    private ConnectionProfile BuildProfileFromEditor() => new()
    {
        Id = SelectedProfile?.Id ?? 0,
        Name = string.IsNullOrWhiteSpace(EditName) ? "Unnamed Connection" : EditName.Trim(),
        ProviderType = EditProviderType,
        IsActive = EditIsActive,
        LocalFilePath = EditLocalFilePath.Trim(),
        WorksheetName = string.IsNullOrWhiteSpace(EditWorksheetName) ? "SCADA" : EditWorksheetName.Trim(),
        DropdownWorksheetName = string.IsNullOrWhiteSpace(EditDropdownWorksheetName) ? "DropDown" : EditDropdownWorksheetName.Trim(),
        HeaderRow = Math.Max(1, double.IsNaN(EditHeaderRow) ? 2 : (int)EditHeaderRow),
        MaxColumn = "M",
        TenantId = EditTenantId.Trim(),
        ClientId = EditClientId.Trim(),
        SharePointSiteUrl = EditSharePointSiteUrl.Trim(),
        WorkbookRelativePath = EditWorkbookRelativePath.Trim(),
        DriveId = EditDriveId.Trim(),
        DriveItemId = EditDriveItemId.Trim(),
        SqlServer = EditSqlServer.Trim(),
        SqlDatabase = EditSqlDatabase.Trim(),
        SqlAuthMode = EditSqlAuthMode,
        SqlUsername = EditSqlUsername.Trim(),
        SqlPassword = EditSqlPassword,
        SqlTrustServerCertificate = EditSqlTrustCert,
        LastSyncedUtc = SelectedProfile?.LastSyncedUtc
    };
}
