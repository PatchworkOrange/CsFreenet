using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support.Api;
using Freenet.Support.Mathematics;

namespace Freenet.Support.IO;

/// <summary>Helper functions for working with Buckets. Converted from freenet.support.io.BucketTools.</summary>
public static class BucketTools
{
    private const int BUFFER_SIZE = 64 * 1024;

    private static volatile bool logMINOR;

    static BucketTools()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(BucketTools))));
    }

    /// <summary>Copy from the input stream of src to the output stream of dst (closing both).</summary>
    public static void Copy(IBucket src, IBucket dst)
    {
        Stream @out = dst.GetOutputStreamUnbuffered();
        Stream @in = src.GetInputStreamUnbuffered();
        try
        {
            var buffer = new byte[BUFFER_SIZE];
            int r;
            while ((r = @in.Read(buffer, 0, buffer.Length)) > 0) @out.Write(buffer, 0, r);
        }
        finally
        {
            @out.Dispose();
            @in.Dispose();
        }
    }

    /// <summary>Write size zero bytes to the bucket.</summary>
    public static void ZeroPad(IBucket b, long size)
    {
        using Stream @out = b.GetOutputStreamUnbuffered();
        var buffer = new byte[16384];
        long count = 0;
        while (count < size)
        {
            long nRequired = System.Math.Min(buffer.Length, size - count);
            @out.Write(buffer, 0, (int)nRequired);
            count += nRequired;
        }
    }

    /// <summary>Copy nBytes from one bucket to another, then pad with zeros to blockSize.</summary>
    public static void PaddedCopy(IBucket from, IBucket to, long nBytes, int blockSize)
    {
        if (nBytes > blockSize) throw new ArgumentException("nBytes > blockSize");
        Stream @out = null;
        Stream @in = null;
        try
        {
            @out = to.GetOutputStreamUnbuffered();
            var buffer = new byte[16384];
            @in = from.GetInputStreamUnbuffered();
            long count = 0;
            while (count != nBytes)
            {
                long nRequired = System.Math.Min(nBytes - count, buffer.Length);
                int nRead = @in.Read(buffer, 0, (int)nRequired);
                if (nRead <= 0) throw new IOException("Not enough data in source bucket.");
                @out.Write(buffer, 0, nRead);
                count += nRead;
            }
            if (count < blockSize)
            {
                long padLength = System.Math.Min(buffer.Length, blockSize - nBytes);
                Array.Clear(buffer, 0, (int)padLength);
                while (count != blockSize)
                {
                    long nRequired = System.Math.Min(blockSize - count, buffer.Length);
                    @out.Write(buffer, 0, (int)nRequired);
                    count += nRequired;
                }
            }
        }
        finally
        {
            @in?.Dispose();
            @out?.Dispose();
        }
    }

    public static IBucket[] MakeBuckets(IBucketFactory bf, int count, int size)
    {
        var ret = new IBucket[count];
        for (int i = 0; i < count; i++) ret[i] = bf.MakeBucket(size);
        return ret;
    }

    public static int[] NullIndices(IBucket[] array) => Enumerable.Range(0, array.Length).Where(i => array[i] == null).ToArray();

    public static int[] NonNullIndices(IBucket[] array) => Enumerable.Range(0, array.Length).Where(i => array[i] != null).ToArray();

    public static IBucket[] NonNullBuckets(IBucket[] array) => array.Where(b => b != null).ToArray();

    /// <summary>Read the entire bucket into a byte array.</summary>
    public static byte[] ToByteArray(IBucket bucket)
    {
        long size = bucket.Size();
        if (size > int.MaxValue) throw new OutOfMemoryException();
        var data = new byte[(int)size];
        using Stream @is = bucket.GetInputStreamUnbuffered();
        new DataInputStream(@is, leaveOpen: true).ReadFully(data);
        return data;
    }

    /// <summary>Read the bucket into output; returns the number of bytes read.</summary>
    public static int ToByteArray(IBucket bucket, byte[] output)
    {
        long size = bucket.Size();
        if (size > output.Length) throw new ArgumentException("Data does not fit in provided buffer");
        using Stream @is = bucket.GetInputStreamUnbuffered();
        int moved = 0;
        while (true)
        {
            if (moved == size) return moved;
            int x = @is.Read(output, moved, (int)(size - moved));
            if (x <= 0) return moved;
            moved += x;
        }
    }

    public static IRandomAccessBucket MakeImmutableBucket(IBucketFactory bucketFactory, byte[] data) => MakeImmutableBucket(bucketFactory, data, data.Length);

    public static IRandomAccessBucket MakeImmutableBucket(IBucketFactory bucketFactory, byte[] data, int length) => MakeImmutableBucket(bucketFactory, data, 0, length);

    public static IRandomAccessBucket MakeImmutableBucket(IBucketFactory bucketFactory, byte[] data, int offset, int length)
    {
        IRandomAccessBucket bucket = bucketFactory.MakeBucket(length);
        using (Stream os = bucket.GetOutputStreamUnbuffered()) os.Write(data, offset, length);
        bucket.SetReadOnly();
        return bucket;
    }

    /// <summary>SHA-256 of the bucket's contents.</summary>
    public static byte[] Hash(IBucket data)
    {
        using Stream @is = data.GetInputStreamUnbuffered();
        MessageDigest md = SHA256.GetMessageDigest();
        try
        {
            long bucketLength = data.Size();
            long bytesRead = 0;
            var buf = new byte[BUFFER_SIZE];
            while (bytesRead < bucketLength || bucketLength == -1)
            {
                int readBytes = @is.Read(buf, 0, buf.Length);
                if (readBytes <= 0) break;
                bytesRead += readBytes;
                md.Update(buf, 0, readBytes);
            }
            if (bytesRead < bucketLength && bucketLength > 0) throw new EOFException();
            if (bytesRead != bucketLength && bucketLength > 0)
                throw new IOException("Read " + bytesRead + " but bucket length " + bucketLength + " on " + data + '!');
            return md.Digest();
        }
        finally
        {
            SHA256.ReturnMessageDigest(md);
        }
    }

    /// <summary>Copy the given quantity of data from the bucket to the stream (negative = all). Flushes but does not close the stream.</summary>
    public static long CopyTo(IBucket decodedData, Stream os, long truncateLength)
    {
        if (truncateLength == 0) return 0;
        if (truncateLength < 0) truncateLength = long.MaxValue;
        Stream @is = decodedData.GetInputStreamUnbuffered();
        try
        {
            int bufferSize = BUFFER_SIZE;
            if (truncateLength > 0 && truncateLength < bufferSize) bufferSize = (int)truncateLength;
            var buf = new byte[bufferSize];
            long moved = 0;
            while (moved < truncateLength)
            {
                int bytes = (int)System.Math.Min(buf.Length, truncateLength - moved);
                if (bytes <= 0) throw new InvalidOperationException("bytes=" + bytes + ", truncateLength=" + truncateLength + ", moved=" + moved);
                bytes = @is.Read(buf, 0, bytes);
                if (bytes <= 0)
                {
                    if (truncateLength == long.MaxValue) break;
                    throw new IOException("Could not move required quantity of data in copyTo: " + bytes + " (moved " + moved + " of " + truncateLength + "): unable to read from " + @is);
                }
                os.Write(buf, 0, bytes);
                moved += bytes;
            }
            return moved;
        }
        finally
        {
            @is.Dispose();
            os.Flush();
        }
    }

    /// <summary>Copy data from the stream into the bucket (negative truncateLength = until end of stream). Closes the bucket's output stream.</summary>
    public static void CopyFrom(IBucket bucket, Stream @is, long truncateLength)
    {
        using Stream os = bucket.GetOutputStreamUnbuffered();
        var buf = new byte[BUFFER_SIZE];
        if (truncateLength < 0) truncateLength = long.MaxValue;
        long moved = 0;
        while (moved < truncateLength)
        {
            int bytes = (int)System.Math.Min(buf.Length, truncateLength - moved);
            if (bytes <= 0) throw new InvalidOperationException("bytes=" + bytes + ", truncateLength=" + truncateLength + ", moved=" + moved);
            bytes = @is.Read(buf, 0, bytes);
            if (bytes <= 0)
            {
                if (truncateLength == long.MaxValue) break;
                throw new IOException("Could not move required quantity of data in copyFrom: " + bytes + " (moved " + moved + " of " + truncateLength + "): unable to read from " + @is);
            }
            os.Write(buf, 0, bytes);
            moved += bytes;
        }
    }

    /// <summary>Split the data into buckets of splitSize bytes (the last may be shorter).</summary>
    public static IBucket[] Split(IBucket origData, int splitSize, IBucketFactory bf, bool freeData, bool persistent)
    {
        if (origData is FileBucket fileBucket)
        {
            if (freeData)
                Logger.Error(typeof(BucketTools), "Asked to free data when splitting a FileBucket ?!?!? Not freeing as this would clobber the split result...");
            IBucket[] slices = fileBucket.Split(splitSize);
            if (persistent) return slices;
        }
        long length = origData.Size();
        if (length > ((long)int.MaxValue) * splitSize) throw new ArgumentException("Way too big!: " + length + " for " + splitSize);
        int bucketCount = (int)(length / splitSize);
        if (length % splitSize > 0) bucketCount++;
        if (logMINOR) Logger.Minor(typeof(BucketTools), "Splitting bucket " + origData + " of size " + length + " into " + bucketCount + " buckets");
        var buckets = new IBucket[bucketCount];
        using (var dis = new DataInputStream(origData.GetInputStreamUnbuffered()))
        {
            long remainingLength = length;
            var buf = new byte[splitSize];
            for (int i = 0; i < bucketCount; i++)
            {
                int len = (int)System.Math.Min(splitSize, remainingLength);
                IBucket bucket = bf.MakeBucket(len);
                buckets[i] = bucket;
                dis.ReadFully(buf, 0, len);
                remainingLength -= len;
                using Stream os = bucket.GetOutputStreamUnbuffered();
                os.Write(buf, 0, len);
            }
        }
        if (freeData) origData.Free();
        return buckets;
    }

    /// <summary>
    /// Pad a bucket to blockLength with pseudo-random bytes from a MersenneTwister seeded with the
    /// SHA-256 of the data (deterministic, so the same data always pads the same way).
    /// </summary>
    public static IBucket Pad(IBucket oldBucket, int blockLength, IBucketFactory bf, int length)
    {
        byte[] hash = Hash(oldBucket);
        IBucket b = bf.MakeBucket(blockLength);
        MersenneTwister mt = MersenneTwister.CreateUnsynchronized(hash);
        Stream os = b.GetOutputStreamUnbuffered();
        try
        {
            CopyTo(oldBucket, os, length);
            var buf = new byte[BUFFER_SIZE];
            for (int x = length; x < blockLength;)
            {
                int remaining = blockLength - x;
                int thisCycle = System.Math.Min(remaining, buf.Length);
                mt.NextBytes(buf); // FIXME??
                os.Write(buf, 0, thisCycle);
                x += thisCycle;
            }
            os.Dispose();
            os = null;
            if (b.Size() != blockLength) throw new InvalidOperationException("The bucket's size is " + b.Size() + " whereas it should be " + blockLength + '!');
            return b;
        }
        finally
        {
            Closer.Close(os);
        }
    }

    internal static readonly ArrayBucketFactory ARRAY_FACTORY = new();

    public static byte[] Pad(byte[] orig, int blockSize, int length)
    {
        var b = new ArrayBucket(orig);
        IBucket ret = Pad(b, blockSize, ARRAY_FACTORY, length);
        return ToByteArray(ret);
    }

    public static bool EqualBuckets(IBucket a, IBucket b)
    {
        if (a.Size() != b.Size()) return false;
        long size = a.Size();
        using Stream aIn = a.GetInputStreamUnbuffered();
        using Stream bIn = b.GetInputStreamUnbuffered();
        return FileUtil.EqualStreams(aIn, bIn, size);
    }

    /// <summary>Fill a bucket with random data.</summary>
    [Obsolete]
    public static void Fill(IBucket bucket, JavaRandom random, long length)
    {
        using Stream os = bucket.GetOutputStreamUnbuffered();
        FileUtil.Fill(os, random, length);
    }

    [Obsolete]
    public static void Fill(IRandomAccessBuffer raf, JavaRandom random, long offset, long length)
    {
        long moved = 0;
        var buf = new byte[BUFFER_SIZE];
        while (moved < length)
        {
            int toRead = (int)System.Math.Min(BUFFER_SIZE, length - moved);
            random.NextBytes(buf);
            raf.Pwrite(offset + moved, buf, 0, toRead);
            moved += toRead;
        }
    }

    /// <summary>Fill a bucket with (securely seeded) random data.</summary>
    public static void Fill(IBucket bucket, long length)
    {
        using Stream os = bucket.GetOutputStreamUnbuffered();
        FileUtil.Fill(os, length);
    }

    /// <summary>Copy data from the bucket into the buffer at fileOffset.</summary>
    public static long CopyTo(IBucket bucket, IRandomAccessBuffer raf, long fileOffset, long truncateLength)
    {
        if (truncateLength == 0) return 0;
        if (truncateLength < 0) truncateLength = long.MaxValue;
        using Stream @is = bucket.GetInputStreamUnbuffered();
        int bufferSize = BUFFER_SIZE;
        if (truncateLength > 0 && truncateLength < bufferSize) bufferSize = (int)truncateLength;
        var buf = new byte[bufferSize];
        long moved = 0;
        while (moved < truncateLength)
        {
            int bytes = (int)System.Math.Min(buf.Length, truncateLength - moved);
            if (bytes <= 0) throw new InvalidOperationException("bytes=" + bytes + ", truncateLength=" + truncateLength + ", moved=" + moved);
            bytes = @is.Read(buf, 0, bytes);
            if (bytes <= 0)
            {
                if (truncateLength == long.MaxValue) break;
                throw new IOException("Could not move required quantity of data in copyTo: " + bytes + " (moved " + moved + " of " + truncateLength + "): unable to read from " + @is);
            }
            raf.Pwrite(fileOffset, buf, 0, bytes);
            moved += bytes;
            fileOffset += bytes;
        }
        return moved;
    }

    /// <summary>Restore a bucket written by StoreTo().</summary>
    public static IBucket RestoreFrom(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterKey)
    {
        int magic = dis.ReadInt();
        switch (magic)
        {
            case AEADCryptBucket.MAGIC: return new AEADCryptBucket(dis, fg, persistentFileTracker, masterKey);
            case FileBucket.MAGIC: return new FileBucket(dis);
            case PersistentTempFileBucket.MAGIC: return new PersistentTempFileBucket(dis);
            case DelayedFreeBucket.MAGIC: return new DelayedFreeBucket(dis, fg, persistentFileTracker, masterKey);
            case DelayedFreeRandomAccessBucket.MAGIC: return new DelayedFreeRandomAccessBucket(dis, fg, persistentFileTracker, masterKey);
            case NoFreeBucket.MAGIC: return new NoFreeBucket(dis, fg, persistentFileTracker, masterKey);
            case ReadOnlyFileSliceBucket.MAGIC: return new ReadOnlyFileSliceBucket(dis);
            case PaddedBucket.MAGIC: return new PaddedBucket(dis, fg, persistentFileTracker, masterKey);
            case PaddedRandomAccessBucket.MAGIC: return new PaddedRandomAccessBucket(dis, fg, persistentFileTracker, masterKey);
            case RAFBucket.MAGIC: return new RAFBucket(dis, fg, persistentFileTracker, masterKey);
            case PaddedEphemerallyEncryptedBucket.MAGIC: return new PaddedEphemerallyEncryptedBucket(dis, fg, persistentFileTracker, masterKey);
            case EncryptedRandomAccessBucket.MAGIC: return new EncryptedRandomAccessBucket(dis, fg, persistentFileTracker, masterKey);
        }
        throw new StorageFormatException("Unknown magic value for bucket " + magic);
    }

    /// <summary>Restore a RandomAccessBuffer written by StoreTo().</summary>
    public static ILockableRandomAccessBuffer RestoreRAFFrom(DataInputStream dis, FilenameGenerator fg, IPersistentFileTracker persistentFileTracker, MasterSecret masterSecret)
    {
        int magic = dis.ReadInt();
        switch (magic)
        {
            case PooledFileRandomAccessBuffer.MAGIC: return new PooledFileRandomAccessBuffer(dis, fg, persistentFileTracker);
            case FileRandomAccessBuffer.MAGIC: return new FileRandomAccessBuffer(dis);
            case ReadOnlyRandomAccessBuffer.MAGIC: return new ReadOnlyRandomAccessBuffer(dis, fg, persistentFileTracker, masterSecret);
            case DelayedFreeRandomAccessBuffer.MAGIC: return new DelayedFreeRandomAccessBuffer(dis, fg, persistentFileTracker, masterSecret);
            case PaddedRandomAccessBuffer.MAGIC: return new PaddedRandomAccessBuffer(dis, fg, persistentFileTracker, masterSecret);
            case EncryptedRandomAccessBuffer.MAGIC: return EncryptedRandomAccessBuffer.Create(dis, fg, persistentFileTracker, masterSecret);
        }
        throw new StorageFormatException("Unknown magic value for RAF " + magic);
    }

    /// <summary>Convert to a RandomAccessBucket, copying (and freeing the original) if necessary.</summary>
    public static IRandomAccessBucket ToRandomAccessBucket(IBucket bucket, IBucketFactory bf)
    {
        if (bucket is IRandomAccessBucket rab) return rab;
        if (bucket is DelayedFreeBucket dfb)
        {
            IRandomAccessBucket r = dfb.ToRandomAccessBucket();
            if (r != null) return r;
        }
        IRandomAccessBucket ret = bf.MakeBucket(bucket.Size());
        Copy(bucket, ret);
        bucket.Free();
        return ret;
    }
}
