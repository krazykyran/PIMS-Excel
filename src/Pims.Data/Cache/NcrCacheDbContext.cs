using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Pims.Core.Models;

namespace Pims.Data.Cache;

public sealed class NcrCacheDbContext : DbContext
{
    public NcrCacheDbContext(DbContextOptions<NcrCacheDbContext> options) : base(options)
    {
    }

    public DbSet<NcrItem> NcrItems => Set<NcrItem>();
    public DbSet<LookupOption> LookupOptions => Set<LookupOption>();
    public DbSet<SignatoryPreset> SignatoryPresets => Set<SignatoryPreset>();
    public DbSet<WizardTemplate> WizardTemplates => Set<WizardTemplate>();
    public DbSet<ConnectionProfile> ConnectionProfiles => Set<ConnectionProfile>();
    public DbSet<UserPreferences> UserPreferences => Set<UserPreferences>();
    public DbSet<PendingSyncChange> PendingSyncChanges => Set<PendingSyncChange>();
    public DbSet<StarredNcrItem> StarredNcrItems => Set<StarredNcrItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var nullableDateOnlyConverter = new ValueConverter<DateOnly?, string?>(
            v => v.HasValue ? v.Value.ToString("yyyy-MM-dd") : null,
            v => string.IsNullOrWhiteSpace(v) ? null : DateOnly.Parse(v));

