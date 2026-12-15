namespace WinFTP.Services;

// Koordinator global untuk menyerialisasi transfer (antar-batch maupun retry) yang mengarah ke path tujuan yang sama
public sealed class TransferTargetCoordinator
{
    private sealed class LockEntry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount;
    }

    private sealed class Lease(TransferTargetCoordinator owner, string key, LockEntry entry) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            owner.Release(key, entry);
        }
    }

    private readonly object _sync = new();
    private readonly Dictionary<string, LockEntry> _locks = new(StringComparer.Ordinal);

    public static string BuildDownloadKey(string localPath)
    {
        var full = Path.GetFullPath(localPath);
        return OperatingSystem.IsWindows()
            ? "download|" + full.ToUpperInvariant()
            : "download|" + full;
    }

    public static string BuildUploadKey(string sessionId, string remotePath)
        => $"upload|{sessionId}|{RemotePathHelper.Normalize(remotePath)}";

    public Task<IDisposable> AcquireDownloadTargetAsync(string localPath, CancellationToken ct = default)
        => AcquireKeyAsync(BuildDownloadKey(localPath), ct);

    public Task<IDisposable> AcquireUploadTargetAsync(string sessionId, string remotePath, CancellationToken ct = default)
        => AcquireKeyAsync(BuildUploadKey(sessionId, remotePath), ct);

    public bool IsDownloadTargetReserved(string localPath)
        => IsKeyReserved(BuildDownloadKey(localPath));

    public bool IsUploadTargetReserved(string sessionId, string remotePath)
        => IsKeyReserved(BuildUploadKey(sessionId, remotePath));

    private bool IsKeyReserved(string key)
    {
        lock (_sync)
        {
            return _locks.ContainsKey(key);
        }
    }

    private async Task<IDisposable> AcquireKeyAsync(string key, CancellationToken ct)
    {
        LockEntry entry;
        lock (_sync)
        {
            if (!_locks.TryGetValue(key, out entry!))
            {
                entry = new LockEntry();
                _locks[key] = entry;
            }
            entry.RefCount++;
        }

        try
        {
            await entry.Semaphore.WaitAsync(ct);
            return new Lease(this, key, entry);
        }
        catch
        {
            DecrementOnCancel(key, entry);
            throw;
        }
    }

    private void DecrementOnCancel(string key, LockEntry entry)
    {
        lock (_sync)
        {
            entry.RefCount--;
            if (entry.RefCount <= 0)
            {
                _locks.Remove(key);
                entry.Semaphore.Dispose();
            }
        }
    }

    private void Release(string key, LockEntry entry)
    {
        lock (_sync)
        {
            entry.Semaphore.Release();
            entry.RefCount--;
            if (entry.RefCount <= 0)
            {
                _locks.Remove(key);
                entry.Semaphore.Dispose();
            }
        }
    }
}
