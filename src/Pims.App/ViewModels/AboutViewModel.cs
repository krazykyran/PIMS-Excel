using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pims.App.Services;
using Pims.Core.Interfaces;

namespace Pims.App.ViewModels;

public sealed class SchemaColumnInfo
{
    public required string Name { get; init; }
    public required string Description { get; init; }
}

public sealed class SchemaTableInfo
{
    public required string Name { get; init; }
    public required string Purpose { get; init; }
    public required string KeysAndIndexes { get; init; }
    public required IReadOnlyList<SchemaColumnInfo> Columns { get; init; }
    public string RelationshipNotes { get; init; } = string.Empty;
}

public sealed class ExcelColumnInfo
{
    public required string Column { get; init; }
    public required string Title { get; init; }
    public required string Notes { get; init; }
}

public sealed partial class AboutViewModel : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly AppStateService _state;

    public AboutViewModel(ILocalCacheRepository cache, AppStateService state)
    {
        _cache = cache;
        _state = state;
        SchemaTables = BuildSchemaCatalogue();
        ScadaColumns = BuildScadaColumnCatalogue();
        DropDownColumns = BuildDropDownColumnCatalogue();
        ExcelWorkbookRules = BuildExcelWorkbookRules();
        LoadProductIdentity();
        CachePath = App.LocalCacheDbPath;
    }

    public IReadOnlyList<SchemaTableInfo> SchemaTables { get; }
    public IReadOnlyList<ExcelColumnInfo> ScadaColumns { get; }
    public IReadOnlyList<ExcelColumnInfo> DropDownColumns { get; }
    public IReadOnlyList<string> ExcelWorkbookRules { get; }

    public ObservableCollection<string> RelationshipNotes { get; } =
    [
        "Most links are logical, not SQL foreign keys — e.g. PendingSyncChanges.ItemNo ↔ NcrItems.ItemNo; StarredNcrItems.ItemNo ↔ NcrItems.ItemNo; FTS rowid ↔ NcrItems.Id.",
        "LookupOptions, SignatoryPresets, and WizardTemplates assist editing; they do not cascade-delete NCR rows.",
        "Exactly one ConnectionProfiles row should be IsActive for Connect / Sync / Cache compare.",
        "NcrItems dates are stored as yyyy-MM-dd strings via EF Core value converters."
    ];

    [ObservableProperty] private string _productName = "PIMS";
    [ObservableProperty] private string _versionText = string.Empty;
    [ObservableProperty] private string _authorText = string.Empty;
    [ObservableProperty] private string _companyText = string.Empty;
    [ObservableProperty] private string _contributorsText = string.Empty;
    [ObservableProperty] private string _cachePath = string.Empty;
    [ObservableProperty] private string _cacheSizeText = "—";
    [ObservableProperty] private string _cacheStatsText = "—";

    public async Task LoadAsync()
    {
        await _state.RefreshHeaderStateAsync();

        var items = await _cache.GetAllItemsAsync();
        var pending = await _cache.GetPendingChangesAsync();
        var lookups = await _cache.GetLookupOptionsAsync();
        var profiles = await _cache.GetConnectionProfilesAsync();

        CacheStatsText =
            $"{items.Count} NCR items · {pending.Count} pending · {lookups.Count} lookup options · {profiles.Count} connection profiles";

        try
        {
            if (File.Exists(CachePath))
            {
                var bytes = new FileInfo(CachePath).Length;
                CacheSizeText = bytes < 1024 * 1024
                    ? $"{bytes / 1024.0:0.#} KB"
                    : $"{bytes / (1024.0 * 1024.0):0.##} MB";
            }
            else
            {
                CacheSizeText = "File not found yet";
            }
        }
        catch
        {
            CacheSizeText = "Unavailable";
        }
    }

    [RelayCommand]
    private void OpenCacheFolder()
    {
        try
        {
            var folder = Path.GetDirectoryName(CachePath);
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                _state.ShowStatus("Cache folder was not found.", isError: true);
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _state.ShowStatus($"Could not open cache folder: {ex.Message}", isError: true);
        }
    }

    private void LoadProductIdentity()
    {
        var asm = Assembly.GetExecutingAssembly();

        ProductName = asm.GetCustomAttribute<AssemblyProductAttribute>()?.Product
            ?? asm.GetCustomAttribute<AssemblyTitleAttribute>()?.Title
            ?? "PIMS";

        VersionText = ResolveVersion(asm);

        AuthorText = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key is "Author" or "Authors")
                ?.Value
            ?? string.Empty;

        CompanyText = asm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company
            ?? string.Empty;

        var contributors = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "Contributors")
                ?.Value
            ?? string.Empty;
        ContributorsText = FormatContributors(contributors);
    }

    private static string FormatContributors(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var names = raw
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(n => n.Length > 0);
        return string.Join(", ", names);
    }

    private static string ResolveVersion(Assembly asm)
    {
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }

        return asm.GetName().Version?.ToString() ?? "dev";
    }

    private static IReadOnlyList<string> BuildExcelWorkbookRules() =>
    [
        "PIMS maps SCADA data by fixed column letters A–M (positions 1–13), not by reading header titles. Inserting, deleting, or reordering columns inside A–M will mis-map fields and can corrupt sync.",
        "Renaming header titles alone usually does not break Connect/Sync today (headers are not validated by name), but keep the standard titles so operators and audits stay aligned with this contract.",
        "Do not move NCR fields past column M. Content in column N and beyond is ignored for register sync.",
        "Default sheets are SCADA (register) and DropDown (choice lists). Names are configurable per connection profile — if you rename a sheet in Excel, update Connections to match.",
        "Default header row is 2 (data starts on row 3). Changing that in Excel without updating the connection profile Header Row setting will skip or mis-read rows.",
        "Blank spacer rows (no Item No, Details, or Section) are skipped. Item numbers should stay unique (typically SFAT-NCR-xxx).",
        "DropDown choice lists are also position-based (columns B–F). Keep those columns in place or PIMS will load the wrong lists into Category / Type / Priority / orgs / Witnessed Status."
    ];

    private static IReadOnlyList<ExcelColumnInfo> BuildScadaColumnCatalogue() =>
    [
        new() { Column = "A", Title = "Item No.", Notes = "Unique id (e.g. SFAT-NCR-100). Primary key for sync match." },
        new() { Column = "B", Title = "Date", Notes = "Date raised (dd/MM/yyyy preferred)." },
        new() { Column = "C", Title = "Category", Notes = "From DropDown (e.g. PLC / SCADA, FS, PEFD, Other)." },
        new() { Column = "D", Title = "Type", Notes = "From DropDown (NC, CR, Note, SAT)." },
        new() { Column = "E", Title = "Responsible", Notes = "From DropDown org list." },
        new() { Column = "F", Title = "Priority", Notes = "From DropDown (High, Medium, Low, TBD)." },
        new() { Column = "G", Title = "Section", Notes = "Plant section text (free / known values)." },
        new() { Column = "H", Title = "NC / CR Details", Notes = "Issue narrative." },
        new() { Column = "I", Title = "Changes Made", Notes = "Change / witness log." },
        new() { Column = "J", Title = "To be Actioned By", Notes = "From DropDown org list (same source as Responsible)." },
        new() { Column = "K", Title = "Witnessed Status", Notes = "From DropDown (Not Ready, Ready, Witnessed, …)." },
        new() { Column = "L", Title = "Completed Date", Notes = "Completion date (dd/MM/yyyy preferred)." },
        new() { Column = "M", Title = "Signed", Notes = "Newline-delimited signatory initials." }
    ];

    private static IReadOnlyList<ExcelColumnInfo> BuildDropDownColumnCatalogue() =>
    [
        new() { Column = "B", Title = "Type", Notes = "Feeds Type (SCADA Col D)." },
        new() { Column = "C", Title = "Priority", Notes = "Feeds Priority (SCADA Col F)." },
        new() { Column = "D", Title = "Category", Notes = "Feeds Category (SCADA Col C)." },
        new() { Column = "E", Title = "Responsible / Action By", Notes = "Same list feeds Responsible (Col E) and To be Actioned By (Col J)." },
        new() { Column = "F", Title = "Witnessed Status", Notes = "Feeds Witnessed Status (SCADA Col K)." }
    ];

    private static IReadOnlyList<SchemaTableInfo> BuildSchemaCatalogue() =>
    [
        new SchemaTableInfo
        {
            Name = "NcrItems",
            Purpose = "Cached SCADA A–M NCR rows plus local sync metadata. This is the working store for the Register and Dashboard.",
            KeysAndIndexes = "PK Id · UK ItemNo · indexes on WitnessedStatus, ToBeActionedBy, Priority, Section, IsDirty",
            RelationshipNotes = "Logical hub for pending outbox (ItemNo) and FTS (Id).",
            Columns =
            [
                new() { Name = "Id", Description = "Primary key (also FTS content_rowid)" },
                new() { Name = "ItemNo", Description = "Col A — unique SFAT-NCR-xxx id" },
                new() { Name = "Date / CompletedDate", Description = "Cols B / L — stored as yyyy-MM-dd text" },
                new() { Name = "Category, Type, Responsible, Priority, Section", Description = "Cols C–G constrained / autocomplete fields" },
                new() { Name = "Details / ChangesMade", Description = "Cols H / I — multi-line narratives" },
                new() { Name = "ToBeActionedBy / WitnessedStatus / Signed", Description = "Cols J / K / M" },
                new() { Name = "ExcelRowNumber, RemoteRowHash", Description = "Remote identity & conflict detection" },
                new() { Name = "IsDirty / IsNew / LastSyncedUtc / LastModifiedUtc", Description = "Local sync flags and timestamps" }
            ]
        },
        new SchemaTableInfo
        {
            Name = "NcrItemsFts",
            Purpose = "FTS5 virtual table for full-text search across item numbers, sections, details, change logs, and signed initials.",
            KeysAndIndexes = "Virtual FTS5 · content='NcrItems' · content_rowid='Id' · tokenize=unicode61",
            RelationshipNotes = "Kept in sync by triggers NcrItems_ai, NcrItems_ad, NcrItems_au.",
            Columns =
            [
                new() { Name = "rowid", Description = "Maps to NcrItems.Id" },
                new() { Name = "ItemNo, Section, Details, ChangesMade, Signed", Description = "Indexed text columns" }
            ]
        },
        new SchemaTableInfo
        {
            Name = "StarredNcrItems",
            Purpose = "Local-only star markers for personal working sets. Never synced to Excel / SharePoint / SQL.",
            KeysAndIndexes = "PK ItemNo",
            RelationshipNotes = "Logical link to NcrItems via ItemNo (not an FK).",
            Columns =
            [
                new() { Name = "ItemNo", Description = "Starred NCR item key" },
                new() { Name = "StarredUtc", Description = "When the star was set" }
            ]
        },
        new SchemaTableInfo
        {
            Name = "PendingSyncChanges",
            Purpose = "Outbox summary of dirty or newly created items waiting to push to the active remote.",
            KeysAndIndexes = "PK Id · UK ItemNo",
            RelationshipNotes = "Logical link to NcrItems via ItemNo (not an FK).",
            Columns =
            [
                new() { Name = "Id", Description = "Primary key" },
                new() { Name = "ItemNo", Description = "NCR item key" },
                new() { Name = "ChangeType", Description = "Added or Modified" },
                new() { Name = "ChangedUtc", Description = "When the local change was recorded" },
                new() { Name = "Summary", Description = "Short human-readable change blurb" }
            ]
        },
        new SchemaTableInfo
        {
            Name = "LookupOptions",
            Purpose = "Dropdown / section / signatory choice lists (DropDown sheet + Settings overrides).",
            KeysAndIndexes = "PK Id · UK (Field, Value)",
            RelationshipNotes = "Constrains Register editors; Field enum includes Category, Type, Priority, WitnessedStatus, Signatory, etc.",
            Columns =
            [
                new() { Name = "Id", Description = "Primary key" },
                new() { Name = "Field", Description = "LookupField enum" },
                new() { Name = "Value", Description = "Displayed choice text" },
                new() { Name = "DisplayOrder", Description = "Sort order in UI" },
                new() { Name = "IsFromRemote / IsEnabled", Description = "Source flag and enable toggle" }
            ]
        },
        new SchemaTableInfo
        {
            Name = "SignatoryPresets",
            Purpose = "Named witness-group initial sets applied to Col M (Signed).",
            KeysAndIndexes = "PK Id · UK Name",
            Columns =
            [
                new() { Name = "Id", Description = "Primary key" },
                new() { Name = "Name", Description = "Preset label" },
                new() { Name = "Initials", Description = "Comma- or newline-delimited initials" },
                new() { Name = "DisplayOrder", Description = "Chip order" }
            ]
        },
        new SchemaTableInfo
        {
            Name = "WizardTemplates",
            Purpose = "Quick-template chips for NC/CR Details and Changes Made editors.",
            KeysAndIndexes = "PK Id · index (TargetField, DisplayOrder)",
            Columns =
            [
                new() { Name = "Id", Description = "Primary key" },
                new() { Name = "Name / Description", Description = "Chip label and tooltip" },
                new() { Name = "TargetField", Description = "Details or ChangesMade" },
                new() { Name = "InsertMode", Description = "Replace / Append / Prepend" },
                new() { Name = "TemplateText", Description = "Supports {Date}, {Initials}, {Section}, …" },
                new() { Name = "AutoSetWitnessedStatus / AutoSetCompletedDateToday", Description = "Optional companion actions" },
                new() { Name = "IsBuiltIn / DisplayOrder", Description = "Seed vs user templates" }
            ]
        },
        new SchemaTableInfo
        {
            Name = "ConnectionProfiles",
            Purpose = "Local Excel, SharePoint-via-Desktop-Excel, and SQL connection profiles.",
            KeysAndIndexes = "PK Id · index Name · one row with IsActive=1",
            RelationshipNotes = "Active profile drives Connect / Sync / Cache & Diff remotes.",
            Columns =
            [
                new() { Name = "Id / Name / ProviderType / IsActive", Description = "Identity and provider kind" },
                new() { Name = "LocalFilePath", Description = "ClosedXML / OneDrive path" },
                new() { Name = "SharePointLinkUrl / ResolvedWorkbookUrl / WorkbookDisplayName", Description = "SharePoint open targets" },
                new() { Name = "RunExcelMinimized / KeepExcelSessionOpen", Description = "Desktop Excel session preferences" },
                new() { Name = "WorksheetName / DropdownWorksheetName / HeaderRow / MaxColumn", Description = "Workbook schema" },
                new() { Name = "SqlServer / SqlDatabase / SqlAuthMode / …", Description = "SQL provider settings" },
                new() { Name = "LastSyncedUtc", Description = "Last successful sync time" }
            ]
        },
        new SchemaTableInfo
        {
            Name = "UserPreferences (legacy)",
            Purpose = "Deprecated SQLite singleton. Active settings are in %LocalAppData%\\Pims\\appsettings.json (migrated once on upgrade).",
            KeysAndIndexes = "PK Id (typically Id = 1) — read only for migration",
            Columns =
            [
                new() { Name = "Id", Description = "Primary key" },
                new() { Name = "UserInitials / DisplayName", Description = "Operator identity (migrated to appsettings.json)" },
                new() { Name = "DateFormat / Theme / StartupPage", Description = "UI preferences (migrated to appsettings.json)" },
                new() { Name = "StrictDropdownEnforcement / AutoFillCompletedDateOnWitnessed / ItemNoPrefix", Description = "Editor behaviour (migrated to appsettings.json)" },
                new() { Name = "SetupCompleted", Description = "Operator welcome setup done (false → prompt; reset from Settings)" }
            ]
        }
    ];
}
