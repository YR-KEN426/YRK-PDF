using System.Runtime.InteropServices;
using System.Globalization;
using System.Buffers.Binary;
using Yrk.PdfStudio.Core.Pdf.Cos;

namespace Yrk.PdfStudio.Core.Pdf.Pdfium;

/// <summary>File input and output helpers for PDFium. Everything here runs on the worker thread.</summary>
internal static class PdfiumIo
{
    /// <summary>Writes a document into memory (for a rendering copy, for example).</summary>
    public static byte[] WriteToBytes(IntPtr document, uint flags)
    {
        using var output = new MemoryStream();
        WriteTo(document, output, flags);
        var bytes = output.ToArray();
        return flags == PdfiumNative.FPDF_INCREMENTAL ? RepairIncrementalXrefTail(bytes) : bytes;
    }

    /// <summary>Writes a document to a new file (fails if it exists). A partial file is deleted on failure.</summary>
    public static void Write(IntPtr document, string path, uint flags)
    {
        var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var saved = false;
        try
        {
            WriteTo(document, output, flags);
            if (flags == PdfiumNative.FPDF_INCREMENTAL) RepairFileTail(output);
            output.Flush(flushToDisk: true);
            saved = true;
        }
        finally
        {
            output.Dispose();
            if (!saved)
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>Repairs PDFium's incomplete final incremental xref stream.</summary>
    internal static byte[] RepairIncrementalXrefTail(byte[] bytes) => RepairIncrementalXrefTail(bytes, 0);

    private static void RepairFileTail(FileStream file)
    {
        // The terminal startxref and EOF fit here. Read the xref object itself only if needed,
        // so saving a large PDF to disk still does not require buffering the whole document.
        Span<byte> ending = stackalloc byte[(int)Math.Min(file.Length, 128)];
        file.Position = file.Length - ending.Length;
        file.ReadExactly(ending);
        if (!TryTailOffset(ending, out var offset, out var marker)
            || offset <= 0 || offset >= file.Length - ending.Length + marker
            || file.Length - offset > int.MaxValue) return;
        file.Position = offset;
        var tail = new byte[(int)(file.Length - offset)];
        file.ReadExactly(tail);
        var repaired = RepairIncrementalXrefTail(tail, offset);
        if (ReferenceEquals(tail, repaired)) return;
        file.Position = offset;
        file.Write(repaired);
        file.SetLength(file.Position);
    }

    private static bool TryTailOffset(ReadOnlySpan<byte> span, out long offset, out int marker)
    {
        offset = 0;
        marker = span.LastIndexOf("startxref\r\n"u8);
        if (marker < 0 || marker + "startxref\r\n".Length >= span.Length - "\r\n%%EOF\r\n".Length
            || !span.EndsWith("\r\n%%EOF\r\n"u8)) return false;
        var number = span[(marker + "startxref\r\n".Length)..^"\r\n%%EOF\r\n".Length];
        return long.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out offset);
    }

    private static byte[] RepairIncrementalXrefTail(byte[] bytes, long baseOffset)
    {
        var span = bytes.AsSpan();
        if (!TryTailOffset(span, out var offset, out var marker) || offset <= 0 || offset < baseOffset
            || offset - baseOffset >= marker) return bytes;

        try
        {
            var parser = new CosParser(bytes) { Position = (int)(offset - baseOffset) };
            var objectNumber = parser.ReadInteger();
            parser.SkipWhitespace();
            var generation = parser.ReadInteger();
            parser.ExpectKeyword("obj");
            parser.SkipWhitespace();
            var dictionaryStart = parser.Position;
            if (parser.ParseObject() is not CosDictionary dictionary || dictionary.HasDuplicateKeys
                || dictionary["Type"] is not null || dictionary["Root"] is not CosReference
                || dictionary["Prev"] is not CosInteger { Value: > 0 } previous || previous.Value >= offset
                || dictionary["Size"] is not CosInteger { Value: > 0 }
                || dictionary["W"] is not CosArray { Count: 3 } || dictionary["Index"] is not CosArray
                || dictionary["Length"] is not CosInteger { Value: >= 0 } length) return bytes;

            parser.SkipWhitespace();
            var streamStart = parser.Position;
            if (!span[streamStart..].StartsWith("stream\r\n"u8)
                || span[dictionaryStart..streamStart].IndexOf("/Type"u8) >= 0) return bytes;
            var dataStart = streamStart + "stream\r\n".Length;
            if (length.Value > marker - dataStart) return bytes;
            var dataEnd = dataStart + (int)length.Value;
            if (!span[dataEnd..marker].SequenceEqual("\r\nendstream\r\n"u8)) return bytes;

            using var output = new MemoryStream(bytes.Length + 20);
            if (generation == 0 && CanAppendXrefEntry(dictionary, objectNumber, offset, length.Value))
            {
                var index = (CosArray)dictionary["Index"]!;
                index.Items.Add(new CosInteger(objectNumber));
                index.Items.Add(new CosInteger(1));
                dictionary["Type"] = new CosName("XRef");
                dictionary["Length"] = new CosInteger(length.Value + 5);
                output.Write(span[..dictionaryStart]);
                new CosWriter(output).Write(dictionary);
                output.Write("stream\r\n"u8);
                output.Write(span[dataStart..dataEnd]);
                Span<byte> row = stackalloc byte[5];
                BinaryPrimitives.WriteUInt32BigEndian(row, (uint)offset);
                row[4] = 0;
                output.Write(row);
                output.Write(span[dataEnd..marker]);
            }
            else
            {
                output.Write(span[..(dictionaryStart + 2)]);
                output.Write("/Type/XRef "u8);
                output.Write(span[(dictionaryStart + 2)..marker]);
            }
            output.Write("endobj\r\n"u8);
            output.Write(span[marker..]);
            return output.ToArray();
        }
        catch (PdfException)
        {
            return bytes;
        }
    }

    private static bool CanAppendXrefEntry(CosDictionary dictionary, long objectNumber, long offset, long length)
    {
        if (dictionary["Filter"] is not null || dictionary["DecodeParms"] is not null
            || dictionary["W"] is not CosArray { Count: 3 } widths
            || widths[0] is not CosInteger { Value: 0 } || widths[1] is not CosInteger { Value: 4 }
            || widths[2] is not CosInteger { Value: 1 } || offset > uint.MaxValue || objectNumber <= 0
            || dictionary["Index"] is not CosArray index || index.Count % 2 != 0
            || dictionary["Size"] is not CosInteger size || objectNumber >= size.Value) return false;

        long rows = 0;
        long end = 0;
        for (var i = 0; i < index.Count; i += 2)
        {
            if (index[i] is not CosInteger first || index[i + 1] is not CosInteger { Value: > 0 } count
                || first.Value < end || first.Value > objectNumber || count.Value > objectNumber - first.Value
                || count.Value > length / 5 - rows) return false;
            end = first.Value + count.Value;
            rows += count.Value;
        }
        return rows * 5 == length;
    }

    private static unsafe void WriteTo(IntPtr document, Stream output, uint flags)
    {
        Exception? writeError = null;
        PdfiumNative.WriteBlockCallback write = (_, data, size) =>
        {
            try
            {
                output.Write(new ReadOnlySpan<byte>((void*)data, checked((int)size)));
                return 1;
            }
            catch (Exception ex)
            {
                writeError = ex;
                return 0; // Never let exceptions cross into native code.
            }
        };

        var fileWrite = Marshal.AllocHGlobal(Marshal.SizeOf<PdfiumNative.FPDF_FILEWRITE>());
        try
        {
            Marshal.StructureToPtr(
                new PdfiumNative.FPDF_FILEWRITE { version = 1, WriteBlock = Marshal.GetFunctionPointerForDelegate(write) },
                fileWrite,
                fDeleteOld: false);

            if (PdfiumNative.FPDF_SaveAsCopy(document, fileWrite, flags) == 0 || writeError is not null)
            {
                throw writeError is IOException io
                    ? (Exception)io
                    : new PdfException("The document could not be saved.", writeError ?? new IOException("PDFium reported a save failure."));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(fileWrite);
            GC.KeepAlive(write);
        }
    }

    /// <summary>Writes to a temporary file next to <paramref name="path"/>, then replaces it in one step.</summary>
    public static void WriteReplacing(IntPtr document, string path, uint flags)
    {
        var fullPath = Path.GetFullPath(path);
        var temp = Path.Combine(Path.GetDirectoryName(fullPath)!, $"~{Path.GetFileNameWithoutExtension(fullPath)}.{Guid.NewGuid():N}.yrk-saving");
        Write(document, temp, flags);
        try
        {
            File.Move(temp, fullPath, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>
    /// A FPDF_FILEACCESS over an in-memory buffer (used to hand JPEG data to PDFium).
    /// Keep the instance alive for as long as PDFium may read from it.
    /// </summary>
    public sealed class MemoryFileAccess : IDisposable
    {
        private readonly byte[] _data;
        private readonly PdfiumNative.GetBlockCallback _getBlock;

        public MemoryFileAccess(byte[] data)
        {
            _data = data;
            _getBlock = ReadBlock;
            Pointer = Marshal.AllocHGlobal(Marshal.SizeOf<PdfiumNative.FPDF_FILEACCESS>());
            Marshal.StructureToPtr(
                new PdfiumNative.FPDF_FILEACCESS
                {
                    m_FileLen = (uint)data.Length,
                    m_GetBlock = Marshal.GetFunctionPointerForDelegate(_getBlock),
                    m_Param = IntPtr.Zero,
                },
                Pointer,
                fDeleteOld: false);
        }

        public IntPtr Pointer { get; }

        public void Dispose()
        {
            Marshal.FreeHGlobal(Pointer);
            GC.KeepAlive(_getBlock);
        }

        private int ReadBlock(IntPtr param, uint position, IntPtr buffer, uint size)
        {
            if ((ulong)position + size > (ulong)_data.Length)
            {
                return 0;
            }

            Marshal.Copy(_data, (int)position, buffer, (int)size);
            return 1;
        }
    }
}
