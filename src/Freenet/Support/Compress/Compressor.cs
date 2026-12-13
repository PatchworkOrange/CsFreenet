using System.Text;
using Freenet.Compat;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Support.Compress;

/// <summary>
/// A data compressor, for single-file compression (gzip, bzip2, LZMA) as opposed to archives.
/// </summary>
public interface ICompressor
{
    const string? DEFAULT_COMPRESSORDESCRIPTOR = null;

    /// <summary>
    /// The compression codecs. Codecs are tried in order: the less resource-consuming come first.
    /// The metadata IDs are part of the on-network metadata format.
    /// </summary>
    public sealed class COMPRESSOR_TYPE : JavaEnum<COMPRESSOR_TYPE>, ICompressor
    {
        public static readonly COMPRESSOR_TYPE GZIP = new(0, "GZIP", new GzipCompressor(), 0);
        public static readonly COMPRESSOR_TYPE BZIP2 = new(1, "BZIP2", new Bzip2Compressor(), 1);
        public static readonly COMPRESSOR_TYPE LZMA = new(2, "LZMA", new OldLZMACompressor(), 2);
        public static readonly COMPRESSOR_TYPE LZMA_NEW = new(3, "LZMA_NEW", new NewLZMACompressor(), 3);

        private static readonly COMPRESSOR_TYPE[] values = [GZIP, BZIP2, LZMA, LZMA_NEW];

        public readonly string name;
        public readonly ICompressor compressor;
        public readonly short metadataID;

        private COMPRESSOR_TYPE(int ordinal, string name, ICompressor c, short metadataID) : base(ordinal, name)
        {
            this.name = name;
            compressor = c;
            this.metadataID = metadataID;
        }

        public static COMPRESSOR_TYPE[] Values() => (COMPRESSOR_TYPE[])values.Clone();

        public static COMPRESSOR_TYPE? GetCompressorByMetadataID(short id)
        {
            foreach (var current in values)
                if (current.metadataID == id) return current;
            return null;
        }

        public static COMPRESSOR_TYPE? GetCompressorByName(string name)
        {
            foreach (var current in values)
                if (current.name == name) return current;
            return null;
        }

        public static string GetHelloCompressorDescriptor()
        {
            var sb = new StringBuilder();
            sb.Append(values.Length);
            sb.Append(" - ");
            GetCompressorDescriptor(sb);
            return sb.ToString();
        }

        public static string GetCompressorDescriptor()
        {
            var sb = new StringBuilder();
            GetCompressorDescriptor(sb);
            return sb.ToString();
        }

        public static void GetCompressorDescriptor(StringBuilder sb)
        {
            bool isfirst = true;
            foreach (var current in values)
            {
                if (isfirst) isfirst = false;
                else sb.Append(", ");
                sb.Append(current.name).Append('(').Append(current.metadataID).Append(')');
            }
        }

        /// <summary>
        /// Parse a comma-separated list of codec names and/or metadata IDs. A null or empty
        /// descriptor gives every codec except the old LZMA.
        /// </summary>
        public static COMPRESSOR_TYPE[] GetCompressorsArray(string? compressordescriptor)
        {
            var result = GetCompressorsArrayNoDefault(compressordescriptor);
            if (result == null)
            {
                var ret = new List<COMPRESSOR_TYPE>(values.Length - 1);
                foreach (var v in values)
                {
                    // LZMA should no longer be used. Use LZMA_NEW instead.
                    if (v == LZMA)
                    {
                        LogLzmaOldRemovedWarning();
                        continue;
                    }
                    ret.Add(v);
                }
                result = ret.ToArray();
            }
            return result;
        }

