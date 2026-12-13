using Freenet.Client.Events;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Tests;
using Xunit;
using static Freenet.Client.InsertContext;
using static Freenet.Tests.JUnit;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client.Async.Tests;

/// <summary>Port of SplitFileFetcherStorageTest.</summary>
[Collection("SplitFileStorage")]
public class SplitFileFetcherStorageTest
{
    // Setup code is considerable. See below for actual tests ...

    static DummyRandomSource random = new(1234);
    static readonly IKeySalter salt = new RoutingKeySalter();
    static readonly IBucketFactory bf = new ArrayBucketFactory();
    static readonly ILockableRandomAccessBufferFactory rafFactory = new ByteArrayRandomAccessBufferFactory();
    static readonly WaitableExecutor exec = new(new PooledExecutor());
    static readonly IPersistentJobRunner jobRunner = new DummyJobRunner(exec, null);
    static readonly ITicker ticker = new CheatingTicker(exec);
    static readonly MemoryLimitedJobRunner memoryLimitedJobRunner = new(9 * 1024 * 1024L, 20, exec, NativeThread.JAVA_PRIORITY_RANGE);
    const int BLOCK_SIZE = CHKBlock.DATA_LENGTH;
    private static readonly OnionFECCodec codec = new();
    private const int MAX_SEGMENT_SIZE = 256;
    const int KEY_LENGTH = 32;
    static readonly CompatibilityMode COMPATIBILITY_MODE = CompatibilityMode.COMPAT_1416;
    static FreenetURI URI = null!;
    private static readonly IList<COMPRESSOR_TYPE> NO_DECOMPRESSORS = [];

    private sealed class RoutingKeySalter : IKeySalter
    {
        public byte[] SaltKey(Key key) => key.GetRoutingKey();
    }

    public SplitFileFetcherStorageTest()
    {
        // Reset RNG for each test.
        random = new DummyRandomSource(1234);
        URI = FreenetURI.GenerateRandomCHK(random);
    }

    private sealed class SnoopingRafFactory(StorageCallback cb) : ILockableRandomAccessBufferFactory
    {
        public ILockableRandomAccessBuffer MakeRAF(long size)
        {
            ILockableRandomAccessBuffer t = rafFactory.MakeRAF(size);
            cb.SnoopRAF(t);
            return t;
        }

        public ILockableRandomAccessBuffer MakeRAF(byte[] initialContents, int offset, int size, bool readOnly)
        {
            ILockableRandomAccessBuffer t = rafFactory.MakeRAF(initialContents, offset, size, readOnly);
            cb.SnoopRAF(t);
            return t;
        }
    }

    internal sealed class TestSplitfile
    {
        internal readonly IBucket originalData;
        internal readonly Metadata metadata;
        internal readonly byte[][] dataBlocks;
        internal readonly byte[][] checkBlocks;
        internal readonly ClientCHK[] dataKeys;
        internal readonly ClientCHK[] checkKeys;
        internal readonly byte[] cryptoKey;
        internal readonly byte cryptoAlgorithm;
        private readonly int[]? segmentDataBlockCount;
        private readonly int[]? segmentCheckBlockCount;
        private readonly bool persistent;
        internal readonly MyKeysFetchingLocally fetchingKeys;

        private TestSplitfile(IBucket data, Metadata m, byte[][] originalDataBlocks, byte[][] originalCheckBlocks, ClientCHK[] dataKeys, ClientCHK[] checkKeys,
            byte[] cryptoKey, byte cryptoAlgorithm, int[]? segmentDataBlockCount, int[]? segmentCheckBlockCount, bool persistent)
        {
            originalData = data;
            metadata = m;
            dataBlocks = originalDataBlocks;
            checkBlocks = originalCheckBlocks;
            this.dataKeys = dataKeys;
            this.checkKeys = checkKeys;
            this.cryptoKey = cryptoKey;
            this.cryptoAlgorithm = cryptoAlgorithm;
            this.segmentDataBlockCount = segmentDataBlockCount;
            this.segmentCheckBlockCount = segmentCheckBlockCount;
            this.persistent = persistent;
            fetchingKeys = new MyKeysFetchingLocally();
        }

        internal void Free() => originalData.Free();

