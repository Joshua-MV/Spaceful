using Spaceful.App.Infrastructure;
using Spaceful.Core.Diagnostics;
using Spaceful.Core.Formatting;
using Spaceful.Core.Scanning;

namespace Spaceful.App.ViewModels;

/// <summary>
/// Shared scan lifecycle: start, progress, pause/resume, cancel and error reporting.
/// Scans run on a background thread; progress is marshalled back to the UI thread by
/// <see cref="Progress{T}"/>, which captures the UI synchronisation context.
/// </summary>
public abstract class ScanViewModelBase : ObservableObject
{
    private CancellationTokenSource? _cts;
    private PauseTokenSource? _pause;

    protected ScanViewModelBase(AppServices services) => Services = services;

    protected AppServices Services { get; }

    public bool IsScanning
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnScanningChanged();
            }
        }
    }

    /// <summary>Lets derived view models refresh properties that depend on <see cref="IsScanning"/>.</summary>
    protected virtual void OnScanningChanged()
    {
    }

    public bool IsPaused { get; private set => SetProperty(ref field, value); }

    public string PauseLabel => IsPaused ? "Resume" : "Pause";

    public string PauseGlyph => IsPaused ? "" : "";

    public string ProgressHeadline { get; protected set => SetProperty(ref field, value); } = string.Empty;

    public string ProgressDetail { get; protected set => SetProperty(ref field, value); } = string.Empty;

    public string ProgressPath { get; protected set => SetProperty(ref field, value); } = string.Empty;

    public double ProgressValue { get; protected set => SetProperty(ref field, value); }

    public bool ProgressIndeterminate { get; protected set => SetProperty(ref field, value); } = true;

    /// <summary>A user-facing error from the last scan, or empty.</summary>
    public string ErrorMessage { get; protected set => SetProperty(ref field, value); } = string.Empty;

    public bool HasError => ErrorMessage.Length > 0;

    public void TogglePause()
    {
        if (_pause is null)
        {
            return;
        }

        if (_pause.IsPaused)
        {
            _pause.Resume();
        }
        else
        {
            _pause.Pause();
        }

        IsPaused = _pause.IsPaused;
        OnPropertiesChanged(nameof(PauseLabel), nameof(PauseGlyph));
    }

    public void Cancel()
    {
        _pause?.Resume();
        _cts?.Cancel();
    }

    public void DismissError()
    {
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(HasError));
    }

    /// <summary>Runs a scan with progress, pause and cancellation. Returns default when cancelled or failed.</summary>
    protected async Task<T?> RunScanAsync<T>(string headline, Func<IProgress<ScanProgress>, PauseToken, CancellationToken, Task<T>> scan)
        where T : class
    {
        if (IsScanning)
        {
            return null;
        }

        _cts = new CancellationTokenSource();
        _pause = new PauseTokenSource();
        IsScanning = true;
        IsPaused = false;
        OnPropertiesChanged(nameof(PauseLabel), nameof(PauseGlyph));
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(HasError));
        ProgressHeadline = headline;
        ProgressDetail = "Starting…";
        ProgressPath = string.Empty;
        ProgressIndeterminate = true;
        ProgressValue = 0;

        var progress = new Progress<ScanProgress>(OnProgress);
        try
        {
            return await scan(progress, _pause.Token, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or DirectoryNotFoundException or IOException or UnauthorizedAccessException)
        {
            ErrorMessage = ex.Message;
            OnPropertyChanged(nameof(HasError));
            return null;
        }
        catch (Exception ex)
        {
            Log.Error(GetType().Name, ex);
            ErrorMessage = "The scan stopped unexpectedly. Nothing was changed on your PC.";
            OnPropertyChanged(nameof(HasError));
            return null;
        }
        finally
        {
            IsScanning = false;
            IsPaused = false;
            _pause.Dispose();
            _pause = null;
            _cts.Dispose();
            _cts = null;
        }
    }

    protected virtual void OnProgress(ScanProgress p)
    {
        ProgressPath = p.CurrentPath ?? string.Empty;
        switch (p.Phase)
        {
            case ScanPhase.Hashing:
                ProgressDetail = $"Comparing contents · {Fmt.Files(p.FilesScanned)} examined";
                SetFraction(p.TotalWork > 0 ? (double)p.ProcessedWork / p.TotalWork : null);
                break;
            case ScanPhase.ComparingSizes:
                ProgressDetail = $"Comparing sizes of {Fmt.Files(p.FilesScanned)}";
                SetFraction(null);
                break;
            case ScanPhase.Finishing:
                ProgressDetail = "Finishing up…";
                ProgressPath = string.Empty;
                break;
            default:
                ProgressDetail = $"{Fmt.Files(p.FilesScanned)} · {Fmt.Folders(p.FoldersScanned)} · {ByteSize.Format(p.BytesScanned)}";
                break;
        }
    }

    protected void SetFraction(double? fraction)
    {
        if (fraction is null)
        {
            ProgressIndeterminate = true;
            return;
        }

        ProgressIndeterminate = false;
        ProgressValue = Math.Clamp(fraction.Value * 100, 0, 100);
    }

    protected bool IsPremium => Services.License.Current.IsPremium;
}
