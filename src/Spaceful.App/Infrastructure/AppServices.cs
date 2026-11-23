using Spaceful.App.Licensing;
using Spaceful.App.ViewModels;
using Spaceful.Core.Analysis;
using Spaceful.Core.Data;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.Duplicates;
using Spaceful.Core.FileSystem;
using Spaceful.Core.Formatting;
using Spaceful.Core.LargeFiles;
using Spaceful.Core.Licensing;
using Spaceful.Core.Operations;
using Spaceful.Core.Organisation;
using Spaceful.Core.Settings;

namespace Spaceful.App.Infrastructure;

/// <summary>
/// Composition root. Spaceful is small enough that explicit construction is clearer than a DI
/// container and avoids a dependency. Expensive services are created lazily so start-up stays fast.
/// </summary>
public sealed class AppServices
{
    private readonly Lazy<SpacefulDatabase> _database;
    private readonly Lazy<HistoryRepository> _history;
    private readonly Lazy<OrganisationExecutor> _organiser;

    public AppServices(Func<IntPtr> windowHandle)
    {
        AppPaths.EnsureCreated();
        WindowHandle = windowHandle;

        SettingsStore = new SettingsStore(AppPaths.SettingsPath);
        Settings = SettingsStore.Load();
        ByteSize.DefaultSystem = Settings.SizeUnits;

        Protected = ProtectedLocations.Default;
        FileOperations = new FileOperationService(new ShellRecycleBin(windowHandle), Protected);
        Analyzer = new StorageAnalyzer();
        Duplicates = new DuplicateFinder(Protected);
        LargeFiles = new LargeFileFinder(Protected);

        _database = new Lazy<SpacefulDatabase>(() => SpacefulDatabase.Open(AppPaths.DatabasePath));
        _history = new Lazy<HistoryRepository>(() => new HistoryRepository(_database.Value) { Enabled = Settings.RememberHistory });
        _organiser = new Lazy<OrganisationExecutor>(() => new OrganisationExecutor(_database.Value, Protected));

        StoreGateway = CreateStoreGateway(windowHandle);
        License = new LicenseService(StoreGateway);
    }

    public Func<IntPtr> WindowHandle { get; }

    public SettingsStore SettingsStore { get; }

    public AppSettings Settings { get; }

    public ProtectedLocations Protected { get; }

    public FileOperationService FileOperations { get; }

    public StorageAnalyzer Analyzer { get; }

    public DuplicateFinder Duplicates { get; }

    public LargeFileFinder LargeFiles { get; }

    public HistoryRepository History => _history.Value;

    public OrganisationExecutor Organiser => _organiser.Value;

    public SpacefulDatabase Database => _database.Value;

    public IStoreGateway StoreGateway { get; }

    public ILicenseService License { get; }

    /// <summary>True when this build can simulate Store responses (Debug, unpackaged only).</summary>
    public bool IsDevelopmentLicensing { get; private set; }

    // View models are app-lifetime singletons so scans keep running while the user navigates.
    public DashboardViewModel Dashboard => field ??= new DashboardViewModel(this);

    public ExplorerViewModel Explorer => field ??= new ExplorerViewModel(this);

    public AnalyzerViewModel AnalyzerPage => field ??= new AnalyzerViewModel(this);

    public DuplicatesViewModel DuplicatesPage => field ??= new DuplicatesViewModel(this);

    public LargeFilesViewModel LargeFilesPage => field ??= new LargeFilesViewModel(this);

    public OrganiseViewModel OrganisePage => field ??= new OrganiseViewModel(this);

    public void SaveSettings()
    {
        Settings.Sanitize();
        ByteSize.DefaultSystem = Settings.SizeUnits;
        if (_history.IsValueCreated)
        {
            _history.Value.Enabled = Settings.RememberHistory;
        }

        SettingsStore.Save(Settings);
    }

    private IStoreGateway CreateStoreGateway(Func<IntPtr> windowHandle)
    {
#if SPACEFUL_DEV_LICENSING
        if (!MicrosoftStoreGateway.HasPackageIdentity())
        {
            IsDevelopmentLicensing = true;
            Log.Info("licensing", "development simulator active (Debug build without package identity)");
            return new Licensing.Development.DevelopmentStoreGateway();
        }
#endif
        return new MicrosoftStoreGateway(windowHandle);
    }
}
