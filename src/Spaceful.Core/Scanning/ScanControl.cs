using System.Diagnostics;

namespace Spaceful.Core.Scanning;

/// <summary>Lets the UI pause and resume a running scan. Pausing blocks the scan thread between directories or chunks.</summary>
public sealed class PauseTokenSource : IDisposable
{
    private readonly ManualResetEventSlim _running = new(initialState: true);

    public bool IsPaused => !_running.IsSet;

    public PauseToken Token => new(this);

    public void Pause() => _running.Reset();

    public void Resume() => _running.Set();

    internal void Wait(CancellationToken cancellation) => _running.Wait(cancellation);

    public void Dispose() => _running.Dispose();
}

public readonly struct PauseToken
{
    private readonly PauseTokenSource? _source;

    internal PauseToken(PauseTokenSource source) => _source = source;

    public static PauseToken None => default;

    /// <summary>Blocks while paused. Throws <see cref="OperationCanceledException"/> if cancelled while waiting.</summary>
    public void WaitIfPaused(CancellationToken cancellation)
    {
        if (_source is { IsPaused: true })
        {
            _source.Wait(cancellation);
        }
    }
}

public enum ScanPhase
{
    Enumerating,
    ComparingSizes,
    Hashing,
    Finishing,
}

/// <summary>Immutable progress snapshot delivered to the UI.</summary>
public sealed record ScanProgress(
    ScanPhase Phase,
    long FilesScanned,
    long FoldersScanned,
    long BytesScanned,
    string? CurrentPath,
    long ProcessedWork = 0,
    long TotalWork = 0);

/// <summary>Limits progress callbacks so the UI thread is never flooded.</summary>
internal sealed class ProgressThrottle
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly long _intervalTicks;
    private long _last = long.MinValue;

    public ProgressThrottle(TimeSpan interval) => _intervalTicks = (long)(interval.TotalSeconds * Stopwatch.Frequency);

    public bool ShouldReport()
    {
        long now = _watch.ElapsedTicks;
        if (_last != long.MinValue && now - _last < _intervalTicks)
        {
            return false;
        }

        _last = now;
        return true;
    }
}

/// <summary>
/// Runs long scans on a dedicated below-normal-priority thread with a large stack, keeping the
/// thread pool and UI thread free and leaving foreground apps responsive.
/// </summary>
public static class BackgroundWork
{
    public static Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellation)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(
            () =>
            {
                try
                {
                    tcs.TrySetResult(work());
                }
                catch (OperationCanceledException)
                {
                    tcs.TrySetCanceled(cancellation);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            },
            maxStackSize: 16 * 1024 * 1024)
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "Spaceful background scan",
        };
        thread.Start();
        return tcs.Task;
    }
}
