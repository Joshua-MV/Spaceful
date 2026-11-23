using Spaceful.Core.Analysis;
using Spaceful.Core.Licensing;
using Spaceful.Core.Reports;

namespace Spaceful.Core.Tests;

internal sealed class FakeStore : IStoreGateway
{
    public StoreLicenseQuery Query { get; set; } = new(StoreQueryStatus.Succeeded, false);

    public StorePurchaseStatus PurchaseStatus { get; set; } = StorePurchaseStatus.NotPurchased;

    /// <summary>Applied to <see cref="Query"/> when a purchase "goes through" at the Store.</summary>
    public bool ActivateOnPurchase { get; set; }

    public bool ThrowOnQuery { get; set; }

    public int Queries { get; private set; }

    public event EventHandler? LicensesChanged;

    public Task<StoreLicenseQuery> QueryLicenseAsync(CancellationToken cancellation)
    {
        Queries++;
        if (ThrowOnQuery)
        {
            throw new InvalidOperationException("store exploded");
        }

        return Task.FromResult(Query);
    }

    public int PurchaseCalls { get; private set; }

    /// <summary>When set, the purchase window stays "open" until this completes.</summary>
    public TaskCompletionSource? HoldPurchase { get; set; }

    public async Task<StorePurchaseStatus> RequestPurchaseAsync()
    {
        PurchaseCalls++;
        if (HoldPurchase is not null)
        {
            await HoldPurchase.Task;
        }

        if (ActivateOnPurchase)
        {
            Query = new StoreLicenseQuery(StoreQueryStatus.Succeeded, true);
        }

        return PurchaseStatus;
    }

    public Task<StoreProductInfo?> GetPremiumProductAsync(CancellationToken cancellation) =>
        Task.FromResult<StoreProductInfo?>(new StoreProductInfo("Spaceful Premium", "£9.99"));

    public void RaiseChanged() => LicensesChanged?.Invoke(this, EventArgs.Empty);
}

public class LicenseServiceTests
{
    [Fact]
    public void Starts_free_before_any_verification()
    {
        var service = new LicenseService(new FakeStore { Query = new(StoreQueryStatus.Succeeded, true) });
        Assert.Equal(LicenseTier.Free, service.Current.Tier);
        Assert.False(service.IsAvailable(Feature.DuplicateFinder));
        Assert.True(service.IsAvailable(Feature.BasicBrowsing));
    }

    [Fact]
    public async Task Active_store_licence_unlocks_premium()
    {
        var service = new LicenseService(new FakeStore { Query = new(StoreQueryStatus.Succeeded, true) });
        var snapshot = await service.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(snapshot.IsPremium);
        Assert.True(service.IsAvailable(Feature.DuplicateFinder));
    }

    [Fact]
    public async Task Successful_purchase_is_verified_before_unlocking()
    {
        var store = new FakeStore { PurchaseStatus = StorePurchaseStatus.Succeeded, ActivateOnPurchase = true };
        var service = new LicenseService(store);
        Assert.Equal(PurchaseOutcome.Unlocked, await service.PurchaseAsync());
        Assert.True(service.Current.IsPremium);
        Assert.True(store.Queries >= 1);
    }

    [Fact]
    public async Task Purchase_success_without_licence_does_not_unlock()
    {
        // e.g. pending payment: the Store says "succeeded" but the licence isn't active yet.
        var store = new FakeStore { PurchaseStatus = StorePurchaseStatus.Succeeded, ActivateOnPurchase = false };
        var service = new LicenseService(store);
        Assert.Equal(PurchaseOutcome.PendingVerification, await service.PurchaseAsync());
        Assert.False(service.Current.IsPremium);
    }

    [Theory]
    [InlineData(StorePurchaseStatus.NotPurchased, PurchaseOutcome.Cancelled)]
    [InlineData(StorePurchaseStatus.NetworkError, PurchaseOutcome.NetworkError)]
    [InlineData(StorePurchaseStatus.ServerError, PurchaseOutcome.StoreError)]
    [InlineData(StorePurchaseStatus.NotAvailable, PurchaseOutcome.StoreUnavailable)]
    public async Task Failed_or_cancelled_purchases_stay_free(StorePurchaseStatus status, PurchaseOutcome expected)
    {
        var service = new LicenseService(new FakeStore { PurchaseStatus = status, ActivateOnPurchase = false });
        Assert.Equal(expected, await service.PurchaseAsync());
        Assert.False(service.Current.IsPremium);
    }

