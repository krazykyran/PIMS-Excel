using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Pims.Core.Interfaces;

namespace Pims.Data.Auth;

/// <summary>
/// Authenticates against Entra ID using MSAL.NET with Windows Account Manager (WAM) broker support
/// and graceful fallback to interactive browser sign-in when broker is unavailable.
/// </summary>
public sealed class MsalAuthService : IAuthService
{
    private static readonly string[] GraphScopes = ["User.Read", "Files.ReadWrite", "Sites.ReadWrite.All"];

    private IPublicClientApplication? _pca;
    private string _configuredKey = string.Empty;
    private IAccount? _currentAccount;

    public bool IsSignedIn => _currentAccount is not null;
    public string? SignedInUserEmail => _currentAccount?.Username;
    public string? SignedInUserName { get; private set; }

    public async Task<string> AcquireGraphTokenAsync(
        string tenantId,
        string clientId,
        bool interactiveIfNeeded = true,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException("Entra ID Client ID must be configured in the SharePoint connection profile.");
        }

        var authorityTenant = string.IsNullOrWhiteSpace(tenantId) ? "organizations" : tenantId.Trim();
        var pca = GetOrCreateClient(authorityTenant, clientId.Trim());

        var accounts = (await pca.GetAccountsAsync()).ToList();
        var account = _currentAccount ?? accounts.FirstOrDefault();

        if (account is not null)
        {
            try
            {
                var silent = await pca.AcquireTokenSilent(GraphScopes, account).ExecuteAsync(ct);
                _currentAccount = silent.Account;
                SignedInUserName = silent.ClaimsPrincipal?.FindFirst("name")?.Value ?? silent.Account.Username;
                return silent.AccessToken;
            }
            catch (MsalUiRequiredException) when (interactiveIfNeeded)
            {
                // Fall through to interactive login
            }
        }

        if (!interactiveIfNeeded)
        {
            throw new InvalidOperationException("Sign-in required. Use Connections or Settings to sign in with Entra ID.");
        }

        var interactive = await pca.AcquireTokenInteractive(GraphScopes)
            .WithPrompt(Prompt.SelectAccount)
            .ExecuteAsync(ct);

        _currentAccount = interactive.Account;
        SignedInUserName = interactive.ClaimsPrincipal?.FindFirst("name")?.Value ?? interactive.Account.Username;
        return interactive.AccessToken;
    }

    public async Task SignOutAsync(string tenantId, string clientId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            _currentAccount = null;
            SignedInUserName = null;
            return;
        }

        var authorityTenant = string.IsNullOrWhiteSpace(tenantId) ? "organizations" : tenantId.Trim();
        var pca = GetOrCreateClient(authorityTenant, clientId.Trim());
        var accounts = await pca.GetAccountsAsync();
        foreach (var account in accounts)
        {
            await pca.RemoveAsync(account);
        }

        _currentAccount = null;
        SignedInUserName = null;
    }

    private IPublicClientApplication GetOrCreateClient(string tenantId, string clientId)
    {
        var key = $"{tenantId}|{clientId}";
        if (_pca is not null && string.Equals(_configuredKey, key, StringComparison.OrdinalIgnoreCase))
        {
            return _pca;
        }

        var builder = PublicClientApplicationBuilder
            .Create(clientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, tenantId)
            .WithDefaultRedirectUri();

        // Enable Windows Account Manager (WAM) broker when running on Windows desktop
        if (OperatingSystem.IsWindows())
        {
            builder = builder.WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows));
        }

        _pca = builder.Build();
        _configuredKey = key;
        return _pca;
    }
}
