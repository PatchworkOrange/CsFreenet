using Freenet.Compat;
using Freenet.Compat.SevenZip;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Support.Compress;

/// <summary>
/// The original LZMA codec: no properties header, fixed 1MB dictionary. Buggy and no longer used
/// for new inserts; it exists to decode, and reinsert, old keys.
/// </summary>
public class OldLZMACompressor : ICompressor
{
    private static volatile bool logMINOR;

    static OldLZMACompressor()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(OldLZMACompressor))));
    }

    [Obsolete("OldLZMA compression is buggy; it only exists to allow reinserting keys.")]
    public IBucket Compress(IBucket data, IBucketFactory bf, long maxReadLength, long maxWriteLength)
    {
        Logger.Warning(this, "OldLZMA compression is buggy and no longer supported. It only exists to allow reinserting keys.");
        IBucket output;
        Stream? @is = null;
        Stream? os = null;
        try
        {
            output = bf.MakeBucket(maxWriteLength);
            @is = data.GetInputStream();
            os = output.GetOutputStream();
            if (logMINOR) Logger.Minor(this, "Compressing " + data + " size " + data.Size() + " to new bucket " + output);
            Compress(@is, os, maxReadLength, maxWriteLength);
            @is.Dispose();
            @is = null;
            os.Dispose();
            os = null;
        }
        finally
        {
            Closer.Close(@is);
            Closer.Close(os);
        }
        return output;
    }

    [Obsolete("OldLZMA compression is buggy; it only exists to allow reinserting keys.")]
    public long Compress(Stream @is, Stream os, long maxReadLength, long maxWriteLength)
    {
        Logger.Warning(this, "OldLZMA compression is buggy and no longer supported. It only exists to allow reinserting keys.");
        var cis = new CountedInputStream(@is);
        var cos = new CountedOutputStream(os);
        var encoder = new LzmaEncoder();
        encoder.SetEndMarkerMode(true);
        // Dictionary size 1MB (lzma -4: 16MB to compress, 2MB to decompress).
        encoder.SetDictionarySize(1 << 20);
        // No properties are written; they are always 5d 00 00 10 00.
        encoder.Code(cis, cos, -1, -1, null);
        if (logMINOR) Logger.Minor(this, "Read " + cis.Count() + " written " + cos.Written());
        if (cos.Written() > maxWriteLength) throw new CompressionOutputSizeException();
        cos.Flush();
        return cos.Written();
    }

    public long Compress(Stream input, Stream output, long maxReadLength, long maxWriteLength,
        long amountOfDataToCheckCompressionRatio, int minimumCompressionPercentage) =>
        throw new IOException("OldLZMA does not support compression ratio checks");

    public IBucket Decompress(IBucket data, IBucketFactory bf, long maxLength, long maxCheckSizeLength, IBucket? preferred)
    {
        IBucket output = preferred ?? bf.MakeBucket(maxLength);
        if (logMINOR) Logger.Minor(this, "Decompressing " + data + " size " + data.Size() + " to new bucket " + output);
        CountedInputStream? @is = null;
        Stream? os = null;
        try
        {
            @is = new CountedInputStream(data.GetInputStream());
            os = output.GetOutputStream();
            Decompress(@is, os, maxLength, maxCheckSizeLength);
            if (logMINOR) Logger.Minor(this, "Output: " + output + " size " + output.Size() + " read " + @is.Count());
            @is.Dispose();
            @is = null;
            os.Dispose();
            os = null;
        }
        finally
        {
            Closer.Close(@is);
            Closer.Close(os);
        }
        return output;
    }

    // enc.SetEndMarkerMode(true); enc.SetDictionarySize(1 << 20);
    internal static readonly byte[] props = [0x5d, 0x00, 0x00, 0x10, 0x00];

    public long Decompress(Stream @is, Stream os, long maxLength, long maxCheckSizeBytes)
    {
        var cos = new CountedOutputStream(os);
        var decoder = new LzmaDecoder();
        decoder.SetDecoderProperties(props);
        // As in Java, output beyond maxLength is silently dropped and a false (corrupt) result
        // is ignored.
        decoder.Code(@is, cos, maxLength);
        return cos.Written();
    }

    public int Decompress(byte[] dbuf, int i, int j, byte[] output) => AbstractCompressor.DecompressInMemory(this, dbuf, i, j, output);
}

/// <summary>The current LZMA codec: a 5-byte properties header, dictionary sized to the input (max 1MB).</summary>
public class NewLZMACompressor : AbstractCompressor
{
    // Dictionary size 1MB, equivalent to lzma -4: 16MB to compress, 2MB to decompress.
    internal const int MAX_DICTIONARY_SIZE = 1 << 20;

