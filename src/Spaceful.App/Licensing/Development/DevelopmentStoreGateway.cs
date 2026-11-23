#if SPACEFUL_DEV_LICENSING
using Spaceful.Core.Licensing;

namespace Spaceful.App.Licensing.Development;

/// <summary>What the simulated Store should do next. Chosen in Settings → Developer (Debug builds only).</summary>
public enum DevScenario
{
    /// <summary>User owns nothing; purchases succeed and activate the licence.</summary>
    PurchaseSucceeds,

    /// <summary>User already owns premium.</summary>
    AlreadyOwned,

    /// <summary>User closes the purchase dialog.</summary>
    PurchaseCancelled,

    /// <summary>Store says "succeeded" but the licence never appears (pending payment).</summary>
    PurchasePending,

    NetworkError,
    ServerError,

    /// <summary>Licence queries fail as if offline.</summary>
    Offline,
}

/// <summary>
/// In-memory stand-in for the Microsoft Store, compiled ONLY into Debug builds
/// (the file is excluded from Release builds by Spaceful.App.csproj, and the Store build target
/// fails if SPACEFUL_DEV_LICENSING is defined). It never writes to disk, so a simulated
/// purchase lasts only until the app closes and can never become a production entitlement.
/// </summary>
public sealed class DevelopmentStoreGateway : IStoreGateway
{
    private bool _owned;

    public DevScenario Scenario { get; set; } = DevScenario.PurchaseSucceeds;

    public event EventHandler? LicensesChanged;

    public async Task<StoreLicenseQuery> QueryLicenseAsync(CancellationToken cancellation)
    {
        await Task.Delay(250, cancellation);
        return Scenario switch
        {
            DevScenario.Offline or DevScenario.NetworkError => new StoreLicenseQuery(StoreQueryStatus.NetworkError, false),
            DevScenario.ServerError => new StoreLicenseQuery(StoreQueryStatus.ServiceError, false),
            DevScenario.AlreadyOwned => new StoreLicenseQuery(StoreQueryStatus.Succeeded, true),
            _ => new StoreLicenseQuery(StoreQueryStatus.Succeeded, _owned),
        };
    }

    public async Task<StorePurchaseStatus> RequestPurchaseAsync()
    {
        await Task.Delay(900);
        switch (Scenario)
        {
            case DevScenario.PurchaseSucceeds:
                _owned = true;
                return StorePurchaseStatus.Succeeded;
            case DevScenario.AlreadyOwned:
                return StorePurchaseStatus.AlreadyPurchased;
            case DevScenario.PurchasePending:
                return StorePurchaseStatus.Succeeded; // licence intentionally not activated
            case DevScenario.NetworkError:
            case DevScenario.Offline:
                return StorePurchaseStatus.NetworkError;
            case DevScenario.ServerError:
                return StorePurchaseStatus.ServerError;
            default:
                return StorePurchaseStatus.NotPurchased;
        }
    }

    public Task<StoreProductInfo?> GetPremiumProductAsync(CancellationToken cancellation) =>
        Task.FromResult<StoreProductInfo?>(new StoreProductInfo("Spaceful Premium (development)", "Simulated price"));

    /// <summary>Forgets the simulated purchase.</summary>
    public void Reset()
    {
        _owned = false;
        LicensesChanged?.Invoke(this, EventArgs.Empty);
    }
}
#endif
