using Microsoft.EntityFrameworkCore;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;
using Pims.Data.Cache;
using Pims.Data.Providers;
using Pims.Data.Sync;
using Xunit;

namespace Pims.Tests;

public sealed class SqliteAndSyncTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteCacheRepository _repo;

    public SqliteAndSyncTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"pims_test_{Guid.NewGuid():N}.db");
        var factory = new TestDbContextFactory(_dbPath);
        _repo = new SqliteCacheRepository(factory);
    }

    [Fact]
    public async Task Fts5SearchAndFacetFilters_ReturnMatchingItems()
    {
        await _repo.InitializeAsync();

        await _repo.SaveItemLocallyAsync(new NcrItem
        {
            ItemNo = "SFAT-NCR-618",
            Date = new DateOnly(2026, 11, 20),
            Category = "PLC / SCADA",
            Type = "CR",
            Responsible = "SGA",
            Priority = "High",
            Section = "WTP Main Plant",
            Details = "PEFD 3.4.6: WTP Shutdown FIC setpoint ramping.",
            ChangesMade = "OM & KM suggested freeze SP ramping.",
            ToBeActionedBy = "GHD/WTA",
            WitnessedStatus = "Not Ready"
        });

        await _repo.SaveItemLocallyAsync(new NcrItem
        {
            ItemNo = "SFAT-NCR-620",
            Date = new DateOnly(2026, 11, 21),
            Category = "PLC / SCADA",
            Type = "NC",
            Responsible = "SGA",
            Priority = "Low",
            Section = "Filtration",
            Details = "PEFD 10.4.4 DAFF train controlled shutdown.",
            ToBeActionedBy = "SGA",
            WitnessedStatus = "Witnessed"
        });

        var ftsResults = await _repo.SearchAndFilterAsync(new NcrFilterCriteria { SearchQuery = "ramping" });
        Assert.Single(ftsResults);
        Assert.Equal("SFAT-NCR-618", ftsResults[0].ItemNo);

        var openHigh = await _repo.SearchAndFilterAsync(new NcrFilterCriteria
        {
            OnlyOpen = true,
            Priorities = NcrFilterCriteria.One("High")
        });
        Assert.Single(openHigh);
        Assert.Equal("SFAT-NCR-618", openHigh[0].ItemNo);
    }

    [Fact]
    public async Task ItemNoListFilter_MatchesTrailingNumbersAndFullIds()
    {
        await _repo.InitializeAsync();

        await _repo.SaveItemLocallyAsync(new NcrItem
        {
            ItemNo = "SFAT-NCR-100",
            Category = "PLC / SCADA",
            Type = "NC",
            Priority = "High",
            WitnessedStatus = "Not Ready"
        });
        await _repo.SaveItemLocallyAsync(new NcrItem
        {
            ItemNo = "SFAT-NCR-205",
            Category = "PLC / SCADA",
            Type = "CR",
            Priority = "Medium",
            WitnessedStatus = "Ready"
        });
        await _repo.SaveItemLocallyAsync(new NcrItem
        {
            ItemNo = "SFAT-NCR-1100",
            Category = "PLC / SCADA",
            Type = "Note",
            Priority = "Low",
            WitnessedStatus = "Witnessed"
        });

        var byNumbers = await _repo.SearchAndFilterAsync(new NcrFilterCriteria { ItemNoListQuery = "100, 205" });
        Assert.Equal(2, byNumbers.Count);
        Assert.Contains(byNumbers, x => x.ItemNo == "SFAT-NCR-100");
        Assert.Contains(byNumbers, x => x.ItemNo == "SFAT-NCR-205");
        Assert.DoesNotContain(byNumbers, x => x.ItemNo == "SFAT-NCR-1100");

        var byFull = await _repo.SearchAndFilterAsync(new NcrFilterCriteria { ItemNoListQuery = "SFAT-NCR-205" });
        Assert.Single(byFull);
        Assert.Equal("SFAT-NCR-205", byFull[0].ItemNo);

        var leadingZeros = await _repo.SearchAndFilterAsync(new NcrFilterCriteria { ItemNoListQuery = "0100" });
        Assert.Single(leadingZeros);
        Assert.Equal("SFAT-NCR-100", leadingZeros[0].ItemNo);
    }

    [Fact]
    public async Task Stars_PersistAndFilter_WithoutMarkingDirty()
    {
        await _repo.InitializeAsync();

        var saved = await _repo.SaveItemLocallyAsync(new NcrItem
        {
            ItemNo = "SFAT-NCR-300",
            Category = "PLC / SCADA",
            Type = "NC",
            Priority = "High",
            WitnessedStatus = "Not Ready"
        }, markDirty: false);

        Assert.False(saved.IsDirty);
        Assert.False(saved.IsNew);

        await _repo.SetStarredAsync(saved.ItemNo, starred: true);

        var starred = await _repo.SearchAndFilterAsync(new NcrFilterCriteria { OnlyStarred = true });
        Assert.Single(starred);
        Assert.Equal("SFAT-NCR-300", starred[0].ItemNo);
        Assert.True(starred[0].IsStarred);
        Assert.False(starred[0].IsDirty);

        var reloaded = await _repo.GetByItemNoAsync(saved.ItemNo);
        Assert.NotNull(reloaded);
        Assert.False(reloaded.IsDirty);

        await _repo.SetStarredAsync(saved.ItemNo, starred: false);
        var afterUnstar = await _repo.SearchAndFilterAsync(new NcrFilterCriteria { OnlyStarred = true });
        Assert.Empty(afterUnstar);
    }

    [Fact]
    public async Task ClearAllStars_RemovesEveryStarredItem()
    {
        await _repo.InitializeAsync();

        await _repo.SaveItemLocallyAsync(new NcrItem
        {
            ItemNo = "SFAT-NCR-301",
            Category = "PLC / SCADA",
            Type = "NC",
            Priority = "High",
            WitnessedStatus = "Not Ready"
        }, markDirty: false);

        await _repo.SaveItemLocallyAsync(new NcrItem
        {
            ItemNo = "SFAT-NCR-302",
            Category = "PLC / SCADA",
            Type = "CR",
            Priority = "Medium",
            WitnessedStatus = "Not Ready"
        }, markDirty: false);

        await _repo.SetStarredAsync("SFAT-NCR-301", starred: true);
        await _repo.SetStarredAsync("SFAT-NCR-302", starred: true);

        var before = await _repo.SearchAndFilterAsync(new NcrFilterCriteria { OnlyStarred = true });
        Assert.Equal(2, before.Count);

        await _repo.ClearAllStarsAsync();

        var after = await _repo.SearchAndFilterAsync(new NcrFilterCriteria { OnlyStarred = true });
        Assert.Empty(after);

        var starredNos = await _repo.GetStarredItemNosAsync();
        Assert.Empty(starredNos);
    }

    [Fact]
    public async Task SyncService_DetectsAndResolvesConflicts_AndMigratesToTarget()
    {
        await _repo.InitializeAsync();

        var remoteItem = new NcrItem
        {
            ItemNo = "SFAT-NCR-100",
            Date = new DateOnly(2026, 10, 1),
            Category = "PLC / SCADA",
            Type = "NC",
            Responsible = "SGA",
            Priority = "High",
            Section = "Filtration",
            Details = "Original details",
            ToBeActionedBy = "SGA",
            WitnessedStatus = "Not Ready",
            ExcelRowNumber = 3
        };
        remoteItem.RemoteRowHash = NcrRowHasher.ComputeHash(remoteItem);

        var fakeRemote = new InMemoryRemoteProvider(RemoteProviderType.LocalExcel, [remoteItem]);
        var fakeSqlTarget = new InMemoryRemoteProvider(RemoteProviderType.SqlServer, []);
        var factory = new RemoteDataProviderFactory([fakeRemote, fakeSqlTarget]);
        var sync = new SyncService(_repo, factory);

        var excelProfile = new ConnectionProfile { Name = "Excel", ProviderType = RemoteProviderType.LocalExcel, IsActive = true };
        excelProfile = await _repo.SaveConnectionProfileAsync(excelProfile);

        // Initial pull
        var pull = await sync.PullAsync(excelProfile);
        Assert.True(pull.Succeeded);
        Assert.Equal(1, pull.PulledCount);

        // Local user edits item
        var localEdit = (await _repo.GetByItemNoAsync("SFAT-NCR-100"))!;
        localEdit.ChangesMade = "Local offline fix logged";
        await _repo.SaveItemLocallyAsync(localEdit, markDirty: true);

        // Meanwhile someone else edits the same row remotely
        fakeRemote.MutateRemote("SFAT-NCR-100", r => r.ChangesMade = "Remote SharePoint edit");

        // Push should detect the conflict
        var push = await sync.PushAsync(excelProfile);
        Assert.False(push.Succeeded);
        Assert.Single(push.Conflicts);
        Assert.Contains("Changes Made", push.Conflicts[0].DifferingFields);

        // Resolve conflict by keeping local change
        var resolved = await sync.ResolveConflictsAsync(
            excelProfile,
            new Dictionary<string, ConflictResolutionChoice> { ["SFAT-NCR-100"] = ConflictResolutionChoice.KeepLocal },
            push.Conflicts);

        Assert.True(resolved.Succeeded);
        Assert.Equal("Local offline fix logged", fakeRemote.Items[0].ChangesMade);
        Assert.Empty(await _repo.GetPendingChangesAsync());

        // Migrate entire SQLite cache to Cloud SQL target
        var sqlProfile = new ConnectionProfile { Name = "Azure SQL", ProviderType = RemoteProviderType.SqlServer };
        var migration = await sync.MigrateCacheToTargetAsync(sqlProfile);
        Assert.True(migration.Succeeded);
        Assert.Single(fakeSqlTarget.Items);
        Assert.Equal("Local offline fix logged", fakeSqlTarget.Items[0].ChangesMade);
    }

    [Fact]
    public async Task SqliteCache_UpgradesLegacyConnectionProfilesSchemaCleanly()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pims_legacy_{Guid.NewGuid():N}.db");
        try
        {
            var factory = new TestDbContextFactory(dbPath);
            // First create full DB tables, then replace ConnectionProfiles with the pre-Stage-2 schema
            await using (var db = factory.CreateDbContext())
            {
                await db.Database.EnsureCreatedAsync();
            }

            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
            {
                await conn.OpenAsync();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    DROP TABLE ConnectionProfiles;
                    CREATE TABLE ConnectionProfiles (
                        Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                        Name TEXT NOT NULL,
                        ProviderType INTEGER NOT NULL,
                        IsActive INTEGER NOT NULL,
                        LocalFilePath TEXT NOT NULL,
                        TenantId TEXT NOT NULL,
                        ClientId TEXT NOT NULL,
                        SharePointSiteUrl TEXT NOT NULL,
                        DriveId TEXT NOT NULL,
                        DriveItemId TEXT NOT NULL,
                        WorkbookRelativePath TEXT NOT NULL,
                        WorksheetName TEXT NOT NULL,
                        DropdownWorksheetName TEXT NOT NULL,
                        HeaderRow INTEGER NOT NULL,
                        MaxColumn TEXT NOT NULL,
                        SqlServer TEXT NOT NULL,
                        SqlDatabase TEXT NOT NULL,
                        SqlAuthMode INTEGER NOT NULL,
                        SqlUsername TEXT NOT NULL,
                        SqlPassword TEXT NOT NULL,
                        SqlTrustServerCertificate INTEGER NOT NULL,
                        LastSyncedUtc TEXT NULL
                    );
                    INSERT INTO ConnectionProfiles (
                        Name, ProviderType, IsActive, LocalFilePath,
                        TenantId, ClientId, SharePointSiteUrl, DriveId, DriveItemId, WorkbookRelativePath,
                        WorksheetName, DropdownWorksheetName, HeaderRow, MaxColumn,
                        SqlServer, SqlDatabase, SqlAuthMode, SqlUsername, SqlPassword, SqlTrustServerCertificate
                    )
                    VALUES (
                        'Legacy SP', 1, 1, '',
                        '', '', 'https://contoso.sharepoint.com/sites/CWSS1', '', '', '',
                        'SCADA', 'DropDown', 2, 'M',
                        '', 'PimsNcr', 0, '', '', 0
                    );
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var repo = new SqliteCacheRepository(factory);
            await repo.InitializeAsync();

            var profiles = await repo.GetConnectionProfilesAsync();
            var upgraded = Assert.Single(profiles);
            Assert.Equal("Legacy SP", upgraded.Name);
            Assert.Equal(RemoteProviderType.SharePointExcel, upgraded.ProviderType);
            Assert.Equal("https://contoso.sharepoint.com/sites/CWSS1", upgraded.SharePointLinkUrl);
            Assert.True(upgraded.RunExcelMinimized);
            Assert.True(upgraded.KeepExcelSessionOpen);

            // Verify inserting a brand-new Stage 2 profile AND setting it active succeeds without NOT NULL errors
            var created = await repo.SaveConnectionProfileAsync(new ConnectionProfile
            {
                Name = "SharePoint Excel Live",
                ProviderType = RemoteProviderType.SharePointExcel,
                IsActive = true,
                SharePointLinkUrl = "https://contoso.sharepoint.com/sites/CWSS1/Shared Documents/NCR.xlsx",
                ResolvedWorkbookUrl = "https://contoso.sharepoint.com/sites/CWSS1/Shared Documents/NCR.xlsx",
                WorkbookDisplayName = "NCR.xlsx"
            });
            await repo.SetActiveConnectionProfileAsync(created.Id);

            var afterInsert = await repo.GetConnectionProfilesAsync();
            Assert.Equal(2, afterInsert.Count);
            var active = await repo.GetActiveConnectionProfileAsync();
            Assert.NotNull(active);
            Assert.Equal("SharePoint Excel Live", active.Name);
            Assert.True(active.IsActive);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
            {
                try { File.Delete(dbPath); } catch { }
            }
        }
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    private sealed class TestDbContextFactory(string dbPath) : IDbContextFactory<NcrCacheDbContext>
    {
        public NcrCacheDbContext CreateDbContext()
        {
            var opts = new DbContextOptionsBuilder<NcrCacheDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            return new NcrCacheDbContext(opts);
        }
    }

    private sealed class InMemoryRemoteProvider : IRemoteDataProvider
    {
        public RemoteProviderType ProviderType { get; }
        public List<NcrItem> Items { get; }

        public InMemoryRemoteProvider(RemoteProviderType type, IEnumerable<NcrItem> seed)
        {
            ProviderType = type;
            Items = seed.Select(x => x.Clone()).ToList();
        }

        public void MutateRemote(string itemNo, Action<NcrItem> mutate)
        {
            var item = Items.Single(x => x.ItemNo == itemNo);
            mutate(item);
            item.RemoteRowHash = NcrRowHasher.ComputeHash(item);
        }

        public Task<ConnectionTestResult> TestConnectionAsync(ConnectionProfile profile, CancellationToken ct = default) =>
            Task.FromResult(new ConnectionTestResult { Succeeded = true, DetectedRowCount = Items.Count });

        public Task<IReadOnlyList<NcrItem>> ReadAllItemsAsync(ConnectionProfile profile, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<NcrItem>>(Items.Select(x => x.Clone()).ToList());

        public Task<IReadOnlyDictionary<LookupField, IReadOnlyList<string>>> ReadLookupsAsync(ConnectionProfile profile, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<LookupField, IReadOnlyList<string>>>(new Dictionary<LookupField, IReadOnlyList<string>>());

        public Task<IReadOnlyList<NcrItem>> UpsertItemsAsync(ConnectionProfile profile, IReadOnlyList<NcrItem> items, CancellationToken ct = default)
        {
            var result = new List<NcrItem>();
            foreach (var item in items)
            {
                var clone = item.Clone();
                clone.RemoteRowHash = NcrRowHasher.ComputeHash(clone);
                var idx = Items.FindIndex(x => x.ItemNo == item.ItemNo);
                if (idx >= 0) Items[idx] = clone;
                else Items.Add(clone);
                result.Add(clone.Clone());
            }
            return Task.FromResult<IReadOnlyList<NcrItem>>(result);
        }

        public Task WriteLookupsAsync(ConnectionProfile profile, LookupField field, IReadOnlyList<string> values, CancellationToken ct = default) =>
            Task.CompletedTask;
    }
}
