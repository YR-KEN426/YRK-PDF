using System.IO;
using Yrk.PdfStudio.Core.Pdf.Pdfium;

namespace Yrk.PdfStudio.App.Services;

/// <summary>Publishes a complete file from a temporary file in the same folder.</summary>
internal static class AtomicFileWriter
{
    public static Task<string> WriteAsync(string path, byte[] bytes, bool overwrite,
        Func<string>? retryTarget = null, CancellationToken cancellationToken = default) =>
        WriteAsync(path, temp => PdfTemporaryFiles.WriteDurableAsync(temp, bytes, cancellationToken),
            overwrite, retryTarget, cancellationToken);

    public static Task WriteAsync(string path, Action<Stream> write, bool overwrite,
        CancellationToken cancellationToken = default) =>
        WriteAsync(path, temp => Task.Run(() =>
        {
            using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            write(stream);
            stream.Flush(flushToDisk: true);
        }, cancellationToken), overwrite, retryTarget: null, cancellationToken);

    private static async Task<string> WriteAsync(string path, Func<string, Task> write, bool overwrite,
        Func<string>? retryTarget, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temp = Path.Combine(folder, $"~{Guid.NewGuid():N}.yrk-writing");
        try
        {
            await write(temp).ConfigureAwait(false);
            const int maxPublishAttempts = 20;
            for (var attempt = 1; ; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    File.Move(temp, path, overwrite);
                    return path;
                }
                catch (IOException ex) when (!overwrite && retryTarget is not null && attempt < maxPublishAttempts
                    && (ex.HResult is unchecked((int)0x80070050) or unchecked((int)0x800700B7)))
                {
                    // Another writer claimed the name. Publish the same staged file under a new one.
                    path = retryTarget();
                }
            }
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep the original write or move exception.
            }
        }
    }
}
