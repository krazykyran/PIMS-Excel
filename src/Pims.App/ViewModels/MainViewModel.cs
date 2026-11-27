using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pims.App.Services;
using Pims.Core.Interfaces;
using Pims.Core.Models;

namespace Pims.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ISyncService _syncService;
    private readonly ILocalCacheRepository _cache;
    private readonly IRemoteDataProviderFactory _providerFactory;

    public AppStateService State { get; }

    public event Func<IReadOnlyList<SyncConflict>, Task<IReadOnlyDictionary<string, ConflictResolutionChoice>?>>? ConflictsDetected;

    public MainViewModel(
        ISyncService syncService,
        ILocalCacheRepository cache,
        IRemoteDataProviderFactory providerFactory,
        AppStateService state)
    {
        _syncService = syncService;
        _cache = cache;
        _providerFactory = providerFactory;
        State = state;
    }

    [RelayCommand]
    public async Task SyncNowAsync()
    {
        var profile = await _cache.GetActiveConnectionProfileAsync();
        if (profile is null)
        {
            State.ShowStatus("Configure and activate a connection profile on the Connections page first.", isError: true);
            return;
        }

        State.IsBusy = true;
        try
        {
            // Disconnected → Connect (open / attach / verify remote). Connected → Sync (push + pull).
            if (!State.IsRemoteConnected)
            {
                await ConnectAsync(profile);
            }
            else
            {
                await SyncConnectedAsync(profile);
            }
        }
        finally
        {
            State.IsBusy = false;
        }
    }

    private async Task ConnectAsync(ConnectionProfile profile)
    {
        // Re-enable Excel use after Disconnect (attach to open workbook or launch).
        if (profile.ProviderType == RemoteProviderType.SharePointExcel)
        {
            State.ClearExcelUserDetached();
        }

        var provider = _providerFactory.GetProvider(profile.ProviderType);
        var test = await provider.TestConnectionAsync(profile);
        if (!test.Succeeded)
        {
            await State.RefreshHeaderStateAsync();
            State.ShowStatus(test.Message, isError: true);
            return;
        }

        // Establish / refresh local cache from the remote source after a successful connect
        var pull = await _syncService.PullAsync(profile);
        await State.RefreshHeaderStateAsync();
        State.NotifyDataChanged();

        if (pull.Succeeded)
        {
            State.ShowStatus($"Connected to '{profile.Name}'. {pull.Message}");
        }
        else
        {
            State.ShowStatus($"Connected, but pull failed: {pull.Message}", isError: true);
        }
    }

    private async Task SyncConnectedAsync(ConnectionProfile profile)
    {
        var result = await _syncService.SyncAsync(profile);

        if (!result.Succeeded && result.Conflicts.Count > 0 && ConflictsDetected is not null)
        {
            var choices = await ConflictsDetected.Invoke(result.Conflicts);
            if (choices is not null && choices.Count > 0)
            {
                result = await _syncService.ResolveConflictsAsync(profile, choices, result.Conflicts);
                if (result.Succeeded)
                {
                    result = await _syncService.PullAsync(profile);
                    State.SetConflictCount(0);
                }
            }
            else
            {
                State.SetConflictCount(result.Conflicts.Count);
            }
        }
        else
        {
            State.SetConflictCount(result.Conflicts.Count);
        }

        await State.RefreshHeaderStateAsync();
        State.NotifyDataChanged();
        State.ShowStatus(result.Message, isError: !result.Succeeded);
    }

    [RelayCommand]
    private void OpenPendingInCache() => State.RequestNavigateToCache();
}
