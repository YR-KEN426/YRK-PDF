using Velopack;
using Velopack.Logging;
using Velopack.Sources;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class VerifiedUpdateSourceSizeTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "package-size-" + Guid.NewGuid().ToString("N"))).FullName;
    private string Partial => Path.Combine(_root, "package.nupkg.partial");

    [Fact]
    public async Task Oversized_manifest_is_rejected_before_calling_the_source()
    {
        var fake = new FakeSource();
        var source = new VerifiedUpdateSource(fake, "YRK.EasyPdf", null, (_, _, _) => Task.FromResult("unused"));
        var asset = new VelopackAsset { PackageId = "YRK.EasyPdf", Version = SemanticVersion.Parse("1.2.5"), FileName = "package.nupkg", Size = VerifiedUpdateSource.MaximumPackageBytes + 1 };
        var error = await Assert.ThrowsAsync<UpdateVerificationException>(() => source.DownloadReleaseEntry(new NullVelopackLogger(), asset, Partial, _ => { }, default));
        Assert.Equal(0, fake.Downloads);
        Assert.Equal(ErrorCatalog.UpdatePackageSize, MainViewModel.UpdateVerificationError(error));
        Assert.False(File.Exists(Partial));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Oversized_declaration_is_rejected_without_reading_stream(bool manifest)
    {
        using var input = new GeneratedStream();
        var tooLarge = VerifiedUpdateSource.MaximumPackageBytes + 1;
        await Assert.ThrowsAsync<UpdateVerificationException>(() => VerifiedUpdateSource.CopyPackageAsync(input,
            tooLarge, manifest ? tooLarge : 16, Partial, _ => { }, default));
        Assert.Equal(0, input.BytesRead);
        Assert.False(File.Exists(Partial));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(536870912)]
    public async Task Lying_stream_is_cut_off_at_first_byte_over_bound_and_partial_is_deleted(long limit)
    {
        using var input = new GeneratedStream();
        var error = await Assert.ThrowsAsync<UpdateVerificationException>(() => VerifiedUpdateSource.CopyPackageAsync(input,
            limit, limit, Partial, _ => { }, default));
        Assert.Equal(limit + 1, input.BytesRead);
        Assert.True(error.SizeExceeded);
        Assert.False(File.Exists(Partial));
    }

    [Fact]
    public async Task Normal_stream_is_written_unchanged()
    {
        using var input = new MemoryStream([1, 2, 3, 4]);
        await VerifiedUpdateSource.CopyPackageAsync(input, 4, 4, Partial, _ => { }, default);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(Partial));
    }

    private sealed class GeneratedStream : Stream
    {
        public long BytesRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) { BytesRead += count; return count; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { BytesRead += buffer.Length; return ValueTask.FromResult(buffer.Length); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FakeSource : IUpdateSource
    {
        public int Downloads { get; private set; }
        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) => Task.FromResult(new VelopackAssetFeed());
        public Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken)
        { Downloads++; throw new InvalidOperationException("Must not read package bytes."); }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
