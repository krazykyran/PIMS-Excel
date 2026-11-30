using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using WinRT.Interop;

namespace Pims.App.Services;

/// <summary>
/// Loads/saves <see cref="AppSettings"/> as camelCase JSON in LocalAppData.
/// One-time migration from SQLite UserPreferences and legacy window-placement.json.
/// </summary>
public sealed class AppSettingsStore
{
    private const int SwShownormal = 1;
    private const int SwShowminimized = 2;
    private const int SwShowmaximized = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsPath;
    private readonly string _legacyWindowPath;
    private readonly string _appDataDirectory;

    public AppSettingsStore()
    {
        _appDataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pims");
        _settingsPath = Path.Combine(_appDataDirectory, "appsettings.json");
        _legacyWindowPath = Path.Combine(_appDataDirectory, "window-placement.json");
    }

    public AppSettings Current { get; private set; } = new();

    public string SettingsFilePath => _settingsPath;

    /// <summary>
    /// True when operator setup has not been completed (<see cref="AppSettings.SetupCompleted"/> is false).
    /// Pre-1.0.5 JSON without the property deserializes as false, so upgraded "KM" defaults are prompted.
    /// </summary>
    public bool NeedsWelcomeSetup => !Current.SetupCompleted;

    public async Task LoadAsync(ILocalCacheRepository cache, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_appDataDirectory);

        if (File.Exists(_settingsPath))
        {
            Current = await ReadFileAsync(_settingsPath, ct) ?? new AppSettings();
            Current.Window ??= new WindowPlacementSettings();
            PrepareIdentityForWelcomePrompt();
            // Persist setupCompleted:false on upgrade so the flag is visible in appsettings.json.
            if (!Current.SetupCompleted)
            {
                await SaveAsync(ct);
            }

            return;
        }

        // First run / migration: start from defaults, pull SQLite prefs + legacy window file.
        Current = new AppSettings();

        try
        {
            var sqlPrefs = await cache.GetUserPreferencesAsync(ct);
            ApplyPreferences(Current, sqlPrefs);
        }
        catch
        {
            // Keep defaults if SQLite prefs unavailable.
        }

        Current.SetupCompleted = false;
        PrepareIdentityForWelcomePrompt();

        if (File.Exists(_legacyWindowPath))
        {
            try
            {
                var legacy = await ReadFileAsync<WindowPlacementSettings>(_legacyWindowPath, ct);
                if (legacy is not null)
                {
                    Current.Window = legacy;
                }
            }
            catch
            {
                // Ignore corrupt legacy placement.
            }
        }

        await SaveAsync(ct);