    [Fact]
    public async Task Already_purchased_restores_after_verification()
    {
        var store = new FakeStore { PurchaseStatus = StorePurchaseStatus.AlreadyPurchased, Query = new(StoreQueryStatus.Succeeded, true) };
        var service = new LicenseService(store);
        Assert.Equal(PurchaseOutcome.Unlocked, await service.PurchaseAsync());
    }

    [Fact]
    public async Task Offline_refresh_keeps_a_licence_verified_this_session()
    {
        var store = new FakeStore { Query = new(StoreQueryStatus.Succeeded, true) };
        var service = new LicenseService(store);
        await service.RefreshAsync(TestContext.Current.CancellationToken);

        store.Query = new StoreLicenseQuery(StoreQueryStatus.NetworkError, false);
        var after = await service.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.True(after.IsPremium);
        Assert.Equal(StoreQueryStatus.NetworkError, after.LastQueryStatus);
    }

    [Fact]
    public async Task Offline_without_prior_verification_stays_free()
    {
        var service = new LicenseService(new FakeStore { Query = new(StoreQueryStatus.NetworkError, true) });
        Assert.False((await service.RefreshAsync(TestContext.Current.CancellationToken)).IsPremium);
    }

    [Fact]
    public async Task Store_exceptions_fail_closed()
    {
        var service = new LicenseService(new FakeStore { ThrowOnQuery = true });
        var s = await service.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.False(s.IsPremium);
        Assert.Equal(StoreQueryStatus.ServiceError, s.LastQueryStatus);
    }

    [Fact]
    public async Task Refunded_licence_is_revoked_on_next_successful_query()
    {
        var store = new FakeStore { Query = new(StoreQueryStatus.Succeeded, true) };
        var service = new LicenseService(store);
        await service.RefreshAsync(TestContext.Current.CancellationToken);
        store.Query = new StoreLicenseQuery(StoreQueryStatus.Succeeded, false);
        Assert.False((await service.RefreshAsync(TestContext.Current.CancellationToken)).IsPremium);
    }

    [Fact]
    public async Task Store_licence_change_event_triggers_refresh()
    {
        var store = new FakeStore();
        var service = new LicenseService(store);
        var changed = new TaskCompletionSource<LicenseSnapshot>();
        service.Changed += (_, s) => changed.TrySetResult(s);
        store.Query = new StoreLicenseQuery(StoreQueryStatus.Succeeded, true);
        store.RaiseChanged();
        var snapshot = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(snapshot.IsPremium);
    }
}

public class EntitlementPolicyTests
{
    [Fact]
    public void Every_feature_has_an_explicit_tier()
    {
        foreach (var feature in Enum.GetValues<Feature>())
        {
            Assert.Contains(feature, EntitlementPolicy.Configured);
        }
    }

    [Theory]
    [InlineData(Feature.DuplicateFinder)]
    [InlineData(Feature.SmartOrganisation)]
    [InlineData(Feature.BatchOperations)]
    [InlineData(Feature.ExportReports)]
    [InlineData(Feature.TreemapDrillDown)]
    public void Premium_features_are_locked_in_free_tier(Feature feature)
    {
        Assert.False(EntitlementPolicy.IsAvailable(feature, LicenseTier.Free));
        Assert.True(EntitlementPolicy.IsAvailable(feature, LicenseTier.Premium));
    }

    [Fact]
    public void Free_tier_keeps_genuine_utility()
    {
        Assert.True(EntitlementPolicy.IsAvailable(Feature.StorageAnalysis, LicenseTier.Free));
        Assert.True(EntitlementPolicy.IsAvailable(Feature.LargeFileDiscovery, LicenseTier.Free));
        Assert.True(EntitlementPolicy.IsAvailable(Feature.SingleFileRecycle, LicenseTier.Free));
    }

    [Fact]
    public void Unknown_features_fail_closed()
    {
        Assert.Equal(LicenseTier.Premium, EntitlementPolicy.RequiredTierFor((Feature)999));
    }
}

public class ReportExporterTests
{
    [Theory]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("+cmd", "'+cmd")]
    [InlineData("-1", "'-1")]
    [InlineData("@sum", "'@sum")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("plain", "plain")]
    public void Csv_cells_are_escaped_against_injection(string input, string expected) =>
        Assert.Equal(expected, ReportExporter.Escape(input));

    [Fact]
    public void Html_report_encodes_file_names()
    {
        using var t = new TempTree();
        t.File("<script>alert(1)</script>.txt".Replace("<", "_").Replace(">", "_"), 10);
        t.File("a&b.txt", 10);
        var r = StorageAnalyzer.Analyze(t.Root, new AnalysisOptions(), null, Scanning.PauseToken.None, default);
        string html = ReportExporter.ToHtml(r);
        Assert.Contains("a&amp;b.txt", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("Content-Security-Policy", html);

        string csv = ReportExporter.ToCsv(r);
        Assert.StartsWith("Section,Name,Path,Bytes", csv);
    }
}

