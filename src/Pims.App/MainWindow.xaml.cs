using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pims.App.Services;
using Pims.App.ViewModels;
using Pims.App.Views;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Windows.UI;

namespace Pims.App;

public sealed partial class MainWindow : Window
{
    private static readonly SolidColorBrush StatusErrorBrush = new(Color.FromArgb(255, 196, 43, 28));

    public MainViewModel ViewModel { get; }
    private readonly AppStateService _state;
    private readonly AppSettingsStore _appSettings;
    private readonly IExcelSessionManager? _excelSessions;

    public Visibility VisibleIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public Brush StatusMessageBrush(bool isError) => isError
        ? StatusErrorBrush
        : (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

    public MainWindow(
        MainViewModel viewModel,
        AppStateService state,
        AppSettingsStore appSettings,
        IExcelSessionManager? excelSessions = null)
    {
        ViewModel = viewModel;
        _state = state;
        _appSettings = appSettings;
        _excelSessions = excelSessions;

        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        // Match Excel/Office: caption buttons fill the tall title bar.
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        _appSettings.RestoreWindow(this);

        _state.NavigateToRegisterRequested += State_NavigateToRegisterRequested;
        _state.NavigateToCacheRequested += State_NavigateToCacheRequested;
        _state.ThemeChangeRequested += State_ThemeChangeRequested;
        ViewModel.ConflictsDetected += HandleConflictsAsync;
        Closed += MainWindow_Closed;
        RootGrid.Loaded += MainWindow_RootGridLoaded;

        ApplyTheme(_state.Preferences.Theme);
        NavigateToTag(_state.Preferences.StartupPage);
    }

    private async void MainWindow_RootGridLoaded(object sender, RoutedEventArgs e)
    {
        RootGrid.Loaded -= MainWindow_RootGridLoaded;
        if (!_appSettings.NeedsWelcomeSetup)
        {
            return;
        }

        await ShowWelcomeSetupAsync();
    }

    /// <summary>
    /// Shows the operator welcome dialog when setup is incomplete (or after a Settings reset).
    /// Skip leaves <c>setupCompleted</c> false so the prompt returns next launch.
    /// </summary>
    public async Task ShowWelcomeSetupAsync()
    {
        try
        {
            var dialog = new WelcomeSetupDialog(
                _appSettings.Current.DisplayName,
                _appSettings.Current.UserInitials)
            {
                XamlRoot = RootGrid.XamlRoot
            };

            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                _state.ShowStatus("Operator setup postponed — you will be prompted again next launch.");
                return;
            }

            await _appSettings.CompleteOperatorSetupAsync(dialog.UserInitials, dialog.DisplayName);
            await _state.RefreshHeaderStateAsync();
            _state.ShowStatus($"Welcome{FormatWelcomeName(dialog.DisplayName)} — initials set to {dialog.UserInitials}.");
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Welcome setup could not be shown: {ex.Message}", isError: true);
        }
    }

    private static string FormatWelcomeName(string displayName) =>
        string.IsNullOrWhiteSpace(displayName) ? string.Empty : $", {displayName.Trim()}";

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _appSettings.SaveWindow(this);

        try
        {
            // Never block forever on Excel COM Quit/Save during app exit (SharePoint AutoSave can hang).
            _excelSessions?.ShutdownBestEffort(TimeSpan.FromSeconds(4));
        }
        catch
        {
            // Ignore shutdown cleanup errors
        }
    }

    private void State_NavigateToRegisterRequested(object? sender, NcrFilterCriteria filter)
    {
        NavigateToTag("Register", filter);
    }

    private void State_NavigateToCacheRequested(object? sender, EventArgs e)
    {
        NavigateToTag("Cache");
    }

    private void State_ThemeChangeRequested(object? sender, string theme)
    {
        ApplyTheme(theme);
    }

    private void ApplyTheme(string? theme)
    {
        RootGrid.RequestedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            NavigateFrame(tag, parameter: null);
        }
    }

    public void NavigateToTag(string tag, object? parameter = null)
    {
        var allItems = NavView.MenuItems.OfType<NavigationViewItem>()
            .Concat(NavView.FooterMenuItems.OfType<NavigationViewItem>());

        var match = allItems.FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            ?? NavView.MenuItems.OfType<NavigationViewItem>().FirstOrDefault();

        if (match is not null)
        {
            NavView.SelectedItem = match;
            NavigateFrame((string)match.Tag, parameter);
        }
    }

    private void NavigateFrame(string tag, object? parameter)
    {
        var targetType = tag switch
        {
            "Dashboard" => typeof(DashboardPage),
            "Register" => typeof(RegisterPage),
            "Cache" => typeof(CachePage),
            "Connections" => typeof(ConnectionsPage),
            "About" => typeof(AboutPage),
            "Settings" => typeof(SettingsPage),
            _ => typeof(RegisterPage)
        };

        if (ContentFrame.CurrentSourcePageType != targetType || parameter is not null)
        {
            ContentFrame.Navigate(targetType, parameter);
        }
    }

    private async Task<IReadOnlyDictionary<string, ConflictResolutionChoice>?> HandleConflictsAsync(
        IReadOnlyList<SyncConflict> conflicts)
    {
        var dialog = new ConflictResolutionDialog(conflicts)
        {
            XamlRoot = RootGrid.XamlRoot
        };

        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary ? dialog.Resolutions : null;
    }
}
