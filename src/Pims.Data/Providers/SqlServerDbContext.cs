using Microsoft.EntityFrameworkCore;
using Pims.Core.Models;

namespace Pims.Data.Providers;

/// <summary>
/// EF Core context targeting local SQL Server or Azure SQL for future migration away from Excel
/// while preserving local SQLite offline caching.
/// </summary>
public sealed class RemoteSqlDbContext : DbContext
{
    public RemoteSqlDbContext(DbContextOptions<RemoteSqlDbContext> options) : base(options)
    {
    }

    public DbSet<NcrItem> NcrItems => Set<NcrItem>();
    public DbSet<LookupOption> LookupOptions => Set<LookupOption>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NcrItem>(e =>
        {
            e.ToTable("NcrItems");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ItemNo).IsUnique();
            e.Property(x => x.ItemNo).HasMaxLength(64).IsRequired();
            e.Property(x => x.Category).HasMaxLength(64);
            e.Property(x => x.Type).HasMaxLength(32);
            e.Property(x => x.Responsible).HasMaxLength(64);
            e.Property(x => x.Priority).HasMaxLength(32);
            e.Property(x => x.Section).HasMaxLength(128);
            e.Property(x => x.ToBeActionedBy).HasMaxLength(64);
            e.Property(x => x.WitnessedStatus).HasMaxLength(64);
            e.Property(x => x.RemoteRowHash).HasMaxLength(128);
            e.Ignore(x => x.IsDirty);
            e.Ignore(x => x.IsNew);
        });

        modelBuilder.Entity<LookupOption>(e =>
        {
            e.ToTable("LookupOptions");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Field, x.Value }).IsUnique();
            e.Property(x => x.Value).HasMaxLength(128).IsRequired();
        });
    }
}