public class PaymentSafetyTests
{
    [Fact]
    public async Task Owner_is_never_shown_a_purchase_window()
    {
        // Startup check hasn't run yet; the Store already lists the add-on as owned.
        var store = new FakeStore { Query = new(StoreQueryStatus.Succeeded, true), PurchaseStatus = StorePurchaseStatus.Succeeded };
        var service = new LicenseService(store);

        Assert.Equal(PurchaseOutcome.Unlocked, await service.PurchaseAsync());
        Assert.Equal(0, store.PurchaseCalls);
    }

    [Fact]
    public async Task Double_click_opens_only_one_purchase_window()
    {
        var hold = new TaskCompletionSource();
        var store = new FakeStore { PurchaseStatus = StorePurchaseStatus.Succeeded, ActivateOnPurchase = true, HoldPurchase = hold };
        var service = new LicenseService(store);

        var first = service.PurchaseAsync();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        var second = await service.PurchaseAsync();      // user clicks Buy again while the Store window is open
        hold.SetResult();

        Assert.Equal(PurchaseOutcome.AlreadyInProgress, second);
        Assert.Equal(PurchaseOutcome.Unlocked, await first);
        Assert.Equal(1, store.PurchaseCalls);
    }

    [Fact]
    public async Task Buying_again_after_unlock_does_not_contact_the_store()
    {
        var store = new FakeStore { PurchaseStatus = StorePurchaseStatus.Succeeded, ActivateOnPurchase = true };
        var service = new LicenseService(store);
        await service.PurchaseAsync();
        await service.PurchaseAsync();
        await service.PurchaseAsync();
        Assert.Equal(1, store.PurchaseCalls);
    }

    [Fact]
    public async Task After_a_cancel_the_user_can_try_again()
    {
        var store = new FakeStore { PurchaseStatus = StorePurchaseStatus.NotPurchased };
        var service = new LicenseService(store);
        Assert.Equal(PurchaseOutcome.Cancelled, await service.PurchaseAsync());

        store.PurchaseStatus = StorePurchaseStatus.Succeeded;
        store.ActivateOnPurchase = true;
        Assert.Equal(PurchaseOutcome.Unlocked, await service.PurchaseAsync());
        Assert.Equal(2, store.PurchaseCalls);
    }

    [Fact]
    public async Task Store_exception_during_purchase_releases_the_lock()
    {
        var store = new ThrowingPurchaseStore();
        var service = new LicenseService(store);
        Assert.Equal(PurchaseOutcome.StoreError, await service.PurchaseAsync());
        Assert.Equal(PurchaseOutcome.StoreError, await service.PurchaseAsync()); // not stuck "in progress"
    }

    [Fact]
    public void Nothing_on_disk_can_grant_premium()
    {
        // The only types that touch disk are settings and the database; neither carries licence state.
        var licenceWords = new[] { "premium", "licen", "purchase", "entitle", "tier", "unlock" };
        foreach (var type in new[] { typeof(Settings.AppSettings) })
        {
            foreach (var prop in type.GetProperties())
            {
                Assert.DoesNotContain(licenceWords, w => prop.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
            }
        }

        // LicenseService has no constructor input other than the Store gateway.
        var ctor = Assert.Single(typeof(LicenseService).GetConstructors());
        Assert.Equal([typeof(IStoreGateway)], ctor.GetParameters().Select(p => p.ParameterType));
    }

    private sealed class ThrowingPurchaseStore : IStoreGateway
    {
        public event EventHandler? LicensesChanged { add { } remove { } }

        public Task<StoreLicenseQuery> QueryLicenseAsync(CancellationToken cancellation) => Task.FromResult(new StoreLicenseQuery(StoreQueryStatus.Succeeded, false));

        public Task<StorePurchaseStatus> RequestPurchaseAsync() => throw new InvalidOperationException("Store crashed");

        public Task<StoreProductInfo?> GetPremiumProductAsync(CancellationToken cancellation) => Task.FromResult<StoreProductInfo?>(null);
    }
}