        try
        {
            if (File.Exists(_legacyWindowPath))
            {
                File.Delete(_legacyWindowPath);
            }
        }
        catch
        {
            // Non-fatal if legacy file cannot be removed.
        }
    }

    public async Task SaveAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(_appDataDirectory);
        Current.Window ??= new WindowPlacementSettings();
        var json = JsonSerializer.Serialize(Current, JsonOptions);
        await File.WriteAllTextAsync(_settingsPath, json, ct);
    }

    public async Task SavePreferencesAsync(
        string userInitials,
        string displayName,
        string dateFormat,
        string itemNoPrefix,
        string startupPage,
        string theme,
        bool strictDropdownEnforcement,
        bool autoFillCompletedDateOnWitnessed,
        CancellationToken ct = default)
    {
        Current.UserInitials = string.IsNullOrWhiteSpace(userInitials)
            ? string.Empty
            : userInitials.Trim().ToUpperInvariant();
        Current.DisplayName = displayName.Trim();
        Current.DateFormat = string.IsNullOrWhiteSpace(dateFormat) ? "dd/MM/yyyy" : dateFormat.Trim();
        Current.ItemNoPrefix = string.IsNullOrWhiteSpace(itemNoPrefix) ? "SFAT-NCR-" : itemNoPrefix.Trim();
        Current.StartupPage = startupPage;
        Current.Theme = theme;
        Current.StrictDropdownEnforcement = strictDropdownEnforcement;
        Current.AutoFillCompletedDateOnWitnessed = autoFillCompletedDateOnWitnessed;
        // Saving identity from Settings counts as completing operator setup when initials are set.
        if (!string.IsNullOrWhiteSpace(Current.UserInitials))
        {
            Current.SetupCompleted = true;
        }

        await SaveAsync(ct);
    }

    public async Task CompleteOperatorSetupAsync(string userInitials, string displayName, CancellationToken ct = default)
    {
        Current.UserInitials = userInitials.Trim().ToUpperInvariant();
        Current.DisplayName = displayName.Trim();
        Current.SetupCompleted = true;
        await SaveAsync(ct);
    }

    public async Task ResetOperatorSetupAsync(CancellationToken ct = default)
    {
        Current.SetupCompleted = false;
        Current.UserInitials = string.Empty;
        Current.DisplayName = string.Empty;
        await SaveAsync(ct);
    }

    /// <summary>
    /// Clears legacy placeholder initials so the welcome dialog does not look "already set".
    /// </summary>
    private void PrepareIdentityForWelcomePrompt()
    {
        if (Current.SetupCompleted)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Current.DisplayName) &&
            string.Equals(Current.UserInitials, "KM", StringComparison.OrdinalIgnoreCase))
        {
            Current.UserInitials = string.Empty;
        }
    }

    public void RestoreWindow(Window window)
    {
        try
        {
            var state = Current.Window;
            if (state is null || !state.HasValidSize)
            {
                return;
            }

            if (!IsMostlyOnScreen(state.Left, state.Top, state.Width, state.Height))
            {
                return;
            }

            var hwnd = WindowNative.GetWindowHandle(window);
            var showCmd = state.ShowCmd == SwShowmaximized ? SwShowmaximized : SwShownormal;
            var placement = new WindowPlacement
            {
                Length = Marshal.SizeOf<WindowPlacement>(),
                Flags = 0,
                ShowCmd = showCmd,
                MinPosition = new Point { X = -1, Y = -1 },
                MaxPosition = new Point { X = -1, Y = -1 },
                NormalPosition = new Rect
                {
                    Left = state.Left,
                    Top = state.Top,
                    Right = state.Left + state.Width,
                    Bottom = state.Top + state.Height
                }
            };

            SetWindowPlacement(hwnd, ref placement);
        }
        catch
        {
            // Never block startup on placement restore.
        }
    }

    public void SaveWindow(Window window)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            var placement = new WindowPlacement
            {
                Length = Marshal.SizeOf<WindowPlacement>()
            };

            if (!GetWindowPlacement(hwnd, ref placement))
            {
                return;
            }

            var normal = placement.NormalPosition;
            var width = normal.Right - normal.Left;
            var height = normal.Bottom - normal.Top;
            if (width < 400 || height < 300)
            {
                return;
            }

            var showCmd = placement.ShowCmd == SwShowminimized
                ? SwShownormal
                : placement.ShowCmd;

            Current.Window = new WindowPlacementSettings
            {
                Left = normal.Left,
                Top = normal.Top,
                Width = width,
                Height = height,
                ShowCmd = showCmd
            };

            // Sync write on exit — avoid fire-and-forget async during Closed.
            Directory.CreateDirectory(_appDataDirectory);
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch
        {
            // Ignore save failures on exit.
        }
    }

    private static void ApplyPreferences(AppSettings target, UserPreferences source)
    {
        target.UserInitials = source.UserInitials;
        target.DisplayName = source.DisplayName;
        target.DateFormat = source.DateFormat;
        target.StartupPage = source.StartupPage;
        target.Theme = source.Theme;
        target.StrictDropdownEnforcement = source.StrictDropdownEnforcement;
        target.AutoFillCompletedDateOnWitnessed = source.AutoFillCompletedDateOnWitnessed;
        target.ItemNoPrefix = source.ItemNoPrefix;
    }

    private static async Task<AppSettings?> ReadFileAsync(string path, CancellationToken ct)
    {
        var json = await File.ReadAllTextAsync(path, ct);
        return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
    }

    private static async Task<T?> ReadFileAsync<T>(string path, CancellationToken ct)
    {
        var json = await File.ReadAllTextAsync(path, ct);
        return JsonSerializer.Deserialize<T>(json, JsonOptions);
    }

    private static bool IsMostlyOnScreen(int left, int top, int width, int height)
    {
        var windowRect = new Rect
        {
            Left = left,
            Top = top,
            Right = left + width,
            Bottom = top + height
        };

        var virtualLeft = GetSystemMetrics(SmXvirtualscreen);
        var virtualTop = GetSystemMetrics(SmYvirtualscreen);
        var virtualWidth = GetSystemMetrics(SmCxvirtualscreen);
        var virtualHeight = GetSystemMetrics(SmCyvirtualscreen);
        if (virtualWidth <= 0 || virtualHeight <= 0)
        {
            return true;
        }

        var desktop = new Rect
        {
            Left = virtualLeft,
            Top = virtualTop,
            Right = virtualLeft + virtualWidth,
            Bottom = virtualTop + virtualHeight
        };

        var intersectLeft = Math.Max(windowRect.Left, desktop.Left);
        var intersectTop = Math.Max(windowRect.Top, desktop.Top);
        var intersectRight = Math.Min(windowRect.Right, desktop.Right);
        var intersectBottom = Math.Min(windowRect.Bottom, desktop.Bottom);
        var intersectWidth = Math.Max(0, intersectRight - intersectLeft);
        var intersectHeight = Math.Max(0, intersectBottom - intersectTop);
        var intersectArea = (long)intersectWidth * intersectHeight;
        var windowArea = (long)width * height;
        return windowArea > 0 && intersectArea * 2 >= windowArea;
    }

    private const int SmXvirtualscreen = 76;
    private const int SmYvirtualscreen = 77;
    private const int SmCxvirtualscreen = 78;
    private const int SmCyvirtualscreen = 79;

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(IntPtr hWnd, ref WindowPlacement lpwndpl);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPlacement(IntPtr hWnd, ref WindowPlacement lpwndpl);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length;
        public int Flags;
        public int ShowCmd;
        public Point MinPosition;
        public Point MaxPosition;
        public Rect NormalPosition;
    }
}
