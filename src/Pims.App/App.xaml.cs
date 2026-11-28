using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Pims.App.Services;
using Pims.App.ViewModels;
using Pims.Core.Interfaces;
using Pims.Data;
using WinRT.Interop;

namespace Pims.App;

public partial class App : Application
{
    private Window? _window;
    private SingleInstanceGuard? _singleInstance;

    public static IServiceProvider Services { get; private set; } = null!;
    public static MainWindow MainWindowInstance { get; private set; } = null!;
    public static string LocalCacheDbPath { get; private set; } = string.Empty;

    public App()
    {
        if (!SingleInstanceGuard.TryAcquire(out _singleInstance))
        {
            // Another PIMS is already running; it was signaled to activate.
            Environment.Exit(0);
            return;
        }

        InitializeComponent();
        ConfigureServices();
    }

    private static void ConfigureServices()
    {
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pims");
        Directory.CreateDirectory(appData);
        LocalCacheDbPath = Path.Combine(appData, "pims_cache.db");

        var services = new ServiceCollection();
        services.AddPimsData(LocalCacheDbPath);

        services.AddSingleton<AppSettingsStore>();
        services.AddSingleton<AppStateService>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<RegisterViewModel>();
        services.AddTransient<CacheViewModel>();
        services.AddTransient<ConnectionsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<AboutViewModel>();

        Services = services.BuildServiceProvider();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var cache = Services.GetRequiredService<ILocalCacheRepository>();
        await cache.InitializeAsync();

        var appSettings = Services.GetRequiredService<AppSettingsStore>();
        await appSettings.LoadAsync(cache);

        var state = Services.GetRequiredService<AppStateService>();
        await state.RefreshHeaderStateAsync();

        var mainWindow = new MainWindow(
            Services.GetRequiredService<MainViewModel>(),
            state,
            appSettings,
            Services.GetService<IExcelSessionManager>());
        MainWindowInstance = mainWindow;
        _window = mainWindow;

        _singleInstance?.SetActivateHandler(() =>
        {
            mainWindow.DispatcherQueue.TryEnqueue(() =>
            {
                var hwnd = WindowNative.GetWindowHandle(mainWindow);
                NativeWindowActivation.BringToForeground(hwnd);
                mainWindow.Activate();
            });
        });

        mainWindow.Closed += (_, _) => _singleInstance?.Dispose();
        _window.Activate();
    }
}
