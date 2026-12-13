using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;
using static Freenet.Client.FetchException;

namespace Freenet.Client.Async;

/// <summary>
/// Bloom filters for a splitfile download: a counting filter over all wanted keys (salted with
/// the global salt), and a binary filter per segment (salted locally). Port of
/// freenet.client.async.SplitFileFetcherKeyListener; the filter sizes and the on-disk layout
/// match fred's.
/// </summary>
public class SplitFileFetcherKeyListener : IKeyListener
{
    private static volatile bool logMINOR;

    static SplitFileFetcherKeyListener()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SplitFileFetcherKeyListener))));
    }

    internal readonly SplitFileFetcherStorage storage;
    internal readonly ISplitFileFetcherStorageCallback fetcher;
    /// <summary>Salt used in the per-segment Bloom filters. The main filter uses the already-salted saltedKey.</summary>
    private readonly byte[] localSalt;
    /// <summary>Size of the main Bloom filter in bytes.</summary>
    private readonly int mainBloomFilterSizeBytes;
    /// <summary>False positives are approx 0.6185^[this number], so 19 gives us 0.01%.</summary>
    internal const int DEFAULT_MAIN_BLOOM_ELEMENTS_PER_KEY = 19;
    /// <summary>Number of hashes for the main filter.</summary>
    private readonly int mainBloomK;
    /// <summary>Acceptable proportion of false positives over all the per-segment filters.</summary>
    internal const double ACCEPTABLE_BLOOM_FALSE_POSITIVES_ALL_SEGMENTS = 0.01;
    /// <summary>Size of per-segment bloom filter in bytes.</summary>
    private readonly int perSegmentBloomFilterSizeBytes;
    /// <summary>Number of hashes for the per-segment bloom filters.</summary>
    private readonly int perSegmentK;
    /// <summary>The overall bloom filter. When a key is found, it is removed from this.</summary>
    private readonly CountingBloomFilter filter;
    /// <summary>The per-segment bloom filters. These are not changed.</summary>
    private readonly BinaryBloomFilter[] segmentFilters;
    private bool finishedSetup;
    private readonly bool persistent;
    /// <summary>Does the main bloom filter need writing?</summary>
    private bool dirty;
    private bool mustRegenerateMainFilter;
    private bool mustRegenerateSegmentFilters;

    /// <summary>Create a set of bloom filters for a new download.</summary>
    /// <exception cref="FetchException"/>
    public SplitFileFetcherKeyListener(ISplitFileFetcherStorageCallback fetcher, SplitFileFetcherStorage storage,
        bool persistent, byte[] localSalt, int origSize, int segBlocks, int segments)
    {
        if (origSize <= 0)
            throw new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Cannot listen for non-positive number of blocks: " + origSize);
        if (segBlocks <= 0)
            throw new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Cannot listen for non-positive number of blocks per segment: " + segBlocks);
        if (segments <= 0)
            throw new FetchException(FetchExceptionMode.INTERNAL_ERROR, "Cannot listen for non-positive number of segments: " + segments);
        this.fetcher = fetcher;
        this.storage = storage;
        this.localSalt = localSalt;
        this.persistent = persistent;
        int mainElementsPerKey = DEFAULT_MAIN_BLOOM_ELEMENTS_PER_KEY;
        mainBloomK = (int)(mainElementsPerKey * 0.7);
        // As in fred, multiplied as ints (so the check below can't catch an overflow).
        long elementsLong = unchecked(origSize * mainElementsPerKey);
        // REDFLAG: SIZE LIMIT: 3.36TB limit!
        if (elementsLong > int.MaxValue)
            throw new FetchException(FetchExceptionMode.TOO_BIG, "Cannot fetch splitfiles with more than " + int.MaxValue / mainElementsPerKey + " keys! (approx 3.3TB)");
        int mainSizeBits = (int)elementsLong; // counting filter
        mainSizeBits = (mainSizeBits + 7) & ~7; // round up to bytes
        mainBloomFilterSizeBytes = mainSizeBits / 8 * 2; // counting filter
        double acceptableFalsePositives = ACCEPTABLE_BLOOM_FALSE_POSITIVES_ALL_SEGMENTS / segments;
        int perSegmentBitsPerKey = (int)Math.Ceiling(Math.Log(acceptableFalsePositives) / Math.Log(0.6185));
        if (segBlocks > origSize) segBlocks = origSize;
        int perSegmentSize = perSegmentBitsPerKey * segBlocks;
        perSegmentSize = (perSegmentSize + 7) & ~7;
        perSegmentBloomFilterSizeBytes = perSegmentSize / 8;
        perSegmentK = BloomFilter.OptimialK(perSegmentSize, segBlocks);
        segmentFilters = MakeSegmentFilters(new byte[perSegmentBloomFilterSizeBytes * segments], segments);
        byte[] filterBuffer = new byte[mainBloomFilterSizeBytes];
        filter = new CountingBloomFilter(mainBloomFilterSizeBytes * 8 / 2, mainBloomK, filterBuffer);
        filter.SetWarnOnRemoveFromEmpty();
    }

    private BinaryBloomFilter[] MakeSegmentFilters(byte[] segmentsFilterBuffer, int segments)
    {
        var filters = new BinaryBloomFilter[segments];
        ByteBuffer baseBuffer = ByteBuffer.Wrap(segmentsFilterBuffer);
        int start = 0;
        int end = perSegmentBloomFilterSizeBytes;
        for (int i = 0; i < segments; i++)
        {
            baseBuffer.Position(start);
            baseBuffer.Limit(end);
            ByteBuffer slice = baseBuffer.Slice();
            filters[i] = new BinaryBloomFilter(slice, perSegmentBloomFilterSizeBytes * 8, perSegmentK);
            start += perSegmentBloomFilterSizeBytes;
            end += perSegmentBloomFilterSizeBytes;
        }
        return filters;
    }

    /// <summary>Restore from the static settings and the stored filters.</summary>
    /// <exception cref="StorageFormatException"/>
    public SplitFileFetcherKeyListener(SplitFileFetcherStorage storage, ISplitFileFetcherStorageCallback callback, IDataInput dis, bool persistent, bool newSalt)
    {
        this.storage = storage;
        fetcher = callback;
        this.persistent = persistent;
        localSalt = new byte[32];
        dis.ReadFully(localSalt);
        mainBloomFilterSizeBytes = dis.ReadInt();
        // FIXME (fred) impose an upper bound based on estimate of bits per key.
        if (mainBloomFilterSizeBytes < 0) throw new StorageFormatException("Bad main bloom filter size");
        mainBloomK = dis.ReadInt();
        if (mainBloomK < 1) throw new StorageFormatException("Bad main bloom filter K");
        perSegmentBloomFilterSizeBytes = dis.ReadInt();
        if (perSegmentBloomFilterSizeBytes < 0) throw new StorageFormatException("Bad per segment bloom filter size");
        perSegmentK = dis.ReadInt();
        if (perSegmentK < 0) throw new StorageFormatException("Bad per segment bloom filter K");
        int segments = storage.segments.Length;
        byte[] segmentsFilterBuffer = new byte[perSegmentBloomFilterSizeBytes * segments];
        try
        {
            storage.PreadChecksummed(storage.offsetSegmentBloomFilters, segmentsFilterBuffer, 0, segmentsFilterBuffer.Length);
        }
        catch (ChecksumFailedException e)
        {
            Logger.Error(this, "Checksummed read for segment filters at " + storage.offsetSegmentBloomFilters + " failed for " + this + ": " + e);
            mustRegenerateSegmentFilters = true;
        }
        segmentFilters = MakeSegmentFilters(segmentsFilterBuffer, segments);
        byte[] filterBuffer = new byte[mainBloomFilterSizeBytes];
        if (!newSalt)
        {
            try
            {
                storage.PreadChecksummed(storage.offsetMainBloomFilter, filterBuffer, 0, mainBloomFilterSizeBytes);
            }
            catch (ChecksumFailedException e)
            {
                Logger.Error(this, "Checksummed read for main filters at " + storage.offsetMainBloomFilter + " failed for " + this + ": " + e);
                mustRegenerateMainFilter = true;
            }
        }
        else mustRegenerateMainFilter = true;
        filter = new CountingBloomFilter(mainBloomFilterSizeBytes * 8 / 2, mainBloomK, filterBuffer);
        filter.SetWarnOnRemoveFromEmpty();
    }

    /// <summary>The SplitFileFetcher adds keys in whatever blocks are convenient.</summary>
    internal void AddKey(Key key, int segNo, IKeySalter salter)
    {
        lock (this)
        {
            if (finishedSetup && !(mustRegenerateMainFilter || mustRegenerateSegmentFilters)) throw new InvalidOperationException();
            if (mustRegenerateMainFilter || !finishedSetup)
            {
                byte[] saltedKey = salter.SaltKey(key);
                filter.AddKey(saltedKey);
            }
            if (mustRegenerateSegmentFilters || !finishedSetup)
            {
                byte[] localSalted = LocalSaltKey(key);
                segmentFilters[segNo].AddKey(localSalted);
            }
        }
    }

    internal void FinishedSetup()
    {
        lock (this) finishedSetup = true;
    }

    private byte[] LocalSaltKey(Key key)
    {
        MessageDigest md = SHA256.GetMessageDigest();
        md.Update(key.GetRoutingKey());
        md.Update(localSalt);
        return md.Digest();
    }

    /// <summary>The segment bloom filters only need to be written once, all at once, with a checksum.</summary>
    internal void InitialWriteSegmentBloomFilters(long fileOffset)
    {
        Stream cos = storage.WriteChecksummedTo(fileOffset, TotalSegmentBloomFiltersSize());
        foreach (BinaryBloomFilter segFilter in segmentFilters) segFilter.WriteTo(cos);
        cos.Dispose();
    }

    internal int TotalSegmentBloomFiltersSize() => perSegmentBloomFilterSizeBytes * segmentFilters.Length + storage.checksumLength;

    internal void MaybeWriteMainBloomFilter(long fileOffset)
    {
        lock (this)
        {
            if (!dirty) return;
            dirty = false;
        }
        InnerWriteMainBloomFilter(fileOffset);
    }

    /// <summary>Write the main filter, which does get updated, with a checksum.</summary>
    internal void InnerWriteMainBloomFilter(long fileOffset)
    {
        Stream cos = storage.WriteChecksummedTo(fileOffset, PaddedMainBloomFilterSize());
        filter.WriteTo(cos);
        cos.Dispose();
    }

    public int PaddedMainBloomFilterSize() => mainBloomFilterSizeBytes + storage.checksumLength;

    public bool ProbablyWantKey(Key key, byte[] saltedKey)
    {
        if (filter.CheckFilter(saltedKey))
        {
            byte[] salted = LocalSaltKey(key);
            for (int i = 0; i < segmentFilters.Length; i++)
                if (segmentFilters[i].CheckFilter(salted)) return true;
        }
        return false;
    }

    public short DefinitelyWantKey(Key key, byte[] saltedKey, ClientContext context)
    {
        // Caller has already called probablyWantKey(), so don't do it again.
        byte[] salted = LocalSaltKey(key);
        for (int i = 0; i < segmentFilters.Length; i++)
        {
            if (segmentFilters[i].CheckFilter(salted) && storage.segments[i].DefinitelyWantKey((NodeCHK)key))
                return fetcher.GetPriorityClass();
        }
        return -1;
    }

    /// <summary>Ignored: we don't use the cooldown *queue*.</summary>
    public SendableGet[]? GetRequestsForKey(Key key, byte[] saltedKey, ClientContext context) => null;

    public bool HandleBlock(Key key, byte[] saltedKey, IKeyBlock block, ClientContext context)
    {
        // Caller has already called probablyWantKey(), so don't do it again.
        bool found = false;
        byte[] salted = LocalSaltKey(key);
        if (logMINOR) Logger.Minor(this, "handleBlock(" + key + ") on " + this + " for " + fetcher, new Exception("debug"));
        for (int i = 0; i < segmentFilters.Length; i++)
        {
            bool match;
            lock (this) match = segmentFilters[i].CheckFilter(salted);
            if (match)
            {
                try
                {
                    found = storage.segments[i].OnGotKey((NodeCHK)key, (CHKBlock)block);
                }
                catch (IOException e)
                {
                    fetcher.FailOnDiskError(e);
                    return false;
                }
            }
        }
        if (found)
        {
            lock (this) dirty = true;
            filter.RemoveKey(saltedKey);
            if (persistent) storage.LazyWriteMetadata();
        }
        return found;
    }

    public bool Persistent() => persistent;

    public short GetPriorityClass() => fetcher.GetPriorityClass();

    /// <summary>FIXME (fred) remove. Only used by persistent fetches.</summary>
    public long CountKeys() => throw new NotSupportedException();

    public IHasKeyListener? GetHasKeyListener() => fetcher.GetHasKeyListener();

    public void OnRemove()
    {
        // Ignore.
    }

    public bool IsEmpty() => storage.HasFinished();

    public bool IsSSK() => false;

    public byte[]? GetWantedKey() => null;

    public void WriteStaticSettings(IDataOutput dos)
    {
        dos.Write(localSalt);
        dos.WriteInt(mainBloomFilterSizeBytes);
        dos.WriteInt(mainBloomK);
        dos.WriteInt(perSegmentBloomFilterSizeBytes);
        dos.WriteInt(perSegmentK);
    }

    public bool NeedsKeys() => mustRegenerateMainFilter || mustRegenerateSegmentFilters;

    public void AddedAllKeys()
    {
        mustRegenerateMainFilter = false;
        mustRegenerateSegmentFilters = false;
        finishedSetup = true;
    }
}
