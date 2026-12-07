namespace DiskScout;

/// <summary>
/// Ctrl+C handling: the first press during a scan stops the scan, and the app shows what was
/// scanned so far. Any other press (at the drill-down prompt, or a second press) exits as usual.
/// The app owns this token rather than using System.CommandLine's, which would swallow every Ctrl+C.
/// </summary>
public sealed class ScanCancellation : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private int _scanning;

    public CancellationToken Token => _cts.Token;

    public bool IsCancellationRequested => _cts.IsCancellationRequested;

    /// <summary>True while a scan runs, so Ctrl+C stops the scan instead of the process.</summary>
    public bool Scanning
    {
        get => Volatile.Read(ref _scanning) == 1;
        set => Volatile.Write(ref _scanning, value ? 1 : 0);
    }

    /// <summary>
    /// Called on Ctrl+C. Returns true when it stopped a running scan, so the process keeps going;
    /// false means the press should end the process.
    /// </summary>
    public bool TryCancelScan()
    {
        if (!Scanning || _cts.IsCancellationRequested)
            return false;

        _cts.Cancel();
        return true;
    }

    public void Dispose() => _cts.Dispose();
}