        internal static TestSplitfile ConstructSingleSegment(long size, int checkBlocks, bool persistent)
        {
            assertTrue(checkBlocks <= MAX_SEGMENT_SIZE);
            assertTrue(size < MAX_SEGMENT_SIZE * (long)BLOCK_SIZE);
            IBucket data = MakeRandomBucket(size);
            byte[][] originalDataBlocks = SplitAndPadBlocks(data, size);
            int dataBlocks = originalDataBlocks.Length;
            assertTrue(dataBlocks <= MAX_SEGMENT_SIZE);
            assertTrue(dataBlocks + checkBlocks <= MAX_SEGMENT_SIZE);
            byte[][] originalCheckBlocks = ConstructBlocks(checkBlocks);
            codec.Encode(originalDataBlocks, originalCheckBlocks, FalseArray(checkBlocks), BLOCK_SIZE);
            var cm = new ClientMetadata(null);
            // FIXME (fred) no hashes for now. No compression for now.
            byte[] cryptoKey = RandomKey();
            byte cryptoAlgorithm = Key.ALGO_AES_CTR_256_SHA256;
            ClientCHK[] dataKeys = MakeKeys(originalDataBlocks, cryptoKey, cryptoAlgorithm);
            ClientCHK[] checkKeys = MakeKeys(originalCheckBlocks, cryptoKey, cryptoAlgorithm);
            var m = new Metadata(SplitfileAlgorithm.ONION_STANDARD, dataKeys, checkKeys, dataBlocks,
                checkBlocks, 0, cm, size, null, null, size, false, null, null, size, size, dataBlocks,
                dataBlocks + checkBlocks, false, COMPATIBILITY_MODE, cryptoAlgorithm, cryptoKey, true, 0);
            // Make sure the metadata is reusable (also necessary as the above constructor doesn't set segments).
            IBucket metaBucket = m.ToBucket(bf);
            Metadata m1 = Metadata.Construct(metaBucket);
            IBucket copyBucket = m1.ToBucket(bf);
            assertTrue(BucketTools.EqualBuckets(metaBucket, copyBucket));
            metaBucket.Free();
            copyBucket.Free();
            return new TestSplitfile(data, m1, originalDataBlocks, originalCheckBlocks, dataKeys, checkKeys, cryptoKey, cryptoAlgorithm, null, null, persistent);
        }

        /// <summary>
        /// Create a multi-segment test splitfile. The per-segment block counts must be consistent
        /// with the other parameters, as the metadata format determines them.
        /// </summary>
        internal static TestSplitfile ConstructMultipleSegments(long size, int[] segmentDataBlockCount, int[] segmentCheckBlockCount,
            int segmentSize, int checkSegmentSize, int deductBlocksFromSegments, CompatibilityMode topCompatibilityMode)
        {
            int dataBlocks = Sum(segmentDataBlockCount);
            int checkBlocks = Sum(segmentCheckBlockCount);
            int segments = segmentDataBlockCount.Length;
            assertEquals((size + BLOCK_SIZE - 1) / BLOCK_SIZE, (long)dataBlocks);
            assertEquals(segments, segmentCheckBlockCount.Length);
            IBucket data = MakeRandomBucket(size);
            byte[][] originalDataBlocks = SplitAndPadBlocks(data, size);
            byte[][] originalCheckBlocks = ConstructBlocks(checkBlocks);
            int startDataBlock = 0;
            int startCheckBlock = 0;
            for (int seg = 0; seg < segments; seg++)
            {
                byte[][] segmentDataBlocks = originalDataBlocks[startDataBlock..(startDataBlock + segmentDataBlockCount[seg])];
                byte[][] segmentCheckBlocks = originalCheckBlocks[startCheckBlock..(startCheckBlock + segmentCheckBlockCount[seg])];
                codec.Encode(segmentDataBlocks, segmentCheckBlocks, FalseArray(segmentCheckBlocks.Length), BLOCK_SIZE);
                startDataBlock += segmentDataBlockCount[seg];
                startCheckBlock += segmentCheckBlockCount[seg];
            }
            var cm = new ClientMetadata(null);
            byte[] cryptoKey = RandomKey();
            byte cryptoAlgorithm = Key.ALGO_AES_CTR_256_SHA256;
            ClientCHK[] dataKeys = MakeKeys(originalDataBlocks, cryptoKey, cryptoAlgorithm);
            ClientCHK[] checkKeys = MakeKeys(originalCheckBlocks, cryptoKey, cryptoAlgorithm);
            var m = new Metadata(SplitfileAlgorithm.ONION_STANDARD, dataKeys, checkKeys, segmentSize,
                checkSegmentSize, deductBlocksFromSegments, cm, size, null, null, size, false, null, null,
                size, size, dataBlocks, dataBlocks + checkBlocks, false, topCompatibilityMode,
                cryptoAlgorithm, cryptoKey, true, 0);
            IBucket metaBucket = m.ToBucket(bf);
            Metadata m1 = Metadata.Construct(metaBucket);
            IBucket copyBucket = m1.ToBucket(bf);
            assertTrue(BucketTools.EqualBuckets(metaBucket, copyBucket));
            metaBucket.Free();
            copyBucket.Free();
            return new TestSplitfile(data, m1, originalDataBlocks, originalCheckBlocks, dataKeys, checkKeys,
                cryptoKey, cryptoAlgorithm, segmentDataBlockCount, segmentCheckBlockCount, false);
        }

