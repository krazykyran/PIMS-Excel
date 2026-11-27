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

public sealed partial class AboutViewModel : ObservableObject
{
    private readonly ILocalCacheRepository _cache;
    private readonly AppStateService _state;

    public AboutViewModel(ILocalCacheRepository cache, AppStateService state)
    {
        _cache = cache;
        _state = state;
        SchemaTables = BuildSchemaCatalogue();
        LoadProductIdentity();
        CachePath = App.LocalCacheDbPath;
    }

    public IReadOnlyList<SchemaTableInfo> SchemaTables { get; }

    public ObservableCollection<string> RelationshipNotes { get; } =
    [
        "Most links are logical, not SQL foreign keys — e.g. PendingSyncChanges.ItemNo ↔ NcrItems.ItemNo; FTS rowid ↔ NcrItems.Id.",
        "LookupOptions, SignatoryPresets, and WizardTemplates assist editing; they do not cascade-delete NCR rows.",
        "Exactly one ConnectionProfiles row should be IsActive for Connect / Sync / Cache compare.",
        "NcrItems dates are stored as yyyy-MM-dd strings via EF Core value converters."
    ];

    [ObservableProperty] private string _productName = "PIMS";
    [ObservableProperty] private string _versionText = string.Empty;
    [ObservableProperty] private string _authorText = string.Empty;
    [ObservableProperty] private string _companyText = string.Empty;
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
            Name = "UserPreferences",
            Purpose = "Singleton personal defaults (initials, theme, startup page, date format, wizard behaviour).",
            KeysAndIndexes = "PK Id (typically Id = 1)",
            Columns =
            [
                new() { Name = "Id", Description = "Primary key" },
                new() { Name = "UserInitials / DisplayName", Description = "Operator identity" },
                new() { Name = "DateFormat / Theme / StartupPage", Description = "UI preferences" },
                new() { Name = "StrictDropdownEnforcement / AutoFillCompletedDateOnWitnessed / ItemNoPrefix", Description = "Editor behaviour" }
            ]
        }
    ];
}
