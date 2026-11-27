using Pims.Core.Models;

namespace Pims.Core.Interfaces;

public interface IRemoteDataProvider
{
    RemoteProviderType ProviderType { get; }

    Task<ConnectionTestResult> TestConnectionAsync(ConnectionProfile profile, CancellationToken ct = default);

    Task<IReadOnlyList<NcrItem>> ReadAllItemsAsync(ConnectionProfile profile, CancellationToken ct = default);

    Task<IReadOnlyDictionary<LookupField, IReadOnlyList<string>>> ReadLookupsAsync(
        ConnectionProfile profile,
        CancellationToken ct = default);

    /// <summary>
    /// Writes modified and newly added items to the remote data source (columns A-M for Excel, or SQL rows).
    /// Returns updated items with refreshed ExcelRowNumber and RemoteRowHash.
    /// </summary>
    Task<IReadOnlyList<NcrItem>> UpsertItemsAsync(
        ConnectionProfile profile,
        IReadOnlyList<NcrItem> items,
        CancellationToken ct = default);

    Task WriteLookupsAsync(
        ConnectionProfile profile,
        LookupField field,
        IReadOnlyList<string> values,
        CancellationToken ct = default);
}

public interface IRemoteDataProviderFactory
{
    IRemoteDataProvider GetProvider(RemoteProviderType providerType);
}
