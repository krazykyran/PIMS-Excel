using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pims.Core.Interfaces;
using Pims.Data.Cache;
using Pims.Data.Providers;
using Pims.Data.Sync;

namespace Pims.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPimsData(this IServiceCollection services, string sqliteDbPath)
    {
        var directory = Path.GetDirectoryName(sqliteDbPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        services.AddDbContextFactory<NcrCacheDbContext>(opts =>
            opts.UseSqlite($"Data Source={sqliteDbPath};Cache=Shared"));

        services.AddSingleton<ILocalCacheRepository, SqliteCacheRepository>();

        services.AddSingleton<IRemoteDataProvider, ClosedXmlExcelProvider>();

        if (OperatingSystem.IsWindows())
        {
            services.AddSingleton<DesktopExcelComProvider>();
            services.AddSingleton<IRemoteDataProvider>(sp => sp.GetRequiredService<DesktopExcelComProvider>());
            services.AddSingleton<IExcelSessionManager>(sp => sp.GetRequiredService<DesktopExcelComProvider>());
        }

        services.AddSingleton<IRemoteDataProvider, SqlServerProvider>();
        services.AddSingleton<IRemoteDataProviderFactory, RemoteDataProviderFactory>();
        services.AddSingleton<ISyncService, SyncService>();

        return services;
    }
}
