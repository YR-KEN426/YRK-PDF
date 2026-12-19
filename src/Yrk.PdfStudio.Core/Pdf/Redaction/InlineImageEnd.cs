using System.IO.Compression;
using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Pdf.Redaction;

/// <summary>Finds the first complete encoded stream, without interpreting its bytes as PDF tokens.</summary>
internal static class InlineImageEnd
{
    private const int MaxEncodedBytes = 16 * 1024 * 1024;
    private const int MaxDecodedBytes = 64 * 1024 * 1024;

    public static int? Find(byte[] content, int start, string filter, CosObject? parameters)
    {
        var data = content.AsSpan(start, Math.Min(content.Length - start, MaxEncodedBytes));
        var length = filter switch
        {
            "AHx" or "ASCIIHexDecode" => AsciiEnd(data, ">"u8),
            "A85" or "ASCII85Decode" => AsciiEnd(data, "~>"u8),
            "RL" or "RunLengthDecode" => RunLengthEnd(data),
            "Fl" or "FlateDecode" => FlateEnd(content, start, data.Length),
            "LZW" or "LZWDecode" => LzwEnd(data, parameters),
            "DCT" or "DCTDecode" => JpegEnd(data),
            _ => null,
        };
        return length is { } n ? start + n : null;
    }

    private static int? AsciiEnd(ReadOnlySpan<byte> data, ReadOnlySpan<byte> marker)
    {
        // Like the COS ASCII decoders, tolerate ignored characters up to the explicit EOD.
        var index = data.IndexOf(marker[0]);
        return index >= 0 && data[index..].StartsWith(marker) ? index + marker.Length : null;
    }

    private static int? RunLengthEnd(ReadOnlySpan<byte> data)
    {
        var position = 0;
        var decoded = 0;
        while (position < data.Length)
        {
            var header = data[position++];
            if (header == 128) return position;
            var count = header < 128 ? header + 1 : 257 - header;
            position += header < 128 ? count : 1;
            decoded += count;
            if (decoded > MaxDecodedBytes) return null;
        }
        return null;
    }

    private static int? FlateEnd(byte[] content, int start, int length)
    {
        // ZLibStream normally buffers ahead and may silently accept a truncated input.
        // Feed one byte at a time and throw on exhaustion to prove the checksum and exact end.
        using var input = new StrictInput(content, start, length);
        using var inflater = new ZLibStream(input, CompressionMode.Decompress);
        Span<byte> buffer = stackalloc byte[8192];
        var decoded = 0;
        try
        {
            int count;
            while ((count = inflater.Read(buffer)) != 0)
            {
                decoded += count;
                if (decoded > MaxDecodedBytes) return null;
            }
            return (int)input.Position;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return null;
        }
    }

    private static int? LzwEnd(ReadOnlySpan<byte> data, CosObject? parameters)
    {
        if (parameters is not (null or CosNull or CosDictionary)) return null;
        var earlyChange = (parameters as CosDictionary)?["EarlyChange"];
        if (earlyChange is not (null or CosInteger { Value: 0 or 1 })) return null;
        var early = (int)((earlyChange as CosInteger)?.Value ?? 1);
        // Only dictionary entry lengths are required to validate the codes and bound expansion.
        Span<int> lengths = stackalloc int[4096];
        lengths[..256].Fill(1);
        var next = 258;
        var width = 9;
        var previousLength = 0;
        var decoded = 0;
        var bits = 0;
        var bitBuffer = 0;
        for (var i = 0; i < data.Length; i++)
        {
            bitBuffer = (bitBuffer << 8) | data[i];
            bits += 8;
            while (bits >= width)
            {
                bits -= width;
                var code = (bitBuffer >> bits) & ((1 << width) - 1);
                if (code == 257) return i + 1;
                if (code == 256)
                {
                    next = 258;
                    width = 9;
                    previousLength = 0;
                    continue;
                }

                var entryLength = code < next ? lengths[code]
                    : code == next && previousLength > 0 && next < 4096 ? previousLength + 1 : 0;
                if (entryLength == 0) return null;
                decoded += entryLength;
                if (decoded > MaxDecodedBytes) return null;
                if (previousLength > 0 && next < 4096)
                {
                    lengths[next++] = previousLength + 1;
                    if (width < 12 && next >= (1 << width) - early) width++;
                }
                previousLength = entryLength;
            }
        }
        return null;
    }

    private static int? JpegEnd(ReadOnlySpan<byte> data)
    {
        if (!data.StartsWith(new byte[] { 0xff, 0xd8 })) return null;
        var position = 2;
        var inScan = false;
        while (position < data.Length)
        {
            if (data[position++] != 0xff)
            {
                if (!inScan) return null;
                continue;
            }

            while (position < data.Length && data[position] == 0xff) position++;
            if (position >= data.Length) return null;
            var marker = data[position++];
            if (inScan && (marker == 0 || marker is >= 0xd0 and <= 0xd7)) continue;
            if (marker == 0xd9) return position;
            if (marker is 0 or 0xd8 or >= 0xd0 and <= 0xd7) return null;
            if (marker == 1) continue; // TEM has no segment length.
            if (data.Length - position < 2) return null;
            var length = (data[position] << 8) | data[position + 1];
            if (length < 2 || length > data.Length - position) return null;
            position += length;
            inScan = marker == 0xda;
        }
        return null;
    }

    private sealed class StrictInput(byte[] data, int start, int length) : Stream
    {
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty) return 0;
            if (_position == length) throw new EndOfStreamException();
            buffer[0] = data[start + _position++];
            return 1;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
