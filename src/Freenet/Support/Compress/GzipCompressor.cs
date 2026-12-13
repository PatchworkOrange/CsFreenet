using Freenet.Compat.Zip;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Support.Compress;

public class GzipCompressor : AbstractCompressor
{
    public override IBucket Compress(IBucket data, IBucketFactory bf, long maxReadLength, long maxWriteLength)
    {
        IRandomAccessBucket output = bf.MakeBucket(maxWriteLength);
        Stream? @is = null;
        Stream? os = null;
        try
        {
            @is = data.GetInputStream();
            os = output.GetOutputStream();
            // Force the OS byte to 0 (Java 16+ writes 255, which would change every CHK).
            var osByteFixingOs = new SingleOffsetReplacingOutputStream(os, 9, 0);
            Compress(@is, osByteFixingOs, maxReadLength, maxWriteLength);
            // It is essential that the closes throw if there is any problem.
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

    public override long Compress(Stream @is, Stream os, long maxReadLength, long maxWriteLength,
        long amountOfDataToCheckCompressionRatio, int minimumCompressionPercentage)
    {
        if (maxReadLength < 0) throw new ArgumentException("maxReadLength < 0");
        var cos = new CountedOutputStream(os);
        GZIPOutputStream? gos = null;
        try
        {
            gos = new GZIPOutputStream(cos);
            long read = 0;
            // A big input buffer so small inputs are compressed in one go.
            const int bufferSize = 32768;
            byte[] buffer = new byte[bufferSize];
            long iterationToCheckCompressionRatio = amountOfDataToCheckCompressionRatio / bufferSize;
            int i = 0;
            while (true)
            {
                int l = (int)System.Math.Min(buffer.Length, maxReadLength - read);
                int x = l == 0 ? 0 : @is.Read(buffer, 0, l);
                if (x <= 0) break;
                gos.Write(buffer, 0, x);
                read += x;
                if (cos.Written() > maxWriteLength) throw new CompressionOutputSizeException();
                if (++i == iterationToCheckCompressionRatio && minimumCompressionPercentage != 0)
                    CheckCompressionEffect(read, cos.Written(), minimumCompressionPercentage);
            }
            gos.Flush();
            gos.Finish();
            cos.Flush();
            gos = null;
            if (cos.Written() > maxWriteLength) throw new CompressionOutputSizeException();
            return cos.Written();
        }
        finally
        {
            if (gos != null)
            {
                gos.Flush();
                gos.Finish();
            }
        }
    }

    public override long Decompress(Stream @is, Stream os, long maxLength, long maxCheckSizeBytes) =>
        CopyDecompressed(new GZIPInputStream(@is), os, maxLength, maxCheckSizeBytes);
}