        public static COMPRESSOR_TYPE[]? GetCompressorsArrayNoDefault(string? compressordescriptor)
        {
            if (compressordescriptor == null) return null;
            if (compressordescriptor.Trim().Length == 0) return null;
            string[] codecs = compressordescriptor.Split(',');
            var result = new List<COMPRESSOR_TYPE>(codecs.Length);
            foreach (string c in codecs)
            {
                string codec = c.Trim();
                var ct = GetCompressorByName(codec);
                if (ct == null && short.TryParse(codec, System.Globalization.NumberStyles.AllowLeadingSign,
                        System.Globalization.CultureInfo.InvariantCulture, out short id))
                    ct = GetCompressorByMetadataID(id);
                if (ct == null) throw new InvalidCompressionCodecException("Unknown compression codec identifier: '" + codec + "'");
                if (result.Contains(ct)) throw new InvalidCompressionCodecException("Duplicate compression codec identifier: '" + codec + "'");
                result.Add(ct);
                if (result.Contains(LZMA))
                {
                    // OldLZMA should no longer be used. Only accept it if it is the only codec in the list.
                    Logger.Warning(typeof(ICompressor),
                        "OldLZMA compression is buggy and no longer supported. It only exists to allow reinserting old keys.");
                    if (result.Count > 1)
                    {
                        LogLzmaOldRemovedWarning();
                        result.Remove(LZMA);
                    }
                }
            }
            return result.ToArray();
        }

        private static void LogLzmaOldRemovedWarning()
        {
            Logger.Warning(typeof(ICompressor),
                "Codecs to choose contained ''LZMA'' along others. It was ignored. Please replace it with LZMA_NEW.");
        }

        public IBucket Compress(IBucket data, IBucketFactory bf, long maxReadLength, long maxWriteLength) =>
            compressor.Compress(data, bf, maxReadLength, maxWriteLength);

        public long Compress(Stream @is, Stream os, long maxReadLength, long maxWriteLength) =>
            compressor.Compress(@is, os, maxReadLength, maxWriteLength);

        public long Compress(Stream @is, Stream os, long maxReadLength, long maxWriteLength,
            long amountOfDataToCheckCompressionRatio, int minimumCompressionPercentage) =>
            compressor.Compress(@is, os, maxReadLength, maxWriteLength, amountOfDataToCheckCompressionRatio, minimumCompressionPercentage);

        public long Decompress(Stream input, Stream output, long maxLength, long maxEstimateSizeLength) =>
            compressor.Decompress(input, output, maxLength, maxEstimateSizeLength);

        public int Decompress(byte[] dbuf, int i, int j, byte[] output) => compressor.Decompress(dbuf, i, j, output);

        public static int CountCompressors() => values.Length;
    }

    /// <summary>
    /// Compress the data into a new bucket. Throws CompressionOutputSizeException if the compressed
    /// data is larger than maxWriteLength.
    /// </summary>
    IBucket Compress(IBucket data, IBucketFactory bf, long maxReadLength, long maxWriteLength);

    /// <summary>Compress the data; returns the number of bytes written.</summary>
    long Compress(Stream input, Stream output, long maxReadLength, long maxWriteLength);

    /// <summary>
    /// Compress the data, checking the compression ratio after amountOfDataToCheckCompressionRatio
    /// bytes (a minimumCompressionPercentage of 0 disables the check). Throws
    /// CompressionRatioException if the ratio is not reached.
    /// </summary>
    long Compress(Stream input, Stream output, long maxReadLength, long maxWriteLength,
        long amountOfDataToCheckCompressionRatio, int minimumCompressionPercentage);

    /// <summary>
    /// Decompress data. Throws CompressionOutputSizeException if there is more than maxLength; if
    /// maxEstimateSizeLength &gt; 0, reads up to that much more to estimate the size.
    /// </summary>
    long Decompress(Stream input, Stream output, long maxLength, long maxEstimateSizeLength);

    /// <summary>Decompress in RAM only. Returns the number of bytes written to output.</summary>
    int Decompress(byte[] dbuf, int i, int j, byte[] output);
}

public abstract class AbstractCompressor : ICompressor
{
    public abstract IBucket Compress(IBucket data, IBucketFactory bf, long maxReadLength, long maxWriteLength);

    public abstract long Compress(Stream input, Stream output, long maxReadLength, long maxWriteLength,
        long amountOfDataToCheckCompressionRatio, int minimumCompressionPercentage);

