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
            e.Property(x => x.Date).HasConversion(nullableDateOnlyConverter);
            e.Property(x => x.CompletedDate).HasConversion(nullableDateOnlyConverter);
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
    /// SharePoint-via-Desktop-Excel columns without disturbing existing cached NCR data.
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

            // Migrate any pre-Stage-2 SharePointSiteUrl into SharePointLinkUrl if blank
            if (existingCols.Contains("SharePointSiteUrl"))
            {
                using var migrate = conn.CreateCommand();
                migrate.CommandText = """
                    UPDATE ConnectionProfiles
                    SET SharePointLinkUrl = SharePointSiteUrl
                    WHERE (SharePointLinkUrl IS NULL OR SharePointLinkUrl = '')
                      AND SharePointSiteUrl IS NOT NULL AND SharePointSiteUrl <> '';
                    """;
                await migrate.ExecuteNonQueryAsync(ct);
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
}
