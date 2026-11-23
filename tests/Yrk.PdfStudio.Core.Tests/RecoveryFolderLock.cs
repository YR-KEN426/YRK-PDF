namespace Yrk.PdfStudio.Core.Tests;

// Preserve WPF/security collections while serializing process-wide recovery overrides.
internal sealed class RecoveryFolderLock : IDisposable
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private RecoveryFolderLock() { }

    internal static RecoveryFolderLock Enter()
    {
        Gate.Wait();
        return new();
    }

    internal static async Task<RecoveryFolderLock> EnterAsync()
    {
        await Gate.WaitAsync();
        return new();
    }

    public void Dispose() => Gate.Release();
}
