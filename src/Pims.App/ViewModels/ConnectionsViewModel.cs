using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pims.App.Services;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.App.ViewModels;

public sealed partial class ConnectionsViewModel : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly IRemoteDataProviderFactory _providerFactory;
    private readonly ISyncService _syncService;
    private readonly IExcelSessionManager? _excelSessions;
    private readonly AppStateService _state;

    public ConnectionsViewModel(
        ILocalCacheRepository cache,
        IRemoteDataProviderFactory providerFactory,
        ISyncService syncService,
        AppStateService state,
        IExcelSessionManager? excelSessions = null)
    {
        _cache = cache;
        _providerFactory = providerFactory;
        _syncService = syncService;
        _state = state;
        _excelSessions = excelSessions;
    }

    public ObservableCollection<ConnectionProfile> Profiles { get; } = [];
    public ObservableCollection<PendingSyncChange> PendingChanges { get; } = [];
    public ObservableCollection<DetectedExcelWorkbook> DetectedWorkbooks { get; } = [];

    public IReadOnlyList<RemoteProviderType> ProviderTypes { get; } =
        [RemoteProviderType.LocalExcel, RemoteProviderType.SharePointExcel, RemoteProviderType.SqlServer];

    public IReadOnlyList<SqlAuthMode> SqlAuthModes { get; } =
        [SqlAuthMode.EntraInteractive, SqlAuthMode.WindowsIntegrated, SqlAuthMode.SqlCredentials];

    [ObservableProperty] private ConnectionProfile? _selectedProfile;
    [ObservableProperty] private string _editName = string.Empty;
    [ObservableProperty] private RemoteProviderType _editProviderType = RemoteProviderType.LocalExcel;
    [ObservableProperty] private bool _editIsActive;

    // Local / OneDrive Excel
    [ObservableProperty] private string _editLocalFilePath = string.Empty;
    [ObservableProperty] private string _editWorksheetName = "SCADA";
    [ObservableProperty] private string _editDropdownWorksheetName = "DropDown";
    [ObservableProperty] private double _editHeaderRow = 2;

    // SharePoint via Desktop Excel
    [ObservableProperty] private string _editSharePointLinkUrl = string.Empty;
    [ObservableProperty] private string _editResolvedWorkbookUrl = string.Empty;
    [ObservableProperty] private string _editWorkbookDisplayName = string.Empty;
    [ObservableProperty] private bool _editRunExcelMinimized = true;
    [ObservableProperty] private bool _editKeepExcelSessionOpen = true;
    [ObservableProperty] private string _excelSessionStatusText = "Not checked yet.";
    [ObservableProperty] private bool _hasManagedExcelSession;

    [ObservableProperty] private bool _canDisconnectExcel;
    [ObservableProperty] private bool _hasDetectedWorkbooks;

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
    public bool IsSharePointSelected => EditProviderType == RemoteProviderType.SharePointExcel;
    public bool IsExcelSchemaVisible => IsLocalExcelSelected || IsSharePointSelected;
    public bool IsSqlSelected => EditProviderType == RemoteProviderType.SqlServer;
    public bool IsSqlCredentialsAuth => EditSqlAuthMode == SqlAuthMode.SqlCredentials;

    /// <summary>
    /// True when a silent-launch cache URL exists and differs from the user-facing SharePoint link.
    /// </summary>
    public bool HasDistinctResolvedWorkbookUrl =>
        !string.IsNullOrWhiteSpace(EditResolvedWorkbookUrl) &&
        !string.Equals(
            EditResolvedWorkbookUrl.Trim(),
            EditSharePointLinkUrl.Trim(),
            StringComparison.OrdinalIgnoreCase);

    partial void OnEditProviderTypeChanged(RemoteProviderType value)
    {
        OnPropertyChanged(nameof(IsLocalExcelSelected));
        OnPropertyChanged(nameof(IsSharePointSelected));
        OnPropertyChanged(nameof(IsExcelSchemaVisible));
        OnPropertyChanged(nameof(IsSqlSelected));

        if (value == RemoteProviderType.SharePointExcel)
        {
            _ = RefreshExcelSessionStatusAsync();
        }
    }

    partial void OnEditSharePointLinkUrlChanged(string value) =>
        OnPropertyChanged(nameof(HasDistinctResolvedWorkbookUrl));

    partial void OnEditResolvedWorkbookUrlChanged(string value) =>
        OnPropertyChanged(nameof(HasDistinctResolvedWorkbookUrl));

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

        EditSharePointLinkUrl = value.SharePointLinkUrl;
        EditResolvedWorkbookUrl = value.ResolvedWorkbookUrl;
        EditWorkbookDisplayName = value.WorkbookDisplayName;
        EditRunExcelMinimized = value.RunExcelMinimized;
        EditKeepExcelSessionOpen = value.KeepExcelSessionOpen;

        EditSqlServer = value.SqlServer;
        EditSqlDatabase = value.SqlDatabase;
        EditSqlAuthMode = value.SqlAuthMode;
        EditSqlUsername = value.SqlUsername;
        EditSqlPassword = value.SqlPassword;
        EditSqlTrustCert = value.SqlTrustServerCertificate;

        if (value.ProviderType == RemoteProviderType.SharePointExcel)
        {
            _ = RefreshExcelSessionStatusAsync();
        }
    }

    [RelayCommand]
    public async Task LoadAsync() => await LoadInternalAsync(selectProfileId: null);

    private async Task LoadInternalAsync(int? selectProfileId)
    {
        var profiles = await _cache.GetConnectionProfilesAsync();
        var targetId = selectProfileId ?? SelectedProfile?.Id;

        Profiles.Clear();
        foreach (var p in profiles)
        {
            Profiles.Add(p);
        }

        SelectedProfile = Profiles.FirstOrDefault(p => targetId.HasValue && targetId.Value > 0 && p.Id == targetId.Value)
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

        if (IsSharePointSelected)
        {
            await RefreshExcelSessionStatusAsync();
        }
    }

    [RelayCommand]
    public void CreateNewProfile()
    {
        var fresh = new ConnectionProfile
        {
            Name = $"New Connection {Profiles.Count + 1}",
            ProviderType = RemoteProviderType.SharePointExcel,
            WorksheetName = "SCADA",
            DropdownWorksheetName = "DropDown",
            HeaderRow = 2,
            MaxColumn = "M",
            RunExcelMinimized = true,
            KeepExcelSessionOpen = true
        };
        Profiles.Add(fresh);
        SelectedProfile = fresh;
    }

    [RelayCommand]
    public async Task SaveProfileAsync()
    {
        try
        {
            var profile = BuildProfileFromEditor();
            var saved = await _cache.SaveConnectionProfileAsync(profile);
            await LoadInternalAsync(saved.Id);
            LastTestResultText = $"Saved profile '{saved.Name}'.";
            _state.ShowStatus($"Saved connection profile '{saved.Name}'.");
        }
        catch (Exception ex)
        {
            LastTestResultText = $"Save failed: {ex.Message}";
            _state.ShowStatus($"Failed to save profile: {ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    public async Task SetActiveProfileAsync()
    {
        try
        {
            var profile = BuildProfileFromEditor();
            profile.IsActive = true;
            var saved = await _cache.SaveConnectionProfileAsync(profile);
            await _cache.SetActiveConnectionProfileAsync(saved.Id);
            await LoadInternalAsync(saved.Id);
            LastTestResultText = $"Active connection set to '{saved.Name}'.";
            _state.ShowStatus($"Active connection set to '{saved.Name}'.");
        }
        catch (Exception ex)
        {
            LastTestResultText = $"Set Active failed: {ex.Message}";
            _state.ShowStatus($"Failed to set active profile: {ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    public async Task DeleteProfileAsync()
    {
        if (SelectedProfile is null) return;
        try
        {
            var name = SelectedProfile.Name;
            if (SelectedProfile.Id == 0)
            {
                Profiles.Remove(SelectedProfile);
                SelectedProfile = Profiles.FirstOrDefault();
            }
            else
            {
                await _cache.DeleteConnectionProfileAsync(SelectedProfile.Id);
                await LoadAsync();
            }

            _state.ShowStatus($"Deleted profile '{name}'.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Failed to delete profile: {ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    public async Task TestConnectionAsync()
    {
        var profile = BuildProfileFromEditor();
        _state.IsBusy = true;
        try
        {
            if (profile.ProviderType == RemoteProviderType.SharePointExcel)
            {
                _excelSessions?.ClearUserDetached();
            }

            var provider = _providerFactory.GetProvider(profile.ProviderType);
            var result = await provider.TestConnectionAsync(profile);

            // Sync back any resolved workbook metadata captured during Desktop Excel connection
            if (profile.ProviderType == RemoteProviderType.SharePointExcel)
            {
                if (!string.IsNullOrWhiteSpace(profile.ResolvedWorkbookUrl))
                {
                    EditResolvedWorkbookUrl = profile.ResolvedWorkbookUrl;
                }

                if (!string.IsNullOrWhiteSpace(profile.WorkbookDisplayName))
                {
                    EditWorkbookDisplayName = profile.WorkbookDisplayName;
                }

                await RefreshExcelSessionStatusAsync();
            }

            await _state.RefreshHeaderStateAsync();
            LastTestResultText = result.Message;
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        catch (Exception ex)
        {
            LastTestResultText = $"Test connection failed: {ex.Message}";
            _state.ShowStatus($"Test connection failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PullNowAsync()
    {
        _state.IsBusy = true;
        try
        {
            var profile = BuildProfileFromEditor();
            profile = await _cache.SaveConnectionProfileAsync(profile);
            var result = await _syncService.PullAsync(profile);
            await LoadAsync();
            SelectedProfile = Profiles.FirstOrDefault(p => p.Id == profile.Id);
            _state.NotifyDataChanged();
            LastTestResultText = result.Message;
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        catch (Exception ex)
        {
            LastTestResultText = $"Pull failed: {ex.Message}";
            _state.ShowStatus($"Pull failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PushNowAsync()
    {
        _state.IsBusy = true;
        try
        {
            var profile = BuildProfileFromEditor();
            profile = await _cache.SaveConnectionProfileAsync(profile);
            var result = await _syncService.PushAsync(profile);
            await LoadAsync();
            SelectedProfile = Profiles.FirstOrDefault(p => p.Id == profile.Id);
            _state.NotifyDataChanged();
            LastTestResultText = result.Message;
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        catch (Exception ex)
        {
            LastTestResultText = $"Push failed: {ex.Message}";
            _state.ShowStatus($"Push failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task MigrateCacheToSelectedProfileAsync()
    {
        _state.IsBusy = true;
        try
        {
            var profile = BuildProfileFromEditor();
            profile = await _cache.SaveConnectionProfileAsync(profile);
            var result = await _syncService.MigrateCacheToTargetAsync(profile);
            await LoadAsync();
            SelectedProfile = Profiles.FirstOrDefault(p => p.Id == profile.Id);
            _state.NotifyDataChanged();
            LastTestResultText = result.Message;
            _state.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        catch (Exception ex)
        {
            LastTestResultText = $"Migration failed: {ex.Message}";
            _state.ShowStatus($"Migration failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task DetectOpenExcelWorkbooksAsync()
    {
        if (_excelSessions is null)
        {
            _state.ShowStatus("Desktop Excel automation is only available on Windows.", isError: true);
            return;
        }

        _state.IsBusy = true;
        try
        {
            var open = await _excelSessions.DetectOpenWorkbooksAsync();
            DetectedWorkbooks.Clear();
            foreach (var wb in open)
            {
                DetectedWorkbooks.Add(wb);
            }

            HasDetectedWorkbooks = DetectedWorkbooks.Count > 0;
            if (DetectedWorkbooks.Count == 0)
            {
                _state.ShowStatus("No open workbooks detected in Desktop Excel. Open your SharePoint file in Excel or paste the link directly.");
            }
            else
            {
                _state.ShowStatus($"Found {DetectedWorkbooks.Count} open Desktop Excel workbook(s). Click one to populate this profile.");
            }

            await RefreshExcelSessionStatusAsync();
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Could not scan open Excel workbooks: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    public void ApplyDetectedWorkbook(DetectedExcelWorkbook workbook)
    {
        EditSharePointLinkUrl = workbook.FullName;
        EditResolvedWorkbookUrl = SharePointWorkbookMatcher.HasExcelFileExtension(workbook.FullName)
            ? workbook.FullName
            : string.Empty;
        EditWorkbookDisplayName = workbook.Name;

        if (string.IsNullOrWhiteSpace(EditName) || EditName.StartsWith("New Connection", StringComparison.OrdinalIgnoreCase))
        {
            EditName = $"SharePoint Excel ({Path.GetFileNameWithoutExtension(workbook.Name)})";
        }

        _state.ShowStatus($"Selected open Excel workbook '{workbook.Name}'. Click Save Profile or Test Connection.");
        _ = RefreshExcelSessionStatusAsync();
    }

    [RelayCommand]
    public async Task RefreshExcelSessionStatusAsync()
    {
        if (_excelSessions is null)
        {
            ExcelSessionStatusText = "Desktop Excel bridge unavailable on this platform.";
            HasManagedExcelSession = false;
            CanDisconnectExcel = false;
            return;
        }

        try
        {
            var profile = BuildProfileFromEditor();
            var status = await _excelSessions.GetSessionStatusAsync(profile);
            ExcelSessionStatusText = status.SummaryText;
            HasManagedExcelSession = _excelSessions.HasManagedSessions;
            CanDisconnectExcel = !_excelSessions.UserDetached &&
                                 (status.IsConnected || HasManagedExcelSession);
        }
        catch (Exception ex)
        {
            ExcelSessionStatusText = $"Could not inspect Excel session: {ex.Message}";
            HasManagedExcelSession = _excelSessions.HasManagedSessions;
            CanDisconnectExcel = !_excelSessions.UserDetached && HasManagedExcelSession;
        }
    }

    [RelayCommand]
    public async Task DisconnectExcelAsync()
    {
        if (_excelSessions is null)
        {
            _state.ShowStatus("Desktop Excel automation is only available on Windows.", isError: true);
            return;
        }

        _state.IsBusy = true;
        try
        {
            // Detach only — leave Excel running (including PIMS-started background sessions).
            await _excelSessions.DetachLeavingExcelRunningAsync();
            await RefreshExcelSessionStatusAsync();
            await _state.RefreshHeaderStateAsync();
            _state.ShowStatus("Detached from Excel (left running). Click Connect when you are ready to attach again.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Disconnect failed: {ex.Message}", isError: true);
        }
        finally
        {
            _state.IsBusy = false;
        }
    }

    [RelayCommand]
    public void ClearResolvedUrl()
    {
        EditResolvedWorkbookUrl = string.Empty;
        EditWorkbookDisplayName = string.Empty;
        _state.ShowStatus("Cleared cached direct workbook URL. Next sync will resolve the saved SharePoint link again.");
    }

    [RelayCommand]
    public void OpenCacheDiff() => _state.RequestNavigateToCache();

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
        SharePointLinkUrl = EditSharePointLinkUrl.Trim(),
        ResolvedWorkbookUrl = EditResolvedWorkbookUrl.Trim(),
        WorkbookDisplayName = EditWorkbookDisplayName.Trim(),
        RunExcelMinimized = EditRunExcelMinimized,
        KeepExcelSessionOpen = EditKeepExcelSessionOpen,
        WorksheetName = string.IsNullOrWhiteSpace(EditWorksheetName) ? "SCADA" : EditWorksheetName.Trim(),
        DropdownWorksheetName = string.IsNullOrWhiteSpace(EditDropdownWorksheetName) ? "DropDown" : EditDropdownWorksheetName.Trim(),
        HeaderRow = Math.Max(1, double.IsNaN(EditHeaderRow) ? 2 : (int)EditHeaderRow),
        MaxColumn = "M",
        SqlServer = EditSqlServer.Trim(),
        SqlDatabase = EditSqlDatabase.Trim(),
        SqlAuthMode = EditSqlAuthMode,
        SqlUsername = EditSqlUsername.Trim(),
        SqlPassword = EditSqlPassword,
        SqlTrustServerCertificate = EditSqlTrustCert,
        LastSyncedUtc = SelectedProfile?.LastSyncedUtc
    };
}