        public CHKBlock EncodeDataBlock(int i) => ClientCHKBlock.EncodeSplitfileBlock(dataBlocks[i], cryptoKey, cryptoAlgorithm).GetBlock();

        public CHKBlock EncodeCheckBlock(int i) => ClientCHKBlock.EncodeSplitfileBlock(checkBlocks[i], cryptoKey, cryptoAlgorithm).GetBlock();

        public CHKBlock EncodeBlock(int block) => block < dataBlocks.Length ? EncodeDataBlock(block) : EncodeCheckBlock(block - dataBlocks.Length);

        public int FindCheckBlock(byte[] data, int start)
        {
            start++;
            for (int i = start; i < checkBlocks.Length; i++)
                if (ReferenceEquals(checkBlocks[i], data)) return i;
            for (int i = start; i < checkBlocks.Length; i++)
                if (checkBlocks[i].AsSpan().SequenceEqual(data)) return i;
            return -1;
        }

        public int FindDataBlock(byte[] data, int start)
        {
            start++;
            for (int i = start; i < dataBlocks.Length; i++)
                if (ReferenceEquals(dataBlocks[i], data)) return i;
            for (int i = start; i < dataBlocks.Length; i++)
                if (dataBlocks[i].AsSpan().SequenceEqual(data)) return i;
            return -1;
        }

        public StorageCallback CreateStorageCallback() => new(this);

        public SplitFileFetcherStorage CreateStorage(StorageCallback cb) => CreateStorage(cb, MakeFetchContext());

        public SplitFileFetcherStorage CreateStorage(StorageCallback cb, FetchContext ctx) =>
            new(metadata, cb, NO_DECOMPRESSORS, metadata.GetClientMetadata(), false,
                (short)COMPATIBILITY_MODE.Ordinal(), ctx, false, salt, URI, URI, true, [], random, bf,
                new SnoopingRafFactory(cb), jobRunner, ticker, memoryLimitedJobRunner, new CRCChecksumChecker(), persistent, null, null, fetchingKeys);

        /// <summary>Restore a splitfile fetcher from a file.</summary>
        public SplitFileFetcherStorage CreateStorage(StorageCallback cb, FetchContext ctx, ILockableRandomAccessBuffer raf)
        {
            assertTrue(persistent);
            return new SplitFileFetcherStorage(raf, false, cb, ctx, random, jobRunner, fetchingKeys, ticker, memoryLimitedJobRunner, new CRCChecksumChecker(), false, null!, false, false);
        }

        public FetchContext MakeFetchContext() => HighLevelSimpleClientImpl.MakeDefaultFetchContext(long.MaxValue, long.MaxValue, bf, new SimpleEventProducer());

        public void VerifyOutput(SplitFileFetcherStorage storage)
        {
            IStreamGenerator g = storage.StreamGenerator();
            IBucket @out = bf.MakeBucket(-1);
            using (Stream os = @out.GetOutputStream()) g.WriteTo(os, null!);
            assertTrue(BucketTools.EqualBuckets(originalData, @out));
            @out.Free();
        }

        public NodeCHK GetCHK(int block) => block < dataBlocks.Length ? dataKeys[block].GetNodeCHK() : checkKeys[block - dataBlocks.Length].GetNodeCHK();

        public int SegmentFor(int block)
        {
            int total = 0;
            // Must be consistent with the getCHK() counting: data blocks first then check blocks.
            for (int i = 0; i < segmentDataBlockCount!.Length; i++)
            {
                total += segmentDataBlockCount[i];
                if (block < total) return i;
            }
            for (int i = 0; i < segmentCheckBlockCount!.Length; i++)
            {
                total += segmentCheckBlockCount[i];
                if (block < total) return i;
            }
            return -1;
        }
    }

    public static ClientCHK[] MakeKeys(byte[][] blocks, byte[] cryptoKey, byte cryptoAlgorithm) =>
        blocks.Select(b => ClientCHKBlock.EncodeSplitfileBlock(b, cryptoKey, cryptoAlgorithm).GetClientKey()).ToArray();

    public static int Sum(int[] values) => values.Sum();

    internal sealed class StorageCallback : ISplitFileFetcherStorageCallback
    {
        internal readonly TestSplitfile splitfile;
        internal readonly bool[] encodedBlocks;
        private bool succeeded;
        private bool closed;
        private bool failed;
        private ILockableRandomAccessBuffer? raf;

        public StorageCallback(TestSplitfile splitfile)
        {
            this.splitfile = splitfile;
            encodedBlocks = new bool[splitfile.dataBlocks.Length + splitfile.checkBlocks.Length];
        }

        internal void SnoopRAF(ILockableRandomAccessBuffer t)
        {
            lock (this) raf = t;
        }

        internal ILockableRandomAccessBuffer GetRAF()
        {
            lock (this) return raf!;
        }

        public void OnSuccess()
        {
            lock (this)
            {
                succeeded = true;
                Monitor.PulseAll(this);
            }
        }

