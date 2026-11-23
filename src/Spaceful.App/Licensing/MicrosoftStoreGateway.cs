using System.Runtime.InteropServices;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.Licensing;
using Windows.Services.Store;
using CorePurchaseStatus = Spaceful.Core.Licensing.StorePurchaseStatus;
using WinPurchaseStatus = Windows.Services.Store.StorePurchaseStatus;

namespace Spaceful.App.Licensing;

/// <summary>
/// Production licence source: Windows.Services.Store.StoreContext.
///  • Licences come from the Store's licensing service, which caches them securely so they keep
///    working offline. Spaceful stores nothing itself.
///  • Desktop apps must associate StoreContext with their window before showing purchase UI.
///  • Without package identity (development builds), every call reports NotAvailable.
/// </summary>
public sealed class MicrosoftStoreGateway : IStoreGateway
{
    private readonly Func<IntPtr> _windowHandle;
    private StoreContext? _context;

    public MicrosoftStoreGateway(Func<IntPtr> windowHandle) => _windowHandle = windowHandle;

    public event EventHandler? LicensesChanged;

    public static bool HasPackageIdentity()
    {
        try
        {
            return Windows.ApplicationModel.Package.Current?.Id is not null;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (COMException)
        {
            return false;
        }
    }

    private StoreContext? Context()
    {
        if (_context is not null)
        {
            return _context;
        }

        if (!HasPackageIdentity())
        {
            return null;
        }

        var context = StoreContext.GetDefault();
        IntPtr hwnd = _windowHandle();
        if (hwnd != IntPtr.Zero)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(context, hwnd);
        }

        context.OfflineLicensesChanged += (_, _) => LicensesChanged?.Invoke(this, EventArgs.Empty);
        _context = context;
        return context;
    }

    public async Task<StoreLicenseQuery> QueryLicenseAsync(CancellationToken cancellation)
    {
        var context = Context();
        if (context is null)
        {
            return new StoreLicenseQuery(StoreQueryStatus.NotAvailable, false);
        }

        try
        {
            StoreAppLicense license = await context.GetAppLicenseAsync().AsTask(cancellation);
            if (license is null)
            {
                return new StoreLicenseQuery(StoreQueryStatus.ServiceError, false);
            }

            bool active = false;
            foreach (var (_, addOn) in license.AddOnLicenses)
            {
                bool matches =
                    addOn.SkuStoreId.StartsWith(StoreProducts.PremiumStoreId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(addOn.InAppOfferToken, StoreProducts.PremiumOfferToken, StringComparison.Ordinal);
                if (matches && addOn.IsActive)
                {
                    active = true;
                    break;
                }
            }

            return new StoreLicenseQuery(StoreQueryStatus.Succeeded, active);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsNetwork(ex))
        {
            return new StoreLicenseQuery(StoreQueryStatus.NetworkError, false);
        }
        catch (Exception ex)
        {
            Log.Error("store-license", ex);
            return new StoreLicenseQuery(StoreQueryStatus.ServiceError, false);
        }
    }

    public async Task<CorePurchaseStatus> RequestPurchaseAsync()
    {
        var context = Context();
        if (context is null)
        {
            return CorePurchaseStatus.NotAvailable;
        }

        try
        {
            StorePurchaseResult result = await context.RequestPurchaseAsync(StoreProducts.PremiumStoreId);
            if (result.ExtendedError is not null)
            {
                Log.Error("store-purchase", result.ExtendedError);
            }

            return result.Status switch
            {
                WinPurchaseStatus.Succeeded => CorePurchaseStatus.Succeeded,
                WinPurchaseStatus.AlreadyPurchased => CorePurchaseStatus.AlreadyPurchased,
                WinPurchaseStatus.NotPurchased => CorePurchaseStatus.NotPurchased,
                WinPurchaseStatus.NetworkError => CorePurchaseStatus.NetworkError,
                _ => CorePurchaseStatus.ServerError,
            };
        }
        catch (Exception ex) when (IsNetwork(ex))
        {
            return CorePurchaseStatus.NetworkError;
        }
        catch (Exception ex)
        {
            Log.Error("store-purchase", ex);
            return CorePurchaseStatus.ServerError;
        }
    }

    public async Task<StoreProductInfo?> GetPremiumProductAsync(CancellationToken cancellation)
    {
        var context = Context();
        if (context is null)
        {
            return null;
        }

        try
        {
            // The documented way to list this app's own add-ons; some apps report that the
            // by-ID query below doesn't return durable add-ons, so it is only a fallback.
            StoreProductQueryResult associated = await context
                .GetAssociatedStoreProductsAsync(["Durable"])
                .AsTask(cancellation);
            var product = associated.ExtendedError is null
                ? associated.Products.Values.FirstOrDefault(IsPremium)
                : null;

            if (product is null)
            {
                StoreProductQueryResult byId = await context
                    .GetStoreProductsAsync(["Durable"], [StoreProducts.PremiumStoreId])
                    .AsTask(cancellation);
                product = byId.ExtendedError is null ? byId.Products.Values.FirstOrDefault(IsPremium) : null;
            }

            return product is null ? null : new StoreProductInfo(product.Title, product.Price.FormattedPrice);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("store-product", ex);
            return null;
        }
    }

    /// <summary>Matches the Premium add-on by its Store ID or its Partner Center Product ID (offer token).</summary>
    private static bool IsPremium(StoreProduct product) =>
        product.StoreId.StartsWith(StoreProducts.PremiumStoreId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(product.InAppOfferToken, StoreProducts.PremiumOfferToken, StringComparison.Ordinal);

    private static bool IsNetwork(Exception ex) =>
        ex.HResult is unchecked((int)0x80072EE7) or unchecked((int)0x80072EFD) or unchecked((int)0x80072EE2) or unchecked((int)0x80072EFE);
}
