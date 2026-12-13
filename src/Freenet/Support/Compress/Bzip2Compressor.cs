using System.Text;
using Freenet.Compat.BZip2;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Support.Compress;

/// <summary>
/// Compressor for bzip2 streams. For historical reasons (Freenet used to use the ant-tools bzip2
/// library) the compressed streams do NOT have the standard "BZ" header.
/// </summary>
public class Bzip2Compressor : AbstractCompressor
{
    public static readonly byte[] BZ_HEADER = Encoding.Latin1.GetBytes("BZ");

    public override IBucket Compress(IBucket data, IBucketFactory bf, long maxReadLength, long maxWriteLength)
    {
        IBucket output = bf.MakeBucket(maxWriteLength);
        using (Stream @is = data.GetInputStream())
        using (Stream os = output.GetOutputStream())
        {
            Compress(@is, os, maxReadLength, maxWriteLength);
        }
        return output;
    }

    public override long Compress(Stream @is, Stream os, long maxReadLength, long maxWriteLength,
        long amountOfDataToCheckCompressionRatio, int minimumCompressionPercentage)
    {
        if (maxReadLength <= 0) throw new ArgumentException("maxReadLength <= 0");
        BZip2OutputStream? bz2os = null;
        try
        {
            var cos = new CountedOutputStream(os);
            bz2os = new BZip2OutputStream(HeaderStreams.DimOutput(BZ_HEADER, cos));
            long read = 0;
            const int bufferSize = 32768;
            byte[] buffer = new byte[bufferSize];
            long iterationToCheckCompressionRatio = amountOfDataToCheckCompressionRatio / bufferSize;
            int i = 0;
            while (true)
            {
                int l = (int)System.Math.Min(buffer.Length, maxReadLength - read);
                // As in Java, reads a whole buffer whatever l is: maxReadLength only stops the loop
                // when it is hit exactly. Kept for identical output.
                int x = l == 0 ? 0 : @is.Read(buffer, 0, buffer.Length);
                if (x <= 0) break;
                bz2os.Write(buffer, 0, x);
                read += x;
                if (cos.Written() > maxWriteLength) throw new CompressionOutputSizeException();
                if (++i == iterationToCheckCompressionRatio && minimumCompressionPercentage != 0)
                    CheckCompressionEffect(read, cos.Written(), minimumCompressionPercentage);
            }
            bz2os.Flush();
            cos.Flush();
            bz2os.Dispose();
            bz2os = null;
            if (cos.Written() > maxWriteLength) throw new CompressionOutputSizeException();
            return cos.Written();
        }
        finally
        {
            if (bz2os != null)
            {
                bz2os.Flush();
                bz2os.Dispose();
            }
        }
    }

    public override long Decompress(Stream @is, Stream os, long maxLength, long maxCheckSizeBytes) =>
        CopyDecompressed(new BZip2InputStream(HeaderStreams.AugInput(BZ_HEADER, @is)), os, maxLength, maxCheckSizeBytes);
}