        public void OnClosed()
        {
            lock (this)
            {
                closed = true;
                Monitor.PulseAll(this);
            }
        }

        public short GetPriorityClass() => 0;

        public void FailOnDiskError(IOException e)
        {
            lock (this)
            {
                failed = true;
                Monitor.PulseAll(this);
            }
            Console.Error.WriteLine("Failed on disk error: " + e);
        }

        public void SetSplitfileBlocks(int requiredBlocks, int remainingBlocks)
        {
            assertEquals(requiredBlocks, splitfile.dataBlocks.Length);
            assertEquals(remainingBlocks, splitfile.checkBlocks.Length);
        }

        public void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max, byte[]? customSplitfileKey, bool compressed, bool bottomLayer, bool definitiveAnyway)
        {
            // Ignore. FIXME (fred)?
        }

        public void QueueHeal(byte[] data, byte[] cryptoKey, byte cryptoAlgorithm)
        {
            assertArrayEquals(cryptoKey, splitfile.cryptoKey);
            assertEquals(cryptoAlgorithm, splitfile.cryptoAlgorithm);
            int x = -1;
            bool progress = false;
            while ((x = splitfile.FindCheckBlock(data, x)) != -1)
            {
                lock (this) encodedBlocks[x + splitfile.dataBlocks.Length] = true;
                progress = true;
            }
            if (!progress)
            {
                // Data block?
                while ((x = splitfile.FindDataBlock(data, x)) != -1)
                {
                    lock (this) encodedBlocks[x] = true;
                    progress = true;
                }
            }
            if (!progress) fail("Queued healing block not in the original block list");
        }

        internal void MarkDownloadedBlock(int block)
        {
            lock (this) encodedBlocks[block] = true;
        }

        public void CheckFailed()
        {
            lock (this) assertFalse(failed);
        }

        public void WaitForFinished()
        {
            lock (this)
            {
                while (!(succeeded || failed)) Monitor.Wait(this);
            }
        }

        public void WaitForFailed()
        {
            lock (this)
            {
                while (!(succeeded || failed)) Monitor.Wait(this);
                assertTrue(failed);
            }
        }

        public void WaitForFree()
        {
            lock (this)
            {
                while (!closed) Monitor.Wait(this);
                assertTrue(succeeded);
                for (int i = 0; i < encodedBlocks.Length; i++) assertTrue("Block " + i + " not found or decoded", encodedBlocks[i]);
            }
        }

        public void OnFetchedBlock() { }

        public void Fail(FetchException fe)
        {
            lock (this)
            {
                failed = true;
                Monitor.PulseAll(this);
            }
        }

        public void OnFailedBlock() { }

        public void MaybeAddToBinaryBlob(ClientCHKBlock decodedBlock) { }

        public bool WantBinaryBlob() => false;

        public BaseSendableGet? GetSendableGet() => null;

        public void RestartedAfterDataCorruption() { }

        public void ClearCooldown() { }

        public void ReduceCooldown(long wakeupTime) { }

        public IHasKeyListener? GetHasKeyListener() => null;

        public void FailOnDiskError(ChecksumFailedException e)
        {
            lock (this)
            {
                failed = true;
                Monitor.PulseAll(this);
            }
        }

        public IKeySalter GetSalter() => salt;