    private static volatile bool logMINOR;

    static NewLZMACompressor()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(NewLZMACompressor))));
    }

    public override IBucket Compress(IBucket data, IBucketFactory bf, long maxReadLength, long maxWriteLength)
    {
        IBucket output;
        Stream? @is = null;
        Stream? os = null;
        try
        {
            output = bf.MakeBucket(maxWriteLength);
            @is = data.GetInputStream();
            os = output.GetOutputStream();
            if (logMINOR) Logger.Minor(this, "Compressing " + data + " size " + data.Size() + " to new bucket " + output);
            Compress(@is, os, maxReadLength, maxWriteLength);
            @is.Dispose();
            @is = null;
            os.Dispose();
            os = null;
        }
        finally
        {
            Closer.Close(@is);
            Closer.Close(os);
        }
        return output;
    }

    private sealed class RatioProgress(long amountOfDataToCheckCompressionRatio, int minimumCompressionPercentage) : ICodeProgress
    {
        private bool compressionEffectShouldBeChecked = minimumCompressionPercentage != 0;

        public void SetProgress(long processedInSize, long processedOutSize)
        {
            if (compressionEffectShouldBeChecked && processedInSize > amountOfDataToCheckCompressionRatio)
            {
                // Throws CompressionRatioException straight through the encoder.
                CheckCompressionEffect(processedInSize, processedOutSize, minimumCompressionPercentage);
                compressionEffectShouldBeChecked = false;
            }
        }
    }

    public override long Compress(Stream @is, Stream os, long maxReadLength, long maxWriteLength,
        long amountOfDataToCheckCompressionRatio, int minimumCompressionPercentage)
    {
        var cis = new CountedInputStream(@is);
        var cos = new CountedOutputStream(os);
        var encoder = new LzmaEncoder();
        encoder.SetEndMarkerMode(true);
        int dictionarySize = 1;
        if (maxReadLength == long.MaxValue || maxReadLength < 0)
        {
            dictionarySize = MAX_DICTIONARY_SIZE;
            Logger.Error(this, "No indication of size, having to use maximum dictionary size", new Exception("debug"));
        }
        else
        {
            while (dictionarySize < maxReadLength && dictionarySize < MAX_DICTIONARY_SIZE) dictionarySize <<= 1;
        }
        encoder.SetDictionarySize(dictionarySize);
        // The properties go straight to os, so they are not counted in the returned length.
        encoder.WriteCoderProperties(os);
        encoder.Code(cis, cos, maxReadLength, maxWriteLength, new RatioProgress(amountOfDataToCheckCompressionRatio, minimumCompressionPercentage));
        if (cos.Written() > maxWriteLength) throw new CompressionOutputSizeException(cos.Written());
        cos.Flush();
        if (logMINOR) Logger.Minor(this, "Read " + cis.Count() + " written " + cos.Written());
        return cos.Written();
    }

    public IBucket Decompress(IBucket data, IBucketFactory bf, long maxLength, long maxCheckSizeLength, IBucket? preferred)
    {
        IBucket output = preferred ?? bf.MakeBucket(maxLength);
        if (logMINOR) Logger.Minor(this, "Decompressing " + data + " size " + data.Size() + " to new bucket " + output);
        CountedInputStream? @is = null;
        Stream? os = null;
        try
        {
            @is = new CountedInputStream(data.GetInputStream());
            os = output.GetOutputStream();
            Decompress(@is, os, maxLength, maxCheckSizeLength);
            if (logMINOR) Logger.Minor(this, "Output: " + output + " size " + output.Size() + " read " + @is.Count());
            @is.Dispose();
            @is = null;
            os.Dispose();
            os = null;
        }
        finally
        {
            Closer.Close(os);
            Closer.Close(@is);
        }
        return output;
    }

    public override long Decompress(Stream @is, Stream os, long maxLength, long maxCheckSizeBytes)
    {
        byte[] props = new byte[5];
        new DataInputStream(@is).ReadFully(props);
        var cos = new CountedOutputStream(os);
        int dictionarySize = 0;
        for (int i = 0; i < 4; i++) dictionarySize += (props[1 + i] & 0xFF) << (i * 8);
        if (dictionarySize < 0) throw new InvalidCompressedDataException("Invalid dictionary size");
        if (dictionarySize > MAX_DICTIONARY_SIZE) throw new TooBigDictionaryException();
        var decoder = new LzmaDecoder();
        if (!decoder.SetDecoderProperties(props)) throw new InvalidCompressedDataException("Invalid properties");
        decoder.Code(@is, cos, maxLength);
        return cos.Written();
    }
}
