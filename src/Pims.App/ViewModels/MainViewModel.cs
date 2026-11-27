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

    public AppStateService State { get; }

    public event Func<IReadOnlyList<SyncConflict>, Task<IReadOnlyDictionary<string, ConflictResolutionChoice>?>>? ConflictsDetected;

    public MainViewModel(
        ISyncService syncService,
        ILocalCacheRepository cache,
        AppStateService state)
    {
        _syncService = syncService;
        _cache = cache;
        State = state;
    }

    [RelayCommand]
    public async Task SyncNowAsync()
    {
        var profile = await _cache.GetActiveConnectionProfileAsync();
        if (profile is null)
        {
            State.ShowStatus("Configure a connection profile on the Connections & Sync page first.", isError: true);
            return;
        }

        State.IsBusy = true;
        try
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
                    }
                }
            }

            await State.RefreshHeaderStateAsync();
            State.NotifyDataChanged();
            State.ShowStatus(result.Message, isError: !result.Succeeded);
        }
        finally
        {
            State.IsBusy = false;
        }
    }
}
