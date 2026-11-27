using Pims.Core.Interfaces;
using Pims.Core.Models;

namespace Pims.Data.Providers;

public sealed class RemoteDataProviderFactory : IRemoteDataProviderFactory
{
    private readonly IReadOnlyDictionary<RemoteProviderType, IRemoteDataProvider> _providers;

    public RemoteDataProviderFactory(IEnumerable<IRemoteDataProvider> providers)
    {
        _providers = providers.ToDictionary(p => p.ProviderType);
    }

    public IRemoteDataProvider GetProvider(RemoteProviderType providerType)
    {
        if (_providers.TryGetValue(providerType, out var provider))
        {
            return provider;
        }

        throw new NotSupportedException($"No remote data provider registered for '{providerType}'.");
    }
}