    public abstract long Decompress(Stream input, Stream output, long maxLength, long maxEstimateSizeLength);

    public long Compress(Stream input, Stream output, long maxReadLength, long maxWriteLength)
    {
        try
        {
            return Compress(input, output, maxReadLength, maxWriteLength, long.MaxValue, 0);
        }
        catch (CompressionRatioException e)
        {
            // Cannot happen: the ratio is not checked when minimumCompressionPercentage is 0.
            throw new InvalidOperationException(e.Message, e);
        }
    }

    internal static void CheckCompressionEffect(long rawDataVolume, long compressedDataVolume, int minimumCompressionPercentage)
    {
        System.Diagnostics.Debug.Assert(rawDataVolume != 0);
        System.Diagnostics.Debug.Assert(minimumCompressionPercentage != 0);
        long compressionPercentage = 100 - compressedDataVolume * 100 / rawDataVolume;
        if (compressionPercentage < minimumCompressionPercentage)
            throw new CompressionRatioException("Compression has no effect. Compression percentage: " + compressionPercentage);
    }

    public int Decompress(byte[] dbuf, int i, int j, byte[] output) => DecompressInMemory(this, dbuf, i, j, output);

    /// <summary>The shared in-memory decompress of all the codecs.</summary>
    internal static int DecompressInMemory(ICompressor c, byte[] dbuf, int i, int j, byte[] output)
    {
        var bais = new MemoryStream(dbuf, i, j, false);
        var baos = new MemoryStream(output.Length);
        try
        {
            c.Decompress(bais, baos, output.Length, -1);
        }
        catch (CompressionOutputSizeException)
        {
            throw;
        }
        catch (IOException e)
        {
            // As in Java, corrupt in-memory data is treated as impossible.
            throw new InvalidOperationException("Got IOException: " + e.Message, e);
        }
        int bytes = (int)baos.Length;
        Array.Copy(baos.GetBuffer(), 0, output, 0, bytes);
        return bytes;
    }

    /// <summary>
    /// The decompression loop shared by gzip and bzip2: copies at most maxLength bytes, then
    /// either throws CompressionOutputSizeException or reads on (up to maxCheckSizeBytes more) to
    /// estimate the real size.
    /// </summary>
    internal long CopyDecompressed(Stream dis, Stream os, long maxLength, long maxCheckSizeBytes)
    {
        long written = 0;
        int bufSize = 32768;
        if (maxLength > 0 && maxLength < bufSize) bufSize = (int)maxLength;
        byte[] buffer = new byte[bufSize];
        while (true)
        {
            int expectedBytesRead = (int)System.Math.Min(buffer.Length, maxLength - written);
            // Over-read to detect data beyond maxLength.
            int bytesRead = ReadSome(dis, buffer, 0, buffer.Length);
            if (expectedBytesRead < bytesRead)
            {
                Logger.Normal(this, "expectedBytesRead=" + expectedBytesRead + ", bytesRead=" + bytesRead + ", written=" + written +
                                    ", maxLength=" + maxLength + " throwing a CompressionOutputSizeException");
                if (maxCheckSizeBytes > 0)
                {
                    written += bytesRead;
                    while (true)
                    {
                        expectedBytesRead = (int)System.Math.Min(buffer.Length, maxLength + maxCheckSizeBytes - written);
                        if (expectedBytesRead <= 0) throw new IOException("Returned zero from read()");
                        bytesRead = ReadSome(dis, buffer, 0, expectedBytesRead);
                        if (bytesRead <= -1) throw new CompressionOutputSizeException(written);
                        written += bytesRead;
                    }
                }
                throw new CompressionOutputSizeException();
            }
            if (bytesRead <= -1)
            {
                os.Flush();
                return written;
            }
            os.Write(buffer, 0, bytesRead);
            written += bytesRead;
        }
    }

    /// <summary>Java-style read: -1 at end of stream.</summary>
    private static int ReadSome(Stream s, byte[] buf, int off, int len)
    {
        int n = s.Read(buf, off, len);
        return n == 0 ? -1 : n;
    }
}