        modelBuilder.Entity<NcrItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ItemNo).IsUnique();
            e.HasIndex(x => x.WitnessedStatus);
            e.HasIndex(x => x.ToBeActionedBy);
            e.HasIndex(x => x.Priority);
            e.HasIndex(x => x.Section);
            e.HasIndex(x => x.IsDirty);
            e.Ignore(x => x.IsStarred);
            e.Property(x => x.Date).HasConversion(nullableDateOnlyConverter);
            e.Property(x => x.CompletedDate).HasConversion(nullableDateOnlyConverter);
        });

        modelBuilder.Entity<StarredNcrItem>(e =>
        {
            e.HasKey(x => x.ItemNo);
            e.Property(x => x.ItemNo).HasMaxLength(64);
        });

        modelBuilder.Entity<LookupOption>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Field, x.Value }).IsUnique();
        });

        modelBuilder.Entity<SignatoryPreset>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<WizardTemplate>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.TargetField, x.DisplayOrder });
            e.Ignore(x => x.ShowGroupSeparatorBefore);
        });

        modelBuilder.Entity<ConnectionProfile>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Name);
        });

        modelBuilder.Entity<UserPreferences>(e =>
        {
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<PendingSyncChange>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ItemNo).IsUnique();
        });
    }

    /// <summary>
    /// Creates the SQLite FTS5 virtual table and synchronization triggers for instant full-text search.
    /// </summary>
    public async Task EnsureFts5SchemaAsync(CancellationToken ct = default)
    {
        const string sql = """
            CREATE VIRTUAL TABLE IF NOT EXISTS NcrItemsFts USING fts5(
                ItemNo,
                Section,
                Details,
                ChangesMade,
                Signed,
                content='NcrItems',
                content_rowid='Id',
                tokenize='unicode61'
            );

            CREATE TRIGGER IF NOT EXISTS NcrItems_ai AFTER INSERT ON NcrItems BEGIN
                INSERT INTO NcrItemsFts(rowid, ItemNo, Section, Details, ChangesMade, Signed)
                VALUES (new.Id, new.ItemNo, new.Section, new.Details, new.ChangesMade, new.Signed);
            END;

            CREATE TRIGGER IF NOT EXISTS NcrItems_ad AFTER DELETE ON NcrItems BEGIN
                INSERT INTO NcrItemsFts(NcrItemsFts, rowid, ItemNo, Section, Details, ChangesMade, Signed)
                VALUES ('delete', old.Id, old.ItemNo, old.Section, old.Details, old.ChangesMade, old.Signed);
            END;

            CREATE TRIGGER IF NOT EXISTS NcrItems_au AFTER UPDATE ON NcrItems BEGIN
                INSERT INTO NcrItemsFts(NcrItemsFts, rowid, ItemNo, Section, Details, ChangesMade, Signed)
                VALUES ('delete', old.Id, old.ItemNo, old.Section, old.Details, old.ChangesMade, old.Signed);
                INSERT INTO NcrItemsFts(rowid, ItemNo, Section, Details, ChangesMade, Signed)
                VALUES (new.Id, new.ItemNo, new.Section, new.Details, new.ChangesMade, new.Signed);
            END;
            """;

        await Database.ExecuteSqlRawAsync(sql, ct);
    }

    /// <summary>
    /// Idempotently upgrades pre-Stage-2 SQLite ConnectionProfiles tables to include
    /// SharePoint-via-Desktop-Excel columns and drop orphaned legacy NOT NULL Graph/Entra columns
    /// (TenantId, ClientId, SharePointSiteUrl, DriveId, DriveItemId, WorkbookRelativePath)
    /// without disturbing existing cached NCR data.
    /// </summary>
    public async Task EnsureConnectionProfileSchemaAsync(CancellationToken ct = default)
    {
        var conn = Database.GetDbConnection();
        var shouldClose = conn.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await conn.OpenAsync(ct);
        }

        try
        {
            var existingCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(ConnectionProfiles);";
                using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    existingCols.Add(reader.GetString(1));
                }
            }

            if (existingCols.Count == 0)
            {
                return;
            }

            string[] legacyCols =
            [
                "TenantId",
                "ClientId",
                "SharePointSiteUrl",
                "DriveId",
                "DriveItemId",
                "WorkbookRelativePath"
            ];

            var hasLegacyColumns = legacyCols.Any(existingCols.Contains);

            if (hasLegacyColumns)
            {
                // Rebuild ConnectionProfiles cleanly inside a transaction so orphaned NOT NULL legacy columns
                // never block INSERT/UPDATE on upgraded databases.
                var spLinkExpr = existingCols.Contains("SharePointLinkUrl") && existingCols.Contains("SharePointSiteUrl")
                    ? "CASE WHEN SharePointLinkUrl IS NOT NULL AND SharePointLinkUrl <> '' THEN SharePointLinkUrl ELSE COALESCE(SharePointSiteUrl, '') END"
                    : existingCols.Contains("SharePointLinkUrl")
                        ? "COALESCE(SharePointLinkUrl, '')"
                        : existingCols.Contains("SharePointSiteUrl")
                            ? "COALESCE(SharePointSiteUrl, '')"
                            : "''";

                var resolvedExpr = existingCols.Contains("ResolvedWorkbookUrl") ? "COALESCE(ResolvedWorkbookUrl, '')" : "''";
                var displayExpr = existingCols.Contains("WorkbookDisplayName") ? "COALESCE(WorkbookDisplayName, '')" : "''";
                var minimizedExpr = existingCols.Contains("RunExcelMinimized") ? "COALESCE(RunExcelMinimized, 1)" : "1";
                var keepOpenExpr = existingCols.Contains("KeepExcelSessionOpen") ? "COALESCE(KeepExcelSessionOpen, 1)" : "1";

                using var tx = await conn.BeginTransactionAsync(ct);
                try
                {
                    using (var rebuild = conn.CreateCommand())
                    {
                        rebuild.Transaction = tx;
                        rebuild.CommandText = $"""
                            CREATE TABLE "ConnectionProfiles_v2" (
                                "Id" INTEGER NOT NULL CONSTRAINT "PK_ConnectionProfiles" PRIMARY KEY AUTOINCREMENT,
                                "Name" TEXT NOT NULL DEFAULT 'Default Connection',
                                "ProviderType" INTEGER NOT NULL DEFAULT 0,
                                "IsActive" INTEGER NOT NULL DEFAULT 0,
                                "LocalFilePath" TEXT NOT NULL DEFAULT '',
                                "SharePointLinkUrl" TEXT NOT NULL DEFAULT '',
                                "ResolvedWorkbookUrl" TEXT NOT NULL DEFAULT '',
                                "WorkbookDisplayName" TEXT NOT NULL DEFAULT '',
                                "RunExcelMinimized" INTEGER NOT NULL DEFAULT 1,
                                "KeepExcelSessionOpen" INTEGER NOT NULL DEFAULT 1,
                                "WorksheetName" TEXT NOT NULL DEFAULT 'SCADA',
                                "DropdownWorksheetName" TEXT NOT NULL DEFAULT 'DropDown',
                                "HeaderRow" INTEGER NOT NULL DEFAULT 2,
                                "MaxColumn" TEXT NOT NULL DEFAULT 'M',
                                "SqlServer" TEXT NOT NULL DEFAULT '',
                                "SqlDatabase" TEXT NOT NULL DEFAULT 'PimsNcr',
                                "SqlAuthMode" INTEGER NOT NULL DEFAULT 0,
                                "SqlUsername" TEXT NOT NULL DEFAULT '',
                                "SqlPassword" TEXT NOT NULL DEFAULT '',
                                "SqlTrustServerCertificate" INTEGER NOT NULL DEFAULT 0,
                                "LastSyncedUtc" TEXT NULL
                            );

                            INSERT INTO "ConnectionProfiles_v2" (
                                "Id", "Name", "ProviderType", "IsActive", "LocalFilePath",
                                "SharePointLinkUrl", "ResolvedWorkbookUrl", "WorkbookDisplayName",
                                "RunExcelMinimized", "KeepExcelSessionOpen",
                                "WorksheetName", "DropdownWorksheetName", "HeaderRow", "MaxColumn",
                                "SqlServer", "SqlDatabase", "SqlAuthMode", "SqlUsername", "SqlPassword",
                                "SqlTrustServerCertificate", "LastSyncedUtc"
                            )
                            SELECT
                                "Id",
                                COALESCE("Name", 'Default Connection'),
                                COALESCE("ProviderType", 0),
                                COALESCE("IsActive", 0),
                                COALESCE("LocalFilePath", ''),
                                {spLinkExpr},
                                {resolvedExpr},
                                {displayExpr},
                                {minimizedExpr},
                                {keepOpenExpr},
                                COALESCE("WorksheetName", 'SCADA'),
                                COALESCE("DropdownWorksheetName", 'DropDown'),
                                COALESCE("HeaderRow", 2),
                                COALESCE("MaxColumn", 'M'),
                                COALESCE("SqlServer", ''),
                                COALESCE("SqlDatabase", 'PimsNcr'),
                                COALESCE("SqlAuthMode", 0),
                                COALESCE("SqlUsername", ''),
                                COALESCE("SqlPassword", ''),
                                COALESCE("SqlTrustServerCertificate", 0),
                                "LastSyncedUtc"
                            FROM "ConnectionProfiles";

                            DROP TABLE "ConnectionProfiles";
                            ALTER TABLE "ConnectionProfiles_v2" RENAME TO "ConnectionProfiles";
                            CREATE INDEX IF NOT EXISTS "IX_ConnectionProfiles_Name" ON "ConnectionProfiles" ("Name");
                            """;
                        await rebuild.ExecuteNonQueryAsync(ct);
                    }

                    await tx.CommitAsync(ct);
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }

                return;
            }

            var neededColumns = new (string Name, string Definition)[]
            {
                ("SharePointLinkUrl", "TEXT NOT NULL DEFAULT ''"),
                ("ResolvedWorkbookUrl", "TEXT NOT NULL DEFAULT ''"),
                ("WorkbookDisplayName", "TEXT NOT NULL DEFAULT ''"),
                ("RunExcelMinimized", "INTEGER NOT NULL DEFAULT 1"),
                ("KeepExcelSessionOpen", "INTEGER NOT NULL DEFAULT 1")
            };

            foreach (var (name, def) in neededColumns)
            {
                if (!existingCols.Contains(name))
                {
                    using var alter = conn.CreateCommand();
                    alter.CommandText = $"ALTER TABLE ConnectionProfiles ADD COLUMN {name} {def};";
                    await alter.ExecuteNonQueryAsync(ct);
                }
            }
        }
        finally
        {
            if (shouldClose)
            {
                await conn.CloseAsync();
            }
        }
    }

    /// <summary>
    /// Idempotently creates the local-only StarredNcrItems table for existing caches
    /// where EnsureCreated already ran before Stage 8.
    /// </summary>
    public async Task EnsureStarredSchemaAsync(CancellationToken ct = default)
    {
        const string sql = """
            CREATE TABLE IF NOT EXISTS "StarredNcrItems" (
                "ItemNo" TEXT NOT NULL CONSTRAINT "PK_StarredNcrItems" PRIMARY KEY,
                "StarredUtc" TEXT NOT NULL
            );
            """;

        await Database.ExecuteSqlRawAsync(sql, ct);
    }
}
