using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Pims.Core.Interfaces;
using Pims.Core.Models;
using Pims.Core.Services;

namespace Pims.Data.Providers;

/// <summary>
/// Connects to local SQL Server or cloud-hosted Azure SQL (supporting Entra ID Interactive,
/// Windows Integrated, or SQL Auth) as a first-class backend for PIMS.
/// </summary>
public sealed class SqlServerProvider : IRemoteDataProvider
{
    public RemoteProviderType ProviderType => RemoteProviderType.SqlServer;

    public static string BuildConnectionString(ConnectionProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.SqlServer) || string.IsNullOrWhiteSpace(profile.SqlDatabase))
        {
            throw new InvalidOperationException("SQL Server host and Database name must be configured.");
        }

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = profile.SqlServer.Trim(),
            InitialCatalog = profile.SqlDatabase.Trim(),
            Encrypt = true,
            TrustServerCertificate = profile.SqlTrustServerCertificate,
            ConnectTimeout = 15
        };

        switch (profile.SqlAuthMode)
        {
            case SqlAuthMode.EntraInteractive:
                builder.Authentication = SqlAuthenticationMethod.ActiveDirectoryInteractive;
                if (!string.IsNullOrWhiteSpace(profile.SqlUsername))
                {
                    builder.UserID = profile.SqlUsername.Trim();
                }
                break;

            case SqlAuthMode.WindowsIntegrated:
                builder.IntegratedSecurity = true;
                break;

            case SqlAuthMode.SqlCredentials:
                builder.UserID = profile.SqlUsername.Trim();
                builder.Password = profile.SqlPassword;
                break;
        }

        return builder.ConnectionString;
    }

    public async Task EnsureSchemaAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        await using var db = CreateContext(profile);
        await db.Database.EnsureCreatedAsync(ct);
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        try
        {
            await using var db = CreateContext(profile);
            await db.Database.EnsureCreatedAsync(ct);
            var itemCount = await db.NcrItems.CountAsync(ct);
            var lookupCount = await db.LookupOptions.CountAsync(ct);

            return new ConnectionTestResult
            {
                Succeeded = true,
                DetectedRowCount = itemCount,
                DetectedLookupCount = lookupCount,
                Message = $"Connected to SQL '{profile.SqlServer}/{profile.SqlDatabase}': {itemCount} NCR items and {lookupCount} lookup options."
            };
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult
            {
                Succeeded = false,
                Message = $"SQL connection failed: {ex.Message}"
            };
        }
    }

    public async Task<IReadOnlyList<NcrItem>> ReadAllItemsAsync(ConnectionProfile profile, CancellationToken ct = default)
    {
        await using var db = CreateContext(profile);
        await db.Database.EnsureCreatedAsync(ct);

        var items = await db.NcrItems
            .AsNoTracking()
            .OrderBy(x => x.ExcelRowNumber ?? int.MaxValue)
            .ThenBy(x => x.ItemNo)
            .ToListAsync(ct);

        foreach (var item in items)
        {
            item.Signed = SignedInitialsParser.Normalize(item.Signed);
            item.RemoteRowHash = NcrRowHasher.ComputeHash(item);
            item.IsDirty = false;
            item.IsNew = false;
        }

        return items;
    }

    public async Task<IReadOnlyDictionary<LookupField, IReadOnlyList<string>>> ReadLookupsAsync(
        ConnectionProfile profile,
        CancellationToken ct = default)
    {
        await using var db = CreateContext(profile);
        await db.Database.EnsureCreatedAsync(ct);

        var options = await db.LookupOptions
            .AsNoTracking()
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.Field)
            .ThenBy(x => x.DisplayOrder)
            .ToListAsync(ct);

        return options
            .GroupBy(x => x.Field)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)g.Select(x => x.Value).ToList());
    }

    public async Task<IReadOnlyList<NcrItem>> UpsertItemsAsync(
        ConnectionProfile profile,
        IReadOnlyList<NcrItem> items,
        CancellationToken ct = default)
    {
        if (items.Count == 0)
        {
            return [];
        }

        await using var db = CreateContext(profile);
        await db.Database.EnsureCreatedAsync(ct);

        var existingMap = await db.NcrItems.ToDictionaryAsync(x => x.ItemNo, StringComparer.OrdinalIgnoreCase, ct);
        var updated = new List<NcrItem>(items.Count);
        var now = DateTime.UtcNow;

        foreach (var item in items)
        {
            var normalizedSigned = SignedInitialsParser.Normalize(item.Signed);
            var hash = NcrRowHasher.ComputeHash(item);

            if (existingMap.TryGetValue(item.ItemNo, out var target))
            {
                target.Date = item.Date;
                target.Category = item.Category;
                target.Type = item.Type;
                target.Responsible = item.Responsible;
                target.Priority = item.Priority;
                target.Section = item.Section;
                target.Details = item.Details;
                target.ChangesMade = item.ChangesMade;
                target.ToBeActionedBy = item.ToBeActionedBy;
                target.WitnessedStatus = item.WitnessedStatus;
                target.CompletedDate = item.CompletedDate;
                target.Signed = normalizedSigned;
                target.ExcelRowNumber = item.ExcelRowNumber ?? target.ExcelRowNumber;
                target.RemoteRowHash = hash;
                target.LastSyncedUtc = now;
                target.LastModifiedUtc = now;
            }
            else
            {
                var entity = item.Clone();
                entity.Id = 0;
                entity.Signed = normalizedSigned;
                entity.RemoteRowHash = hash;
                entity.LastSyncedUtc = now;
                entity.LastModifiedUtc = now;
                db.NcrItems.Add(entity);
            }

            var resultClone = item.Clone();
            resultClone.Signed = normalizedSigned;
            resultClone.RemoteRowHash = hash;
            resultClone.LastSyncedUtc = now;
            resultClone.IsDirty = false;
            resultClone.IsNew = false;
            updated.Add(resultClone);
        }

        await db.SaveChangesAsync(ct);
        return updated;
    }

    public async Task WriteLookupsAsync(
        ConnectionProfile profile,
        LookupField field,
        IReadOnlyList<string> values,
        CancellationToken ct = default)
    {
        await using var db = CreateContext(profile);
        await db.Database.EnsureCreatedAsync(ct);

        var existing = await db.LookupOptions.Where(x => x.Field == field).ToListAsync(ct);
        db.LookupOptions.RemoveRange(existing);

        for (var i = 0; i < values.Count; i++)
        {
            var v = values[i].Trim();
            if (!string.IsNullOrEmpty(v))
            {
                db.LookupOptions.Add(new LookupOption
                {
                    Field = field,
                    Value = v,
                    DisplayOrder = i + 1,
                    IsFromRemote = true,
                    IsEnabled = true
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static RemoteSqlDbContext CreateContext(ConnectionProfile profile)
    {
        var opts = new DbContextOptionsBuilder<RemoteSqlDbContext>()
            .UseSqlServer(BuildConnectionString(profile))
            .Options;
        return new RemoteSqlDbContext(opts);
    }
}
