using System.Security.Cryptography;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.App.ViewModels;
using Yrk.PdfStudio.Core.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class VerifiedUpdateSourceSizeTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "package-size-" + Guid.NewGuid().ToString("N"))).FullName;
    private string Partial => Path.Combine(_root, "package.nupkg.partial");
    private static VelopackAsset Asset(long size) => new()
    {
        PackageId = "YRK.EasyPdf", Version = SemanticVersion.Parse("1.2.5"), FileName = "package.nupkg", Size = size
    };

    [Fact]
    public async Task Oversized_manifest_is_rejected_before_calling_the_source()
    {
        var fake = new FakeSource(4);
        var source = new VerifiedUpdateSource(fake, "YRK.EasyPdf", null, _root);
        var error = await Assert.ThrowsAsync<UpdateVerificationException>(() => source.DownloadReleaseEntry(
            new NullVelopackLogger(), Asset(VerifiedUpdateSource.MaximumPackageBytes + 1), Partial, _ => { }, default));
        Assert.Equal(0, fake.Downloads);
        Assert.True(error.SizeExceeded);
        Assert.Equal(ErrorCatalog.UpdatePackageSize, MainViewModel.UpdateVerificationError(error));
        Assert.False(File.Exists(Partial));
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(3, 4)]
    [InlineData(536870913, 536870912)]
    public async Task Inner_download_with_wrong_length_is_rejected_and_deleted(long downloadedSize, long manifestSize)
    {
        var fake = new FakeSource(downloadedSize);
        var source = new VerifiedUpdateSource(fake, "YRK.EasyPdf", null, _root);

        var error = await Assert.ThrowsAsync<UpdateVerificationException>(() => source.DownloadReleaseEntry(
            new NullVelopackLogger(), Asset(manifestSize), Partial, _ => { }, default));

        Assert.Equal(1, fake.Downloads);
        Assert.True(error.SizeExceeded);
        Assert.False(error.DeleteFailed);
        Assert.Equal(ErrorCatalog.UpdatePackageSize, MainViewModel.UpdateVerificationError(error));
        Assert.False(File.Exists(Partial));
    }

    [Fact]
    public async Task Inner_download_with_matching_size_and_valid_signature_passes()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var asset = Asset(4);
        var signedFile = Path.Combine(_root, "signed-package");
        File.WriteAllBytes(signedFile, new byte[4]);
        File.WriteAllText(Path.Combine(_root, UpdateSignature.FileName(asset.PackageId, asset.Version.ToString())),
            UpdateSignature.Sign(key, asset.PackageId, asset.Version.ToString(), asset.FileName, UpdateSignature.Sha256Hex(signedFile)));
        var fake = new FakeSource(4);
        var source = new VerifiedUpdateSource(fake, asset.PackageId, key.ExportSubjectPublicKeyInfoPem(), _root);

        await source.DownloadReleaseEntry(new NullVelopackLogger(), asset, Partial, _ => { }, default);

        Assert.Equal(1, fake.Downloads);
        Assert.Equal(File.ReadAllBytes(signedFile), File.ReadAllBytes(Partial));
    }

    private sealed class FakeSource(long downloadedSize) : IUpdateSource
    {
        public int Downloads { get; private set; }
        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) => Task.FromResult(new VelopackAssetFeed());
        public Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken)
        {
            Downloads++;
            using var output = File.Create(localFile);
            output.SetLength(downloadedSize);
            return Task.CompletedTask;
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