        public void OnResume(int succeeded, int failed, ClientMetadata mimeType, long finalSize) { }
    }

    public static IBucket MakeRandomBucket(long size)
    {
        IBucket b = bf.MakeBucket(size);
        BucketTools.Fill(b, random, size);
        return b;
    }

    public static byte[][] SplitAndPadBlocks(IBucket data, long size)
    {
        int n = (int)((size + BLOCK_SIZE - 1) / BLOCK_SIZE);
        byte[][] blocks = new byte[n][];
        using var dis = new DataInputStream(data.GetInputStream());
        for (int i = 0; i < n; i++)
        {
            blocks[i] = new byte[BLOCK_SIZE];
            if (i < n - 1) dis.ReadFully(blocks[i]);
            else
            {
                int length = (int)(size - i * BLOCK_SIZE);
                dis.ReadFully(blocks[i], 0, length);
                // Now pad it ...
                blocks[i] = BucketTools.Pad(blocks[i], BLOCK_SIZE, length);
            }
        }
        return blocks;
    }

    public static byte[] RandomKey()
    {
        byte[] buf = new byte[KEY_LENGTH];
        random.NextBytes(buf);
        return buf;
    }

    public static bool[] FalseArray(int checkBlocks) => new bool[checkBlocks];

    public static byte[][] ConstructBlocks(int n)
    {
        byte[][] blocks = new byte[n][];
        for (int i = 0; i < n; i++) blocks[i] = new byte[BLOCK_SIZE];
        return blocks;
    }

    // Actual tests ...

    [Fact]
    public void testSingleSegment()
    {
        // (1 data, 2 check) is not tested: it just copies the data block to the check blocks.
        TestSingleSegment(2, 1, BLOCK_SIZE * 2);
        TestSingleSegment(2, 1, BLOCK_SIZE + 1);
        TestSingleSegment(2, 2, BLOCK_SIZE * 2);
        TestSingleSegment(2, 2, BLOCK_SIZE + 1);
        TestSingleSegment(2, 3, BLOCK_SIZE * 2);
        TestSingleSegment(2, 3, BLOCK_SIZE + 1);
        TestSingleSegment(128, 128, BLOCK_SIZE * 128);
        TestSingleSegment(128, 128, BLOCK_SIZE * 128 - 1);
        TestSingleSegment(129, 127, BLOCK_SIZE * 129);
        TestSingleSegment(129, 127, BLOCK_SIZE * 129 - 1);
        TestSingleSegment(127, 129, BLOCK_SIZE * 127);
        TestSingleSegment(127, 129, BLOCK_SIZE * 127 - 1);
    }

    private void TestSingleSegment(int dataBlocks, int checkBlocks, long size)
    {
        assertTrue(dataBlocks * (long)BLOCK_SIZE >= size);
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(size, checkBlocks, false);
        TestDataBlocksOnly(test);
        if (checkBlocks >= dataBlocks) TestCheckBlocksOnly(test);
        TestRandomMixture(test);
        test.Free();
    }

    private void FinishAndVerify(TestSplitfile test, StorageCallback cb, SplitFileFetcherStorage storage, params SplitFileFetcherSegmentStorage[] segments)
    {
        cb.CheckFailed();
        foreach (var segment in segments) assertTrue(segment.HasStartedDecode());
        cb.CheckFailed();
        foreach (var segment in segments) WaitForDecode(segment);
        cb.CheckFailed();
        cb.WaitForFinished();
        cb.CheckFailed();
        test.VerifyOutput(storage);
        cb.CheckFailed();
        storage.FinishedFetcher();
        cb.CheckFailed();
        foreach (var segment in segments) WaitForFinished(segment);
        cb.CheckFailed();
        cb.WaitForFree();
        cb.CheckFailed();
    }

    private void TestDataBlocksOnly(TestSplitfile test)
    {
        StorageCallback cb = test.CreateStorageCallback();
        SplitFileFetcherStorage storage = test.CreateStorage(cb);
        SplitFileFetcherSegmentStorage segment = storage.segments[0];
        for (int i = 0; i < test.checkBlocks.Length; i++) segment.OnNonFatalFailure(test.dataBlocks.Length + i);
        for (int i = 0; i < test.dataBlocks.Length; i++)
        {
            assertFalse(segment.HasStartedDecode());
            assertTrue(segment.OnGotKey(test.dataKeys[i].GetNodeCHK(), test.EncodeDataBlock(i)));
            cb.MarkDownloadedBlock(i);
        }
        FinishAndVerify(test, cb, storage, segment);
    }

    private void TestCheckBlocksOnly(TestSplitfile test)
    {
        StorageCallback cb = test.CreateStorageCallback();
        SplitFileFetcherStorage storage = test.CreateStorage(cb);
        SplitFileFetcherSegmentStorage segment = storage.segments[0];
        for (int i = 0; i < test.dataBlocks.Length; i++) segment.OnNonFatalFailure(i);
        for (int i = test.dataBlocks.Length; i < test.checkBlocks.Length; i++) segment.OnNonFatalFailure(i + test.dataBlocks.Length);
        for (int i = 0; i < test.dataBlocks.Length /* only need that many to decode */; i++)
        {
            assertFalse(segment.HasStartedDecode());
            assertTrue(segment.OnGotKey(test.checkKeys[i].GetNodeCHK(), test.EncodeCheckBlock(i)));
            cb.MarkDownloadedBlock(i + test.dataBlocks.Length);
        }
        FinishAndVerify(test, cb, storage, segment);
    }

    private void TestRandomMixture(TestSplitfile test)
    {
        StorageCallback cb = test.CreateStorageCallback();
        SplitFileFetcherStorage storage = test.CreateStorage(cb);
        SplitFileFetcherSegmentStorage segment = storage.segments[0];
        FetchRandomBlocks(test, cb, segment);
        FinishAndVerify(test, cb, storage, segment);
    }

    private static void FetchRandomBlocks(TestSplitfile test, StorageCallback cb, SplitFileFetcherSegmentStorage segment)
    {
        int total = test.dataBlocks.Length + test.checkBlocks.Length;
        for (int i = 0; i < total; i++) segment.OnNonFatalFailure(i); // We want healing on all blocks that aren't found.
        bool[] hits = new bool[total];
        for (int i = 0; i < test.dataBlocks.Length; i++)
        {
            int block;
            do
            {
                block = random.NextInt(total);
            } while (hits[block]);
            hits[block] = true;
            assertFalse(segment.HasStartedDecode());
            assertTrue(segment.OnGotKey(test.GetCHK(block), test.EncodeBlock(block)));
            cb.MarkDownloadedBlock(block);
        }
    }

    [Fact]
    public void testMultiSegment()
    {
        // We have to be consistent with the format, but we can play with the segment sizes to some degree.
        // Simplest case: Same number of blocks in each segment. 2 blocks in each of 2 segments.
        TestMultiSegment(32768 * 4, [2, 2], [3, 3], 2, 3, 0, CompatibilityMode.COMPAT_1416);
        TestMultiSegment(32768 * 4 - 1, [2, 2], [3, 3], 2, 3, 0, CompatibilityMode.COMPAT_1416);
        // 3 blocks in 3 segments
        TestMultiSegment(32768 * 9 - 1, [3, 3, 3], [4, 4, 4], 3, 4, 0, CompatibilityMode.COMPAT_1416);
        // Deduct blocks. This is how we handle this situation in modern splitfiles.
        TestMultiSegment(32768 * 7 - 1, [3, 2, 2], [4, 4, 4], 3, 4, 2, CompatibilityMode.COMPAT_1416);
        // Sharp truncation. This is how we used to handle non-divisible numbers...
        TestMultiSegment(32768 * 9 - 1, [7, 2], [7, 2], 7, 7, 0, CompatibilityMode.COMPAT_1416);
    }

    private void TestMultiSegment(long size, int[] segmentDataBlockCount, int[] segmentCheckBlockCount, int segmentSize, int checkSegmentSize,
        int deductBlocksFromSegments, CompatibilityMode topCompatibilityMode)
    {
        TestSplitfile test = TestSplitfile.ConstructMultipleSegments(size, segmentDataBlockCount, segmentCheckBlockCount, segmentSize, checkSegmentSize,
            deductBlocksFromSegments, topCompatibilityMode);
        TestRandomMixtureMultiSegment(test);
        test.Free();
    }

    private void TestRandomMixtureMultiSegment(TestSplitfile test)
    {
        StorageCallback cb = test.CreateStorageCallback();
        SplitFileFetcherStorage storage = test.CreateStorage(cb);
        int total = test.dataBlocks.Length + test.checkBlocks.Length;
        foreach (SplitFileFetcherSegmentStorage segment in storage.segments)
            for (int i = 0; i < segment.TotalBlocks(); i++) segment.OnNonFatalFailure(i);
        bool[] hits = new bool[total];
        for (int i = 0; i < test.dataBlocks.Length; i++)
        {
            int block;
            do
            {
                block = random.NextInt(total);
            } while (hits[block]);
            hits[block] = true;
            SplitFileFetcherSegmentStorage segment = storage.segments[test.SegmentFor(block)];
            if (segment.HasStartedDecode())
            {
                i--;
                continue;
            }
            assertTrue(segment.OnGotKey(test.GetCHK(block), test.EncodeBlock(block)));
            cb.MarkDownloadedBlock(block);
        }
        FinishAndVerify(test, cb, storage, storage.segments);
    }

    private static void WaitForFinished(SplitFileFetcherSegmentStorage segment)
    {
        while (!segment.IsFinished())
        {
            assertFalse(segment.HasFailed());
            Thread.Sleep(1);
        }
    }

    private static void WaitForDecode(SplitFileFetcherSegmentStorage segment)
    {
        while (!segment.HasSucceeded())
        {
            assertFalse(segment.HasFailed());
            Thread.Sleep(1);
        }
    }

    internal sealed class MyKeysFetchingLocally : IKeysFetchingLocally
    {
        private readonly HashSet<Key> keys = new();

        public long CheckRecentlyFailed(Key key, bool realTime) => 0;

        public bool HasKey(Key key, BaseSendableGet? getterWaiting)
        {
            lock (keys) return keys.Contains(key);
        }

        public bool HasInsert(ISendableRequestItemKey token) => false;

        public void Add(Key k)
        {
            lock (keys) keys.Add(k);
        }

        public void Clear()
        {
            lock (keys) keys.Clear();
        }
    }

    [Fact]
    public void testChooseKeyOneTry()
    {
        int dataBlocks = 3, checkBlocks = 3;
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(dataBlocks * BLOCK_SIZE, checkBlocks, false);
        StorageCallback cb = test.CreateStorageCallback();
        FetchContext ctx = test.MakeFetchContext();
        ctx.maxSplitfileBlockRetries = 0;
        SplitFileFetcherStorage storage = test.CreateStorage(cb, ctx);
        bool[] tried = new bool[dataBlocks + checkBlocks];
        InnerChooseKeyTest(dataBlocks, checkBlocks, storage.segments[0], tried, test, false);
        assertNull(storage.ChooseRandomKey());
        cb.WaitForFailed();
    }

    private static void InnerChooseKeyTest(int dataBlocks, int checkBlocks, SplitFileFetcherSegmentStorage storage, bool[] tried, TestSplitfile test, bool cooldown)
    {
        MyKeysFetchingLocally keys = test.fetchingKeys;
        keys.Clear();
        for (int i = 0; i < dataBlocks + checkBlocks; i++)
        {
            int chosen = storage.ChooseRandomKey();
            assertTrue(chosen != -1);
            assertFalse(tried[chosen]);
            tried[chosen] = true;
            keys.Add(test.GetCHK(chosen));
        }
        // Every block has been tried.
        foreach (bool b in tried) assertTrue(b);
        if (cooldown)
        {
            assertEquals(storage.ChooseRandomKey(), -1);
            // In infinite cooldown, waiting for all requests to complete.
            assertEquals(storage.GetOverallCooldownTime(), long.MaxValue);
        }
        // Every request is running. When we complete a request, we remove it from
        // KeysFetchingLocally *and* call onNonFatalFailure. This will reset the cooldown.
        for (int i = 0; i < dataBlocks + checkBlocks; i++) storage.OnNonFatalFailure(i);
        if (!cooldown)
        {
            // Cleared cooldown, if any.
            assertEquals(storage.GetOverallCooldownTime(), 0L);
        }
        assertTrue(storage.GetOverallCooldownTime() != long.MaxValue || storage.HasFailed());
        // Now all the requests have completed, the keys are no longer being fetched.
        keys.Clear();
    }

    [Fact]
    public void testChooseKeyThreeTries()
    {
        int dataBlocks = 3, checkBlocks = 3;
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(dataBlocks * BLOCK_SIZE, checkBlocks, false);
        StorageCallback cb = test.CreateStorageCallback();
        FetchContext ctx = test.MakeFetchContext();
        ctx.maxSplitfileBlockRetries = 2;
        SplitFileFetcherStorage storage = test.CreateStorage(cb, ctx);
        for (int i = 0; i < 3; i++)
        {
            bool[] tried = new bool[dataBlocks + checkBlocks];
            InnerChooseKeyTest(dataBlocks, checkBlocks, storage.segments[0], tried, test, false);
        }
        assertNull(storage.ChooseRandomKey());
        cb.WaitForFailed();
    }

    [Fact]
    public void testChooseKeyCooldown()
    {
        int dataBlocks = 3, checkBlocks = 3;
        int COOLDOWN_TIME = 200;
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(dataBlocks * BLOCK_SIZE, checkBlocks, false);
        StorageCallback cb = test.CreateStorageCallback();
        FetchContext ctx = test.MakeFetchContext();
        ctx.maxSplitfileBlockRetries = 5;
        ctx.SetCooldownRetries(3);
        ctx.SetCooldownTime(COOLDOWN_TIME, true);
        SplitFileFetcherStorage storage = test.CreateStorage(cb, ctx);
        // 3 tries for each block.
        long now = Java.CurrentTimeMillis();
        for (int i = 0; i < 3; i++)
        {
            bool[] tried = new bool[dataBlocks + checkBlocks];
            InnerChooseKeyTest(dataBlocks, checkBlocks, storage.segments[0], tried, test, true);
        }
        assertTrue(storage.segments[0].GetOverallCooldownTime() > now);
        assertNotEquals(long.MaxValue, storage.segments[0].GetOverallCooldownTime());
        // Now in cooldown.
        test.fetchingKeys.Clear();
        assertNull(storage.ChooseRandomKey());
        Thread.Sleep(COOLDOWN_TIME + COOLDOWN_TIME / 2 + 1);
        cb.CheckFailed();
        // Should be out of cooldown now.
        for (int i = 0; i < 3; i++)
        {
            bool[] tried = new bool[dataBlocks + checkBlocks];
            InnerChooseKeyTest(dataBlocks, checkBlocks, storage.segments[0], tried, test, true);
        }
        // Now it should fail.
        cb.WaitForFailed();
    }

    [Fact]
    public void testWriteReadSegmentKeys()
    {
        int dataBlocks = 3, checkBlocks = 3;
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(dataBlocks * BLOCK_SIZE, checkBlocks, true);
        StorageCallback cb = test.CreateStorageCallback();
        SplitFileFetcherStorage storage = test.CreateStorage(cb);
        SplitFileFetcherSegmentStorage segment = storage.segments[0];
        SplitFileSegmentKeys keys = segment.GetSegmentKeys();
        SplitFileSegmentKeys moreKeys = segment.ReadSegmentKeys();
        assertEquals(keys, moreKeys);
        storage.Close();
    }

    /// <summary>Test persistence: Create and then reload. Don't do anything.</summary>
    [Fact]
    public void testPersistenceReload()
    {
        int dataBlocks = 2;
        int checkBlocks = 3;
        long size = 32768 * 2 - 1;
        assertTrue(dataBlocks * (long)BLOCK_SIZE >= size);
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(size, checkBlocks, true);
        StorageCallback cb = test.CreateStorageCallback();
        SplitFileFetcherStorage storage = CreateSplitFileFetcherStorageTwice(test, cb);
        storage.Close();
    }

    [Fact]
    public void testPersistenceReloadThenFetch()
    {
        long size = 32768 * 2 - 1;
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(size, 3, true);
        StorageCallback cb = test.CreateStorageCallback();
        SplitFileFetcherStorage storage = CreateSplitFileFetcherStorageTwice(test, cb);
        SplitFileFetcherSegmentStorage segment = storage.segments[0];
        assertFalse(segment.CorruptMetadata());
        FetchRandomBlocks(test, cb, segment);
        FinishAndVerify(test, cb, storage, segment);
    }

    [Fact]
    public void testPersistenceReloadThenChooseKey()
    {
        int dataBlocks = 2;
        int checkBlocks = 3;
        long size = 32768 * 2 - 1;
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(size, checkBlocks, true);
        StorageCallback cb = test.CreateStorageCallback();
        FetchContext ctx = test.MakeFetchContext();
        ctx.maxSplitfileBlockRetries = 2;
        test.CreateStorage(cb, ctx);
        // No need to shutdown the old storage.
        SplitFileFetcherStorage storage = test.CreateStorage(cb, ctx, cb.GetRAF());
        for (int i = 0; i < 3; i++)
        {
            bool[] tried = new bool[dataBlocks + checkBlocks];
            InnerChooseKeyTest(dataBlocks, checkBlocks, storage.segments[0], tried, test, false);
        }
        test.fetchingKeys.Clear();
        assertNull(storage.ChooseRandomKey());
        cb.WaitForFailed();
    }

    [Fact]
    public void testPersistenceReloadBetweenChooseKey()
    {
        int dataBlocks = 2;
        int checkBlocks = 3;
        long size = 32768 * 2 - 1;
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(size, checkBlocks, true);
        StorageCallback cb = test.CreateStorageCallback();
        FetchContext ctx = test.MakeFetchContext();
        ctx.maxSplitfileBlockRetries = 2;
        test.CreateStorage(cb, ctx);
        SplitFileFetcherStorage storage = test.CreateStorage(cb, ctx, cb.GetRAF());
        for (int i = 0; i < 3; i++)
        {
            bool[] tried = new bool[dataBlocks + checkBlocks];
            InnerChooseKeyTest(dataBlocks, checkBlocks, storage.segments[0], tried, test, false);
            // Reload.
            exec.WaitForIdle();
            try
            {
                storage = test.CreateStorage(cb, ctx, cb.GetRAF());
                assertTrue(i != 2);
                storage.Start(false);
            }
            catch (FetchException)
            {
                if (i != 2) throw; // Already failed on the final iteration, otherwise is an error.
                return;
            }
        }
        test.fetchingKeys.Clear();
        assertNull(storage.ChooseRandomKey());
        cb.WaitForFailed();
    }

    [Fact]
    public void testPersistenceReloadBetweenFetches()
    {
        long size = 32768 * 2 - 1;
        TestSplitfile test = TestSplitfile.ConstructSingleSegment(size, 3, true);
        StorageCallback cb = test.CreateStorageCallback();
        SplitFileFetcherStorage storage = CreateSplitFileFetcherStorageTwice(test, cb);
        SplitFileFetcherSegmentStorage segment = storage.segments[0];
        assertFalse(segment.CorruptMetadata());
        int total = test.dataBlocks.Length + test.checkBlocks.Length;
        for (int i = 0; i < total; i++) segment.OnNonFatalFailure(i);
        bool[] hits = new bool[total];
        for (int i = 0; i < test.dataBlocks.Length; i++)
        {
            int block;
            do
            {
                block = random.NextInt(total);
            } while (hits[block]);
            hits[block] = true;
            assertFalse(segment.HasStartedDecode());
            assertTrue(segment.OnGotKey(test.GetCHK(block), test.EncodeBlock(block)));
            cb.MarkDownloadedBlock(block);
            if (i != test.dataBlocks.Length - 1)
            {
                // Reload.
                exec.WaitForIdle();
                storage = test.CreateStorage(cb, test.MakeFetchContext(), cb.GetRAF());
                segment = storage.segments[0];
                storage.Start(false);
            }
        }
        FinishAndVerify(test, cb, storage, segment);
    }

    private static SplitFileFetcherStorage CreateSplitFileFetcherStorageTwice(TestSplitfile test, StorageCallback cb)
    {
        test.CreateStorage(cb);
        // No need to shutdown the old storage.
        return test.CreateStorage(cb, test.MakeFetchContext(), cb.GetRAF());
    }
}
