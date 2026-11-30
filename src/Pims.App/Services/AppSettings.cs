using System.Text.Json.Serialization;

namespace Pims.App.Services;

/// <summary>
/// Local application settings persisted to %LocalAppData%\Pims\appsettings.json.
/// Preference fields formerly lived in SQLite UserPreferences; window placement
/// formerly lived in window-placement.json.
/// </summary>
public sealed class AppSettings
{
    public string UserInitials { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string DateFormat { get; set; } = "dd/MM/yyyy";
    public string StartupPage { get; set; } = "Register";
    public string Theme { get; set; } = "Default";
    public bool StrictDropdownEnforcement { get; set; } = true;
    public bool AutoFillCompletedDateOnWitnessed { get; set; } = true;
    /// <summary>When true, Dashboard burn-down shows the indicative ETA forecast (default on).</summary>
    public bool ShowBurnDownForecast { get; set; } = true;
    public string ItemNoPrefix { get; set; } = "SFAT-NCR-";
    /// <summary>
    /// When false, the welcome operator-setup dialog is shown (including upgrades whose
    /// JSON never had this flag — they deserialize as false and can replace default "KM").
    /// </summary>
    public bool SetupCompleted { get; set; }
    public WindowPlacementSettings Window { get; set; } = new();
}

public sealed class WindowPlacementSettings
{
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Win32 showCmd: 1 = normal, 3 = maximized.</summary>
    public int ShowCmd { get; set; } = 1;

    [JsonIgnore]
    public bool HasValidSize => Width >= 400 && Height >= 300;
}
