namespace Pims.Core.Models;

public enum RemoteProviderType
{
    LocalExcel = 0,
    SharePointExcel = 1,
    SqlServer = 2
}

public enum SqlAuthMode
{
    EntraInteractive = 0,
    WindowsIntegrated = 1,
    SqlCredentials = 2
}

public sealed class ConnectionProfile
{
    public int Id { get; set; }
    public string Name { get; set; } = "Default Connection";
    public RemoteProviderType ProviderType { get; set; } = RemoteProviderType.LocalExcel;
    public bool IsActive { get; set; }

    // Local / OneDrive-synced Excel settings
    public string LocalFilePath { get; set; } = string.Empty;

    // SharePoint via Desktop Excel settings (zero Entra ID App Registration required)
    public string SharePointLinkUrl { get; set; } = string.Empty;
    public string ResolvedWorkbookUrl { get; set; } = string.Empty;
    public string WorkbookDisplayName { get; set; } = string.Empty;
    public bool RunExcelMinimized { get; set; } = true;
    public bool KeepExcelSessionOpen { get; set; } = true;

    // Excel workbook schema settings
    public string WorksheetName { get; set; } = "SCADA";
    public string DropdownWorksheetName { get; set; } = "DropDown";
    public int HeaderRow { get; set; } = 2;
    public string MaxColumn { get; set; } = "M";

    // Local or Cloud SQL settings
    public string SqlServer { get; set; } = string.Empty;
    public string SqlDatabase { get; set; } = "PimsNcr";
    public SqlAuthMode SqlAuthMode { get; set; } = SqlAuthMode.EntraInteractive;
    public string SqlUsername { get; set; } = string.Empty;
    public string SqlPassword { get; set; } = string.Empty;
    public bool SqlTrustServerCertificate { get; set; } = false;

    public DateTime? LastSyncedUtc { get; set; }
}

/// <summary>
/// Legacy SQLite singleton row. Runtime preferences now live in
/// %LocalAppData%\Pims\appsettings.json; this entity remains for one-time migration.
/// </summary>
public sealed class UserPreferences
{
    public int Id { get; set; } = 1;
    public string UserInitials { get; set; } = "KM";
    public string DisplayName { get; set; } = string.Empty;
    public string DateFormat { get; set; } = "dd/MM/yyyy";
    public string StartupPage { get; set; } = "Register";
    public string Theme { get; set; } = "Default";
    public bool StrictDropdownEnforcement { get; set; } = true;
    public bool AutoFillCompletedDateOnWitnessed { get; set; } = true;
    public string ItemNoPrefix { get; set; } = "SFAT-NCR-";
}
