using Spaceful.Core.Diagnostics;

namespace Spaceful.Core.Licensing;

/// <summary>Identifiers of the premium product as configured in Partner Center.</summary>
public static class StoreProducts
{
    /// <summary>
    /// Store ID of the durable "Spaceful Premium" add-on (Product lifetime: Forever).
    /// Replace with the 12-character Store ID shown in Partner Center before submission.
    /// The price itself is configured in Partner Center and read from the Store at runtime.
    /// </summary>
    public const string PremiumStoreId = "9NCF47K4JDLB";

    /// <summary>The add-on's Product ID (in-app offer token) chosen in Partner Center.</summary>
    public const string PremiumOfferToken = "spaceful.premium.lifetime";
}

public enum StoreQueryStatus
{
    Succeeded,

    /// <summary>The app is not running with Store package identity (e.g. a developer build).</summary>
    NotAvailable,

    NetworkError,
    ServiceError,
}

/// <summary>Result of asking the Store which licences the user holds.</summary>
public sealed record StoreLicenseQuery(StoreQueryStatus Status, bool PremiumActive);

public enum StorePurchaseStatus
{
    Succeeded,
    AlreadyPurchased,
    NotPurchased,
    NetworkError,
    ServerError,
    NotAvailable,
}

public sealed record StoreProductInfo(string Title, string FormattedPrice);

/// <summary>
/// Thin boundary around Windows.Services.Store. The production implementation lives in the app
/// (it needs WinRT and a window handle). Licence decisions are made by <see cref="LicenseService"/>,
/// which is fully unit-tested against fakes of this interface.
/// </summary>
public interface IStoreGateway
{
    Task<StoreLicenseQuery> QueryLicenseAsync(CancellationToken cancellation);

    Task<StorePurchaseStatus> RequestPurchaseAsync();

    Task<StoreProductInfo?> GetPremiumProductAsync(CancellationToken cancellation);

    /// <summary>Raised when the Store reports that licences changed (e.g. purchase on another device).</summary>
    event EventHandler? LicensesChanged;
}

public enum PurchaseOutcome
{
    /// <summary>The Store confirmed an active premium licence.</summary>
    Unlocked,

    /// <summary>The user closed the purchase dialog.</summary>
    Cancelled,

    /// <summary>The Store reported success but has not yet confirmed the licence (pending payment, sync delay).</summary>
    PendingVerification,

    NetworkError,
    StoreError,
    StoreUnavailable,

    /// <summary>Another purchase is already open; nothing was sent to the Store.</summary>
    AlreadyInProgress,
}

public sealed record LicenseSnapshot(LicenseTier Tier, StoreQueryStatus LastQueryStatus, DateTime? VerifiedUtc)
{
    public bool IsPremium => Tier == LicenseTier.Premium;
}

public interface ILicenseService
{
    LicenseSnapshot Current { get; }

    event EventHandler<LicenseSnapshot>? Changed;

    bool IsAvailable(Feature feature);

    Task<LicenseSnapshot> RefreshAsync(CancellationToken cancellation = default);

    Task<PurchaseOutcome> PurchaseAsync();

    Task<StoreProductInfo?> GetProductAsync(CancellationToken cancellation = default);
}

/// <summary>
/// Decides the user's tier. Rules:
///  • Premium only when the Store itself reports an active licence for the premium add-on.
///  • A purchase result is never trusted on its own; the licence is always re-queried afterwards.
///  • Nothing is persisted. The Store's own licence cache (which works offline) is the source of truth.
///  • A failed refresh never downgrades a licence verified earlier in the same session.
/// </summary>
public sealed class LicenseService : ILicenseService
{
    private readonly IStoreGateway _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _purchaseGate = new(1, 1);
    private LicenseSnapshot _current = new(LicenseTier.Free, StoreQueryStatus.NotAvailable, null);

    public LicenseService(IStoreGateway store)
    {
        _store = store;
        _store.LicensesChanged += async (_, _) =>
        {
            try
            {
                await RefreshAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Error("license-changed", ex);
            }
        };
    }

    public LicenseSnapshot Current => _current;

    public event EventHandler<LicenseSnapshot>? Changed;

    public bool IsAvailable(Feature feature) => EntitlementPolicy.IsAvailable(feature, _current.Tier);

    public async Task<LicenseSnapshot> RefreshAsync(CancellationToken cancellation = default)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            StoreLicenseQuery query;
            try
            {
                query = await _store.QueryLicenseAsync(cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Error("license-query", ex);
                query = new StoreLicenseQuery(StoreQueryStatus.ServiceError, false);
            }

            LicenseSnapshot next;
            if (query.Status == StoreQueryStatus.Succeeded)
            {
                next = new LicenseSnapshot(query.PremiumActive ? LicenseTier.Premium : LicenseTier.Free, query.Status, DateTime.UtcNow);
            }
            else
            {
                // Keep what was verified earlier this session; otherwise remain free.
                next = _current with { LastQueryStatus = query.Status };
            }

            Publish(next);
            return next;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Buys Premium. Guarantees:
    ///  • Only one purchase window can be open at a time (double-clicks, two buttons) — extra calls
    ///    return <see cref="PurchaseOutcome.AlreadyInProgress"/> without contacting the Store.
    ///  • A user the Store already lists as owning Premium is never shown a purchase window.
    ///  • Premium is granted only after a fresh licence query confirms it.
    /// The Store itself also refuses to charge twice for a durable add-on (it answers AlreadyPurchased).
    /// </summary>
    public async Task<PurchaseOutcome> PurchaseAsync()
    {
        if (!await _purchaseGate.WaitAsync(0).ConfigureAwait(false))
        {
            return PurchaseOutcome.AlreadyInProgress;
        }

        try
        {
            if (_current.IsPremium || (await RefreshAsync().ConfigureAwait(false)).IsPremium)
            {
                return PurchaseOutcome.Unlocked;
            }

            return await PurchaseCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _purchaseGate.Release();
        }
    }

    private async Task<PurchaseOutcome> PurchaseCoreAsync()
    {
        StorePurchaseStatus status;
        try
        {
            status = await _store.RequestPurchaseAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error("license-purchase", ex);
            return PurchaseOutcome.StoreError;
        }

        switch (status)
        {
            case StorePurchaseStatus.NotPurchased:
                return PurchaseOutcome.Cancelled;
            case StorePurchaseStatus.NetworkError:
                return PurchaseOutcome.NetworkError;
            case StorePurchaseStatus.ServerError:
                return PurchaseOutcome.StoreError;
            case StorePurchaseStatus.NotAvailable:
                return PurchaseOutcome.StoreUnavailable;
            case StorePurchaseStatus.Succeeded:
            case StorePurchaseStatus.AlreadyPurchased:
                // Never unlock on the purchase result alone: confirm with a licence query.
                var snapshot = await RefreshAsync().ConfigureAwait(false);
                return snapshot.IsPremium ? PurchaseOutcome.Unlocked : PurchaseOutcome.PendingVerification;
            default:
                return PurchaseOutcome.StoreError;
        }
    }

    public async Task<StoreProductInfo?> GetProductAsync(CancellationToken cancellation = default)
    {
        try
        {
            return await _store.GetPremiumProductAsync(cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("license-product", ex);
            return null;
        }
    }

    private void Publish(LicenseSnapshot next)
    {
        bool changed = next != _current;
        _current = next;
        if (changed)
        {
            Changed?.Invoke(this, next);
        }
    }
}
