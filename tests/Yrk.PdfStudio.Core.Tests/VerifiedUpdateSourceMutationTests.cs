using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;
using Yrk.PdfStudio.App.Services;
using Yrk.PdfStudio.Core.Security;

namespace Yrk.PdfStudio.Core.Tests;

public sealed class VerifiedUpdateSourceMutationTests : IDisposable
{
    private const string Id = "YRK.EasyPdf";
    private const string Version = "1.1.0";
    private const string Name = Id + "-" + Version + "-full.nupkg";
    private readonly string _root = Directory.CreateDirectory(Path.Combine(PrivateTempDirectory.Path, "update-mutation-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly IVelopackLogger Log = new NullVelopackLogger();
    private string Package => Path.Combine(_root, Name);
    private static VelopackAsset Asset => new() { PackageId = Id, Version = SemanticVersion.Parse(Version), FileName = Name, Type = VelopackAssetType.Full };
    private static readonly Func<Stream, CancellationToken, Task<string>> ReadSignature = typeof(VerifiedUpdateSource)
        .GetMethod("ReadBoundedSignatureAsync", BindingFlags.NonPublic | BindingFlags.Static)!
        .CreateDelegate<Func<Stream, CancellationToken, Task<string>>>();
    private static readonly Func<string, Func<string, string, CancellationToken, Task<string>>> SignatureReader = typeof(VerifiedUpdateSource)
        .GetMethod("CreateSignatureReader", BindingFlags.NonPublic | BindingFlags.Static)!
        .CreateDelegate<Func<string, Func<string, string, CancellationToken, Task<string>>>>();

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("/absolute")]
    [InlineData("folder/file")]
    [InlineData("folder\\file")]
    [InlineData(":bad")]
    [InlineData("?bad")]
    [InlineData("a..b")]
    [InlineData("bad.")]
    [InlineData("bad ")]
    public void Invalid_names_are_rejected_even_when_only_one_filename_rule_fails(string name)
    {
        Assert.False(VerifiedUpdateSource.IsPlainFileName(name));
        Assert.Throws<ArgumentException>(() => new VerifiedUpdateSource(new Source(), name, null, _root));
        Assert.Throws<UpdateVerificationException>(() => VerifiedUpdateSource.GetPackagePath(_root, Asset with { FileName = name }));
    }

    [Fact]
    public void Package_path_accepts_trailing_directory_separator_and_keeps_identity()
    {
        Assert.Equal(Package, VerifiedUpdateSource.GetPackagePath(_root + Path.DirectorySeparatorChar, Asset));
        Assert.True(VerifiedUpdateSource.IsPlainFileName(Name));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(4096, false)]
    [InlineData(4097, false)]
    [InlineData(0, true)]
    [InlineData(4096, true)]
    [InlineData(4097, true)]
    public async Task Signature_reader_bounds_both_seekable_and_chunked_streams(int length, bool chunked)
    {
        using Stream stream = chunked ? new Chunks(Encoding.UTF8.GetBytes(new string('x', length))) : new MemoryStream(Encoding.UTF8.GetBytes(new string('x', length)));
        if (length <= 4096) Assert.Equal(new string('x', length), await ReadSignature(stream, CancellationToken.None));
        else await Assert.ThrowsAsync<InvalidDataException>(() => ReadSignature(stream, CancellationToken.None));
    }

    [Fact]
    public async Task Signature_reader_removes_BOM_and_preserves_UTF8_across_chunks()
    {
        using var stream = new Chunks(Encoding.UTF8.GetBytes("\uFEFFกขค"));
        Assert.Equal("กขค", await ReadSignature(stream, CancellationToken.None));
    }

    [Fact]
    public async Task Local_signature_reader_trims_feed_separator_and_rejects_unsafe_name()
    {
        var name = UpdateSignature.FileName(Id, Version);
        File.WriteAllText(Path.Combine(_root, name), "signature", new UTF8Encoding(false));
        var reader = SignatureReader(_root + "\\");
        Assert.Equal("signature", await reader(name, Version, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() => reader("../" + name, Version, CancellationToken.None));
    }

    [Fact]
    public async Task Verified_cache_survives_signature_removal_but_rejects_changed_package_bytes()
    {
        File.WriteAllText(Package, "verified package bytes");
        var asset = Asset with { Size = new FileInfo(Package).Length };
        var signature = UpdateSignature.Sign(_key, Id, Version, Name, UpdateSignature.Sha256Hex(Package));
        var reads = 0;
        var inner = new Source();
        var source = new VerifiedUpdateSource(inner, Id, _key.ExportSubjectPublicKeyInfoPem(), (name, version, token) =>
        {
            Assert.Equal(UpdateSignature.FileName(Id, Version), name);
            Assert.Equal(Version, version);
            Assert.False(token.IsCancellationRequested);
            reads++;
            return Task.FromResult(signature);
        });
        await source.VerifyFileAsync(asset, Package, CancellationToken.None);
        await source.VerifyCachedAsync(asset, Package, CancellationToken.None);
        Assert.Equal(1, reads);
        Assert.True(File.Exists(Package));
        File.AppendAllText(Package, "tampered");
        var error = await Assert.ThrowsAsync<UpdateVerificationException>(() => source.VerifyCachedAsync(asset, Package, CancellationToken.None));
        Assert.False(error.DeleteFailed);
        Assert.False(File.Exists(Package));
    }

    [Theory]
    [InlineData("uncached")]
    [InlineData("missing-key")]
    [InlineData("oversized-utf8")]
    [InlineData("canceled")]
    [InlineData("bad-signature")]
    public async Task Rejection_removes_package_for_each_verification_failure(string failure)
    {
        File.WriteAllText(Package, "untrusted");
        var asset = Asset with { Size = new FileInfo(Package).Length };
        var inner = new Source();
        var source = new VerifiedUpdateSource(inner, Id, failure == "missing-key" ? " " : _key.ExportSubjectPublicKeyInfoPem(),
            (_, _, _) => Task.FromResult(failure == "oversized-utf8" ? new string('ก', 1366) : "invalid"));
        using var cancellation = new CancellationTokenSource();
        if (failure == "canceled") cancellation.Cancel();
        await Assert.ThrowsAsync<UpdateVerificationException>(() => failure == "uncached"
            ? source.VerifyCachedAsync(asset, Package, cancellation.Token)
            : source.VerifyFileAsync(asset, Package, cancellation.Token));
        Assert.False(File.Exists(Package));
    }

    [Fact]
    public async Task Failed_delete_reports_failure_and_retains_both_causes()
    {
        Directory.CreateDirectory(Package);
        var source = new VerifiedUpdateSource(new Source(), Id, null, _root);
        var error = await Assert.ThrowsAsync<UpdateVerificationException>(() => source.VerifyFileAsync(Asset, Package, CancellationToken.None));
        Assert.True(error.DeleteFailed);
        Assert.Equal(2, Assert.IsType<AggregateException>(error.InnerException).InnerExceptions.Count);
    }

    [Fact]
    public async Task Feed_filters_each_invalid_identity_and_download_rejects_before_calling_inner()
    {
        var inner = new Source
        {
            Assets = [Asset, Asset with { PackageId = "other" }, Asset with { FileName = "../bad" }, Asset with { Version = null! }]
        };
        var source = new VerifiedUpdateSource(inner, Id, null, _root);
        var feed = await source.GetReleaseFeed(Log, Id, "win");
        Assert.Equal(Asset, Assert.Single(feed.Assets));
        foreach (var asset in inner.Assets.Skip(1))
        {
            File.WriteAllText(Package, "untrusted");
            await Assert.ThrowsAsync<UpdateVerificationException>(() => source.DownloadReleaseEntry(Log, asset, Package, _ => { }, CancellationToken.None));
            Assert.False(File.Exists(Package));
        }
        Assert.Equal(0, inner.Downloads);
    }

    private sealed class Source : IUpdateSource
    {
        public VelopackAsset[] Assets { get; init; } = [];
        public int Downloads { get; private set; }
        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel,
            Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) => Task.FromResult(new VelopackAssetFeed { Assets = Assets });
        public Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile,
            Action<int> progress, CancellationToken cancelToken)
        {
            Downloads++;
            throw new IOException("simulated download failure");
        }
    }

    private sealed class Chunks(byte[] bytes) : Stream
    {
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_position == bytes.Length) return ValueTask.FromResult(0);
            buffer.Span[0] = bytes[_position++];
            return ValueTask.FromResult(1);
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_root, true);
    }
}
