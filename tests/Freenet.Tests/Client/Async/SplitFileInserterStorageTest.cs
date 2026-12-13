using Freenet.Client.Events;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.IO.Tests;
using Freenet.Support.Tests;
using Freenet.Tests;
using Xunit;
using static Freenet.Client.Async.SplitFileInserterSegmentStorage;
using static Freenet.Client.Async.SplitFileInserterStorage;
using static Freenet.Client.InsertContext;
using static Freenet.Client.InsertException;
using static Freenet.Tests.JUnit;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client.Async.Tests;

/// <summary>Port of SplitFileInserterStorageTest.</summary>
[Collection("SplitFileStorage")]
public class SplitFileInserterStorageTest : IDisposable
{
    readonly ILockableRandomAccessBufferFactory smallRAFFactory = new ByteArrayRandomAccessBufferFactory();
    readonly FilenameGenerator fg;
    readonly IPersistentFileTracker persistentFileTracker;
    readonly ILockableRandomAccessBufferFactory bigRAFFactory;
    readonly IBucketFactory smallBucketFactory;
    readonly IBucketFactory bigBucketFactory;
    readonly string dir;
    readonly InsertContext baseContext;
    readonly WaitableExecutor executor;
    readonly ITicker ticker;
    readonly byte cryptoAlgorithm = Key.ALGO_AES_CTR_256_SHA256;
    readonly byte[] cryptoKey;
    readonly ChecksumChecker checker;
    readonly MemoryLimitedJobRunner memoryLimitedJobRunner;
    readonly IPersistentJobRunner jobRunner;
    readonly IKeySalter salt = new RoutingKeySalter();
    private readonly FreenetURI URI;
    private readonly JavaRandom random;
    private long size;
    private readonly MyCallback cb;
    private ILockableRandomAccessBuffer data;
    private HashResult[] hashes;
    private readonly MyKeysFetchingLocally keys;
    private readonly InsertContext context;

    private sealed class RoutingKeySalter : IKeySalter
    {
        public byte[] SaltKey(Key key) => key.GetRoutingKey();
    }

    public SplitFileInserterStorageTest()
    {
        dir = Path.Combine(Path.GetTempPath(), "split-file-inserter-storage-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        executor = new WaitableExecutor(new PooledExecutor());
        ticker = new CheatingTicker(executor);
        RandomSource r = new DummyRandomSource(12345);
        fg = new FilenameGenerator(r, true, dir, "freenet-test");
        persistentFileTracker = new TrivialPersistentFileTracker(dir, fg);
        bigRAFFactory = new PooledFileRandomAccessBufferFactory(fg, r);
        smallBucketFactory = new ArrayBucketFactory();
        bigBucketFactory = new TempBucketFactory(executor, fg, 0, 0, r, false, 0, null!);
        baseContext = HighLevelSimpleClientImpl.MakeDefaultInsertContext(bigBucketFactory, new SimpleEventProducer());
        cryptoKey = new byte[32];
        r.NextBytes(cryptoKey);
        checker = new CRCChecksumChecker();
        memoryLimitedJobRunner = new MemoryLimitedJobRunner(9 * 1024 * 1024L, 20, executor, NativeThread.JAVA_PRIORITY_RANGE);
        jobRunner = new DummyJobRunner(executor, null);
        URI = FreenetURI.GenerateRandomCHK(r);
        random = new JavaRandom(12121);
        size = 65536; // Exact multiple, so no last block
        cb = new MyCallback();
        data = GenerateData(random, size);
        hashes = GetHashes(data);
        keys = new MyKeysFetchingLocally();
        context = baseContext.Clone();
    }

    public void Dispose() => FileUtil.RemoveAll(dir);

    private sealed class MyCallback : ISplitFileInserterStorageCallback
    {
        private bool finishedEncode;
        private bool hasKeys;
        private bool succeededInsert;
        private InsertException? failed;

        public void OnFinishedEncode()
        {
            lock (this)
            {
                finishedEncode = true;
                Monitor.PulseAll(this);
            }
        }

        public void OnHasKeys()
        {
            lock (this)
            {
                hasKeys = true;
                Monitor.PulseAll(this);
            }
        }

        public void EncodingProgress() { }

        private void CheckFailed()
        {
            if (failed != null) throw failed;
        }

        private void WaitFor(Func<bool> condition)
        {
            lock (this)
            {
                while (!condition())
                {
                    CheckFailed();
                    Monitor.Wait(this);
                }
            }
        }

        public void WaitForFinishedEncode() => WaitFor(() => finishedEncode);

        public void WaitForHasKeys() => WaitFor(() => hasKeys);

        public void OnSucceeded(Metadata metadata)
        {
            lock (this)
            {
                succeededInsert = true;
                Monitor.PulseAll(this);
            }
        }

        public void WaitForSucceededInsert() => WaitFor(() => succeededInsert);

        public void OnFailed(InsertException e)
        {
            lock (this)
            {
                failed = e;
                Monitor.PulseAll(this);
            }
        }

        public void OnInsertedBlock() { }

        public void ClearCooldown() { }

        public bool HasFailed()
        {
            lock (this) return failed != null;
        }

        public bool HasFinishedEncode()
        {
            lock (this) return finishedEncode;
        }

        public short GetPriorityClass() => 0;
    }

    [Fact]
    public void testSmallSplitfileNoLastBlock()
    {
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, baseContext.Clone(), cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        AssertProperSegmentStateAndGet(storage);
    }

    [Fact]
    public void testSmallSplitfileWithLastBlock()
    {
        byte[] originalData = new byte[(int)size];
        random.NextBytes(originalData);
        data = smallRAFFactory.MakeRAF(originalData, 0, originalData.Length, true);
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, baseContext.Clone(), cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        // Now check the data blocks...
        AssertProperSegmentStateAndGet(storage);
        assertArrayEquals(storage.ReadSegmentDataBlock(0, 0), originalData[..CHKBlock.DATA_LENGTH]);
        int truncateLength = (int)(size % CHKBlock.DATA_LENGTH);
        long offsetLastBlock = size - truncateLength;
        byte[] buf = storage.ReadSegmentDataBlock(0, 1);
        assertEquals(CHKBlock.DATA_LENGTH, buf.Length);
        byte[] truncated = buf[..truncateLength];
        byte[] originalLastBlock = originalData[(int)offsetLastBlock..];
        assertEquals(originalLastBlock.Length, truncated.Length);
        assertArrayEquals(originalLastBlock, truncated);
        assertEquals(Status.ENCODED, storage.GetStatus());
    }

    [Fact]
    public void testSmallSplitfileHasKeys()
    {
        context.earlyEncode = true;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        AssertProperSegmentStateAndGet(storage);
        cb.WaitForHasKeys();
        for (int i = 0; i < storage.segments[0].dataBlockCount + storage.segments[0].checkBlockCount + storage.segments[0].crossCheckBlockCount; i++)
            storage.segments[0].ReadKey(i);
        storage.EncodeMetadata();
        assertEquals(Status.ENCODED, storage.GetStatus());
    }

    [Fact]
    public void testSmallSplitfileCompletion()
    {
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(storage);
        for (int i = 0; i < segment.totalBlockCount; i++) segment.OnInsertedBlock(i, segment.EncodeBlock(i).GetClientKey());
        cb.WaitForSucceededInsert();
        assertEquals(Status.SUCCEEDED, storage.GetStatus());
    }

    private void ChooseAndSucceedAll(SplitFileInserterSegmentStorage segment)
    {
        bool[] chosenBlocks = new bool[segment.totalBlockCount];
        for (int i = 0; i < segment.totalBlockCount; i++)
        {
            BlockInsert? chosen = segment.ChooseBlock();
            assertNotNull(chosen);
            keys.AddInsert(chosen!);
            assertFalse(chosenBlocks[chosen!.blockNumber]);
            chosenBlocks[chosen.blockNumber] = true;
            segment.OnInsertedBlock(chosen.blockNumber, segment.EncodeBlock(chosen.blockNumber).GetClientKey());
        }
    }

    [Fact]
    public void testSmallSplitfileChooseCompletion()
    {
        context.maxInsertRetries = 2;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(storage);
        bool[] chosenBlocks = new bool[segment.totalBlockCount];
        // Choose and fail all blocks.
        for (int i = 0; i < segment.totalBlockCount; i++)
        {
            BlockInsert? chosen = segment.ChooseBlock();
            assertNotNull(chosen);
            keys.AddInsert(chosen!);
            assertFalse(chosenBlocks[chosen!.blockNumber]);
            chosenBlocks[chosen.blockNumber] = true;
            segment.OnFailure(chosen.blockNumber, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        }
        keys.Clear();
        ChooseAndSucceedAll(segment);
        cb.WaitForSucceededInsert();
        assertEquals(Status.SUCCEEDED, storage.GetStatus());
    }

    private void ChooseCooldownTest(InsertExceptionMode failMode)
    {
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(storage);
        bool[] chosenBlocks = new bool[segment.totalBlockCount];
        assertFalse(storage.NoBlocksToSend());
        // Choose all blocks.
        for (int i = 0; i < segment.totalBlockCount; i++)
        {
            BlockInsert? chosen = segment.ChooseBlock();
            assertNotNull(chosen);
            keys.AddInsert(chosen!);
            assertFalse(chosenBlocks[chosen!.blockNumber]);
            chosenBlocks[chosen.blockNumber] = true;
        }
        assertNull(storage.ChooseBlock());
        assertTrue(storage.NoBlocksToSend());
        for (int i = 0; i < segment.totalBlockCount; i++)
        {
            segment.OnFailure(i, new InsertException(failMode));
            assertFalse(storage.NoBlocksToSend());
        }
        keys.Clear();
        ChooseAndSucceedAll(segment);
        cb.WaitForSucceededInsert();
        assertEquals(Status.SUCCEEDED, storage.GetStatus());
    }

    [Fact]
    public void testSmallSplitfileChooseCooldown()
    {
        context.maxInsertRetries = 2;
        context.consecutiveRNFsCountAsSuccess = 2;
        ChooseCooldownTest(InsertExceptionMode.ROUTE_NOT_FOUND);
    }

    [Fact]
    public void testSmallSplitfileChooseCooldownNotRNF()
    {
        context.maxInsertRetries = 2;
        // We need to test this path too.
        ChooseCooldownTest(InsertExceptionMode.REJECTED_OVERLOAD);
    }

    [Fact]
    public void testSmallSplitfileConsecutiveRNFsHack()
    {
        context.maxInsertRetries = 0;
        context.consecutiveRNFsCountAsSuccess = 2;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(storage);
        bool[] chosenBlocks = new bool[segment.totalBlockCount];
        // First RNF.
        for (int i = 0; i < segment.totalBlockCount; i++)
        {
            BlockInsert? chosen = segment.ChooseBlock();
            assertNotNull(chosen);
            keys.AddInsert(chosen!);
            assertFalse(chosenBlocks[chosen!.blockNumber]);
            chosenBlocks[chosen.blockNumber] = true;
            segment.SetKey(chosen.blockNumber, segment.EncodeBlock(chosen.blockNumber).GetClientKey());
            segment.OnFailure(chosen.blockNumber, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        }
        chosenBlocks = new bool[segment.totalBlockCount];
        // Second RNF.
        keys.Clear();
        for (int i = 0; i < segment.totalBlockCount; i++)
        {
            BlockInsert? chosen = segment.ChooseBlock();
            assertNotNull(chosen);
            keys.AddInsert(chosen!);
            assertFalse(chosenBlocks[chosen!.blockNumber]);
            chosenBlocks[chosen.blockNumber] = true;
            segment.OnFailure(chosen.blockNumber, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        }
        // Should count as success at this point.
        cb.WaitForSucceededInsert();
        assertEquals(Status.SUCCEEDED, storage.GetStatus());
    }

    [Fact]
    public void testSmallSplitfileConsecutiveRNFsHackFailure()
    {
        // Do 2 RNFs and then a RejectedOverload. Should fail at that point.
        context.maxInsertRetries = 2;
        context.consecutiveRNFsCountAsSuccess = 3;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(storage);
        segment.SetKey(0, segment.EncodeBlock(0).GetClientKey());
        segment.OnFailure(0, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        assertEquals(Status.ENCODED, storage.GetStatus());
        segment.OnFailure(0, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        assertEquals(Status.ENCODED, storage.GetStatus());
        segment.OnFailure(0, new InsertException(InsertExceptionMode.REJECTED_OVERLOAD));
        InsertException e = assertThrows<InsertException>(cb.WaitForSucceededInsert);
        assertEquals(InsertExceptionMode.TOO_MANY_RETRIES_IN_BLOCKS, e.mode);
        assertNotNull(e.errorCodes);
        assertEquals(2, e.errorCodes!.GetErrorCount(InsertExceptionMode.ROUTE_NOT_FOUND));
        assertEquals(1, e.errorCodes.GetErrorCount(InsertExceptionMode.REJECTED_OVERLOAD));
        assertEquals(3, e.errorCodes.TotalCount());
        assertEquals(Status.FAILED, storage.GetStatus());
    }

    [Fact]
    public void testSmallSplitfileFailureMaxRetries()
    {
        context.consecutiveRNFsCountAsSuccess = 0;
        context.maxInsertRetries = 2;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(storage);
        for (int i = 0; i < 3; i++) segment.OnFailure(0, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        InsertException e = assertThrows<InsertException>(cb.WaitForSucceededInsert);
        assertEquals(InsertExceptionMode.TOO_MANY_RETRIES_IN_BLOCKS, e.mode);
        assertNotNull(e.errorCodes);
        assertEquals(3, e.errorCodes!.GetErrorCount(InsertExceptionMode.ROUTE_NOT_FOUND));
        assertEquals(3, e.errorCodes.TotalCount());
        assertEquals(Status.FAILED, storage.GetStatus());
    }

    [Fact]
    public void testSmallSplitfileFailureFatalError()
    {
        context.maxInsertRetries = 2;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(storage);
        assertTrue(InsertException.IsFatal(InsertExceptionMode.INTERNAL_ERROR));
        segment.OnFailure(0, new InsertException(InsertExceptionMode.INTERNAL_ERROR));
        InsertException e = assertThrows<InsertException>(cb.WaitForSucceededInsert);
        assertEquals(InsertExceptionMode.FATAL_ERRORS_IN_BLOCKS, e.mode);
        assertNotNull(e.errorCodes);
        assertEquals(1, e.errorCodes!.GetErrorCount(InsertExceptionMode.INTERNAL_ERROR));
        assertEquals(1, e.errorCodes.TotalCount());
        assertEquals(Status.FAILED, storage.GetStatus());
    }

    /// <summary>
    /// Bug kept from fred's test: the data is copied from the raw stream, not through the hashing
    /// stream, so this is always the SHA-256 of nothing. Kept so the derived values match.
    /// </summary>
    private static HashResult[] GetHashes(ILockableRandomAccessBuffer data)
    {
        using Stream @is = new RAFInputStream(data, 0, data.Size());
        using var hashStream = new MultiHashInputStream(@is, HashType.SHA256.bitmask);
        FileUtil.Copy(@is, new NullOutputStream(), data.Size());
        return hashStream.GetResults();
    }

    private ILockableRandomAccessBuffer GenerateData(JavaRandom random, long size)
    {
        // Use small factory for anything <= 256KiB
        ILockableRandomAccessBufferFactory f = size > 262144 ? bigRAFFactory : smallRAFFactory;
        return GenerateData(random, size, f);
    }

    private static ILockableRandomAccessBuffer GenerateData(JavaRandom random, long size, ILockableRandomAccessBufferFactory factory)
    {
        ILockableRandomAccessBuffer thing = factory.MakeRAF(size);
        BucketTools.Fill(thing, random, 0, size);
        return new ReadOnlyRandomAccessBuffer(thing);
    }

    [Fact]
    public void testRoundTripSimple()
    {
        TestRoundTripSimpleRandom(CHKBlock.DATA_LENGTH * 2, CompatibilityMode.COMPAT_CURRENT);
        TestRoundTripSimpleRandom(CHKBlock.DATA_LENGTH * 2 - 1, CompatibilityMode.COMPAT_CURRENT);
        TestRoundTripSimpleRandom(CHKBlock.DATA_LENGTH * 128, CompatibilityMode.COMPAT_CURRENT);
        TestRoundTripSimpleRandom(CHKBlock.DATA_LENGTH * 128 + 1, CompatibilityMode.COMPAT_CURRENT);
        TestRoundTripSimpleRandom(CHKBlock.DATA_LENGTH * 192, CompatibilityMode.COMPAT_CURRENT);
        TestRoundTripSimpleRandom(CHKBlock.DATA_LENGTH * 192 + 1, CompatibilityMode.COMPAT_CURRENT);
    }

    [Fact]
    public void testRoundTripOneBlockSegment() => TestRoundTripSimpleRandom(CHKBlock.DATA_LENGTH * (128 + 1) - 1, CompatibilityMode.COMPAT_1250_EXACT);

    [Fact]
    public void testRoundTripCrossSegment()
    {
        if (!TestProperty.EXTENSIVE) return;
        TestRoundTripCrossSegmentRandom(CHKBlock.DATA_LENGTH * 128 * 21);
    }

    [Fact]
    public void testRoundTripDataBlocksOnly()
    {
        TestRoundTripCrossSegmentDataBlocks(CHKBlock.DATA_LENGTH * 128 * 5);
        if (!TestProperty.EXTENSIVE) return;
        TestRoundTripCrossSegmentDataBlocks(CHKBlock.DATA_LENGTH * 128 * 21);
    }

    [Fact]
    public void testResumeCrossSegment()
    {
        if (!TestProperty.EXTENSIVE) return;
        TestResumeCrossSegment(CHKBlock.DATA_LENGTH * 128 * 21);
    }

    [Fact]
    public void testEncodeAfterShutdownCrossSegment()
    {
        if (!TestProperty.EXTENSIVE) return;
        TestEncodeAfterShutdownCrossSegment(CHKBlock.DATA_LENGTH * 128 * 21);
    }

    [Fact]
    public void testRepeatedEncodeAfterShutdown()
    {
        TestRepeatedEncodeAfterShutdownCrossSegment(CHKBlock.DATA_LENGTH * 128 * 5); // Not cross-segment.
        if (!TestProperty.EXTENSIVE) return;
        TestRepeatedEncodeAfterShutdownCrossSegment(CHKBlock.DATA_LENGTH * 128 * 21); // Cross-segment.
    }

    private sealed class MyKeysFetchingLocally : IKeysFetchingLocally
    {
        private readonly HashSet<Key> keys = new();
        private readonly HashSet<ISendableRequestItemKey> inserts = new();

        public long CheckRecentlyFailed(Key key, bool realTime) => 0;

        public void AddInsert(ISendableRequestItemKey chosen)
        {
            lock (this) inserts.Add(chosen);
        }

        public bool HasKey(Key key, BaseSendableGet? getterWaiting)
        {
            lock (this) return keys.Contains(key);
        }

        public bool HasInsert(ISendableRequestItemKey token)
        {
            lock (this) return inserts.Contains(token);
        }

        public void Add(Key k)
        {
            lock (this) keys.Add(k);
        }

        public void Clear()
        {
            lock (this)
            {
                keys.Clear();
                inserts.Clear();
            }
        }
    }

    private static Metadata ReparseMetadata(Metadata metadata, IBucketFactory bf)
    {
        // Ugly hack because Metadata behaves oddly (fred's FIXME).
        IBucket metaBucket = metadata.ToBucket(bf);
        Metadata m1 = Metadata.Construct(metaBucket);
        IBucket copyBucket = m1.ToBucket(bf);
        assertTrue(BucketTools.EqualBuckets(metaBucket, copyBucket));
        return m1;
    }

    private void TestRoundTripSimpleRandom(long size, CompatibilityMode cmode)
    {
        RandomSource r = new DummyRandomSource(12123);
        ILockableRandomAccessBuffer data = GenerateData(r, size);
        IBucket dataBucket = new RAFBucket(data);
        HashResult[] hashes = GetHashes(data);
        var cb = new MyCallback();
        InsertContext context = baseContext.Clone();
        context.earlyEncode = true;
        context.SetCompatibilityMode(cmode);
        cmode = context.GetCompatibilityMode();
        IKeysFetchingLocally keys = new MyKeysFetchingLocally();
        bool old = cmode.code < CompatibilityMode.COMPAT_1255.code;
        byte cryptoAlgorithm = !(cmode == CompatibilityMode.COMPAT_CURRENT || cmode.Ordinal() >= CompatibilityMode.COMPAT_1416.Ordinal())
            ? Key.ALGO_AES_PCFB_256_SHA256
            : Key.ALGO_AES_CTR_256_SHA256;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, old ? null : cryptoKey, hashes, r, memoryLimitedJobRunner, keys);
        assertEquals(Status.ENCODED, storage.GetStatus());
        // Encoded. Now try to decode it ...
        cb.WaitForHasKeys();
        Metadata m1 = ReparseMetadata(storage.EncodeMetadata(), smallBucketFactory);

        var fcb = new FetchCallbackForTestingSplitFileInserter(salt);
        FetchContext fctx = HighLevelSimpleClientImpl.MakeDefaultFetchContext(size * 2, size * 2, smallBucketFactory, new SimpleEventProducer());
        SplitFileFetcherStorage fetcherStorage = CreateFetcherStorage(m1, fcb, [], cmode.code, fctx, r, keys);
        fetcherStorage.Start(false);

        // Fully decode one segment at a time, ignore cross-segment.
        for (int i = 0; i < storage.segments.Length; i++)
        {
            SplitFileFetcherSegmentStorage fetcherSegment = fetcherStorage.segments[i];
            SplitFileInserterSegmentStorage inserterSegment = storage.segments[i];
            int minBlocks = inserterSegment.dataBlockCount + inserterSegment.crossCheckBlockCount;
            int totalBlocks = inserterSegment.totalBlockCount;
            bool[] fetched = new bool[totalBlocks];
            if (i == storage.segments.Length - 1 && cmode.Ordinal() < CompatibilityMode.COMPAT_1255.Ordinal())
                fetched[inserterSegment.dataBlockCount - 1] = true; // We don't use the last block of the last segment for old splitfiles
            for (int j = 0; j < minBlocks; j++)
            {
                int blockNo;
                do
                {
                    blockNo = r.NextInt(totalBlocks);
                } while (fetched[blockNo]);
                fetched[blockNo] = true;
                ClientCHKBlock block = inserterSegment.EncodeBlock(blockNo);
                assertFalse(fetcherSegment.HasStartedDecode());
                bool success = fetcherSegment.OnGotKey(block.GetClientKey().GetNodeCHK(), block.GetBlock());
                assertTrue(success);
                fcb.CheckFailed();
            }
            assertTrue(fetcherSegment.HasStartedDecode());
            fcb.CheckFailed();
            WaitForDecode(fetcherSegment);
        }
        fcb.WaitForFinished();
        VerifyOutput(fetcherStorage, dataBucket);
        fetcherStorage.FinishedFetcher();
        fcb.WaitForFree();
    }

    private void TestResumeCrossSegment(long size)
    {
        ILockableRandomAccessBuffer data = GenerateData(random, size);
        hashes = GetHashes(data);
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, true, baseContext.Clone(), cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        cb.WaitForHasKeys();
        executor.WaitForIdle();
        Metadata metadata = storage.EncodeMetadata();
        assertEquals(Status.ENCODED, storage.GetStatus());
        IBucket mBucket1 = bigBucketFactory.MakeBucket(-1);
        using (var os = new DataOutputStream(mBucket1.GetOutputStream())) metadata.WriteTo(os);
        SplitFileInserterStorage resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
        // Doesn't need to start since already encoded.
        Metadata metadata2 = storage.EncodeMetadata();
        IBucket mBucket2 = bigBucketFactory.MakeBucket(-1);
        using (var os = new DataOutputStream(mBucket2.GetOutputStream())) metadata2.WriteTo(os);
        assertTrue(BucketTools.EqualBuckets(mBucket1, mBucket2));
        // Choose and succeed all blocks.
        bool[][] chosenBlocks = new bool[storage.segments.Length][];
        for (int i = 0; i < storage.segments.Length; i++)
        {
            chosenBlocks[i] = new bool[storage.segments[i].totalBlockCount];
            assertEquals(storage.segments[i].totalBlockCount, resumed.segments[i].totalBlockCount);
        }
        int totalBlocks = storage.GetTotalBlockCount();
        assertEquals(totalBlocks, resumed.GetTotalBlockCount());
        for (int i = 0; i < totalBlocks; i++)
        {
            BlockInsert? chosen = resumed.ChooseBlock();
            if (chosen == null) fail("No block chosen");
            keys.AddInsert(chosen!);
            assertFalse(chosenBlocks[chosen!.segment.segNo][chosen.blockNumber]);
            chosenBlocks[chosen.segment.segNo][chosen.blockNumber] = true;
            chosen.segment.OnInsertedBlock(chosen.blockNumber, chosen.segment.EncodeBlock(chosen.blockNumber).GetClientKey());
        }
        cb.WaitForSucceededInsert();
        assertEquals(Status.SUCCEEDED, resumed.GetStatus());
    }

    private void TestEncodeAfterShutdownCrossSegment(long size)
    {
        data = GenerateData(random, size);
        hashes = GetHashes(data);
        // fred's test creates the storage with its helper, which starts it and waits for the encode,
        // so "has not encoded anything" could never hold. Construct it without starting, as
        // testRepeatedEncodeAfterShutdown does.
        var storage = new SplitFileInserterStorage(data, size, cb, null, new ClientMetadata(), false, null, smallRAFFactory, true,
            baseContext.Clone(), cryptoAlgorithm, cryptoKey, null, hashes, smallBucketFactory, checker, random, memoryLimitedJobRunner,
            jobRunner, ticker, keys, false, 0, 0, 0, 0);
        executor.WaitForIdle();
        // Has not encoded anything.
        foreach (SplitFileInserterSegmentStorage segment in storage.segments) assertFalse(segment.IsFinishedEncoding());
        SplitFileInserterStorage resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
        resumed.Start();
        cb.WaitForFinishedEncode();
        cb.WaitForHasKeys();
        executor.WaitForIdle();
        resumed.EncodeMetadata();
        assertEquals(Status.ENCODED, resumed.GetStatus());
        resumed.originalData.Free();
        resumed.GetRAF().Free();
    }

    private void TestRepeatedEncodeAfterShutdownCrossSegment(long size)
    {
        data = GenerateData(random, size);
        hashes = GetHashes(data);
        // Only enough for one segment at a time.
        var memoryLimitedJobRunner = new MemoryLimitedJobRunner(9 * 1024 * 1024L, 1, executor, NativeThread.JAVA_PRIORITY_RANGE);
        var storage = new SplitFileInserterStorage(data, size, cb, null, new ClientMetadata(), false, null, smallRAFFactory, true,
            baseContext.Clone(), cryptoAlgorithm, cryptoKey, null, hashes, smallBucketFactory, checker, random, memoryLimitedJobRunner,
            jobRunner, ticker, keys, false, 0, 0, 0, 0);
        executor.WaitForIdle();
        // Has not encoded anything.
        foreach (SplitFileInserterSegmentStorage segment in storage.segments) assertFalse(segment.IsFinishedEncoding());
        SplitFileInserterStorage? resumed = null;
        if (storage.crossSegments != null)
        {
            for (int i = 0; i < storage.crossSegments.Length; i++)
            {
                memoryLimitedJobRunner = new MemoryLimitedJobRunner(9 * 1024 * 1024L, 1, executor, NativeThread.JAVA_PRIORITY_RANGE);
                resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
                assertEquals(i, CountEncodedCrossSegments(resumed));
                resumed.Start();
                // The memoryLimitedJobRunner will only encode one segment at a time. Wait for it to encode one segment.
                memoryLimitedJobRunner.Shutdown();
                memoryLimitedJobRunner.WaitForShutdown();
                executor.WaitForIdle();
                assertEquals(i + 1, CountEncodedCrossSegments(resumed));
            }
        }

        for (int i = 0; i < storage.segments.Length; i++)
        {
            memoryLimitedJobRunner = new MemoryLimitedJobRunner(9 * 1024 * 1024L, 1, executor, NativeThread.JAVA_PRIORITY_RANGE);
            resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
            assertEquals(i, CountEncodedSegments(resumed));
            if (storage.crossSegments != null)
            {
                assertEquals(resumed.crossSegments!.Length, CountEncodedCrossSegments(resumed));
                assertEquals(Status.ENCODED_CROSS_SEGMENTS, resumed.GetStatus());
            }
            resumed.Start();
            memoryLimitedJobRunner.Shutdown();
            memoryLimitedJobRunner.WaitForShutdown();
            executor.WaitForIdle();
            assertEquals(i + 1, CountEncodedSegments(resumed));
        }

        cb.WaitForFinishedEncode();
        cb.WaitForHasKeys();
        executor.WaitForIdle();
        assertNotNull(resumed);
        resumed!.EncodeMetadata();
        assertEquals(Status.ENCODED, resumed.GetStatus());
        resumed.originalData.Free();
        resumed.GetRAF().Free();
    }

    private static int CountEncodedSegments(SplitFileInserterStorage storage) => storage.segments.Count(s => s.IsFinishedEncoding());

    private static int CountEncodedCrossSegments(SplitFileInserterStorage storage) => storage.crossSegments!.Count(s => s.IsFinishedEncoding());

    private void TestRoundTripCrossSegmentRandom(long size)
    {
        RandomSource r = new DummyRandomSource(12123);
        data = GenerateData(r, size);
        IBucket dataBucket = new RAFBucket(data);
        hashes = GetHashes(data);
        context.earlyEncode = true;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, r, memoryLimitedJobRunner, keys);
        // Encoded. Now try to decode it ...
        cb.WaitForHasKeys();
        Metadata metadata = storage.EncodeMetadata();
        assertEquals(Status.ENCODED, storage.GetStatus());
        Metadata m1 = ReparseMetadata(metadata, smallBucketFactory);

        var fcb = new FetchCallbackForTestingSplitFileInserter(salt);
        FetchContext fctx = HighLevelSimpleClientImpl.MakeDefaultFetchContext(size * 2, size * 2, smallBucketFactory, new SimpleEventProducer());
        short cmode = (short)context.GetCompatibilityMode().Ordinal();
        SplitFileFetcherStorage fetcherStorage = CreateFetcherStorage(m1, fcb, [], cmode, fctx, r, keys);
        fetcherStorage.Start(false);

        int segments = storage.segments.Length;
        for (int i = 0; i < segments; i++)
        {
            assertEquals(storage.crossSegments![i].dataBlockCount, fetcherStorage.crossSegments![i].dataBlockCount);
            assertArrayEquals(storage.crossSegments[i].GetSegmentNumbers(), fetcherStorage.crossSegments[i].GetSegmentNumbers());
            assertArrayEquals(storage.crossSegments[i].GetBlockNumbers(), fetcherStorage.crossSegments[i].GetBlockNumbers());
        }

        // Cross-segment decode. Ensure each block hasn't already been decoded.
        int requiredBlocks = fcb.GetRequiredBlocks();
        int dataBlocks = (int)((size + CHKBlock.DATA_LENGTH - 1) / CHKBlock.DATA_LENGTH);
        int expectedBlocks = dataBlocks;
        if (storage.crossSegments != null) expectedBlocks += storage.segments.Length * 3;
        assertEquals(expectedBlocks, requiredBlocks);

        int n = 0;
        while (true)
        {
            executor.WaitForIdle(); // Wait for no encodes/decodes running.
            if (!AddRandomBlock(storage, fetcherStorage, r)) break;
            fcb.CheckFailed();
            n++;
        }

        // Cross-check doesn't necessarily complete in exactly the number of required blocks.
        assertTrue(n >= dataBlocks);
        assertTrue("Downloaded more blocks than data+cross check", n < expectedBlocks);
        assertTrue("No cross-segment blocks decoded", n < expectedBlocks - 1);
        executor.WaitForIdle();
        fcb.WaitForFinished();
        VerifyOutput(fetcherStorage, dataBucket);
        fetcherStorage.FinishedFetcher();
        fcb.WaitForFree();
    }

    private void TestRoundTripCrossSegmentDataBlocks(long size)
    {
        RandomSource r = new DummyRandomSource(12123);
        ILockableRandomAccessBuffer data = GenerateData(r, size);
        IBucket dataBucket = new RAFBucket(data);
        hashes = GetHashes(data);
        context.earlyEncode = true;
        // fred's test reuses the shared callback here, so in extensive mode the second (cross-segment)
        // run would not wait for its own encode; use a fresh callback per splitfile.
        var cb = new MyCallback();
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, false, context, cryptoAlgorithm, cryptoKey, hashes, r, memoryLimitedJobRunner, keys);
        cb.WaitForHasKeys();
        Metadata metadata = storage.EncodeMetadata();
        assertEquals(Status.ENCODED, storage.GetStatus());
        Metadata m1 = ReparseMetadata(metadata, smallBucketFactory);

        var fcb = new FetchCallbackForTestingSplitFileInserter(salt);
        FetchContext fctx = HighLevelSimpleClientImpl.MakeDefaultFetchContext(size * 2, size * 2, smallBucketFactory, new SimpleEventProducer());
        short cmode = (short)context.GetCompatibilityMode().Ordinal();
        SplitFileFetcherStorage fetcherStorage = CreateFetcherStorage(m1, fcb, [], cmode, fctx, r, keys);
        fetcherStorage.Start(false);

        if (storage.crossSegments != null)
        {
            for (int i = 0; i < storage.segments.Length; i++)
            {
                assertEquals(storage.crossSegments[i].dataBlockCount, fetcherStorage.crossSegments![i].dataBlockCount);
                assertArrayEquals(storage.crossSegments[i].GetSegmentNumbers(), fetcherStorage.crossSegments[i].GetSegmentNumbers());
                assertArrayEquals(storage.crossSegments[i].GetBlockNumbers(), fetcherStorage.crossSegments[i].GetBlockNumbers());
            }
        }

        // It should be able to decode from just the data blocks.
        for (int segNo = 0; segNo < storage.segments.Length; segNo++)
        {
            SplitFileInserterSegmentStorage inserterSegment = storage.segments[segNo];
            SplitFileFetcherSegmentStorage fetcherSegment = fetcherStorage.segments[segNo];
            for (int blockNo = 0; blockNo < inserterSegment.dataBlockCount; blockNo++)
            {
                ClientCHKBlock block = inserterSegment.EncodeBlock(blockNo);
                assertTrue(fetcherSegment.OnGotKey(block.GetClientKey().GetNodeCHK(), block.GetBlock()));
            }
        }

        executor.WaitForIdle();
        fcb.WaitForFinished();
        VerifyOutput(fetcherStorage, dataBucket);
        fetcherStorage.FinishedFetcher();
        fcb.WaitForFree();
    }

    /// <summary>Add a random block that has not been added already or decoded already.</summary>
    private static bool AddRandomBlock(SplitFileInserterStorage storage, SplitFileFetcherStorage fetcherStorage, JavaRandom random)
    {
        int segCount = storage.segments.Length;
        bool[] exhaustedSegments = new bool[segCount];
        for (int i = 0; i < segCount; i++)
        {
            while (true)
            {
                int segNo = random.NextInt(segCount);
                if (exhaustedSegments[segNo]) continue;
                SplitFileFetcherSegmentStorage segment = fetcherStorage.segments[segNo];
                if (segment.IsDecodingOrFinished())
                {
                    exhaustedSegments[segNo] = true;
                    break;
                }
                while (true)
                {
                    int blockNo = random.NextInt(segment.TotalBlocks());
                    if (segment.HasBlock(blockNo)) continue;
                    ClientCHKBlock block = storage.segments[segNo].EncodeBlock(blockNo);
                    assertTrue(segment.OnGotKey(block.GetClientKey().GetNodeCHK(), block.GetBlock()));
                    return true;
                }
            }
        }
        return false;
    }

    private void VerifyOutput(SplitFileFetcherStorage storage, IBucket originalData)
    {
        IStreamGenerator g = storage.StreamGenerator();
        IBucket @out = smallBucketFactory.MakeBucket(-1);
        using (Stream os = @out.GetOutputStream()) g.WriteTo(os, null!);
        assertTrue(BucketTools.EqualBuckets(originalData, @out));
        @out.Free();
    }

    private static void WaitForDecode(SplitFileFetcherSegmentStorage segment)
    {
        while (!segment.HasSucceeded())
        {
            assertFalse(segment.HasFailed());
            Thread.Sleep(1);
        }
    }

    private sealed class FetchCallbackForTestingSplitFileInserter(IKeySalter salt) : ISplitFileFetcherStorageCallback
    {
        private bool succeeded;
        private bool failed;
        private bool closed;
        private int requiredBlocks;
        private Exception? failedException;

        public void OnSuccess()
        {
            lock (this)
            {
                succeeded = true;
                Monitor.PulseAll(this);
            }
        }

        public int GetRequiredBlocks()
        {
            lock (this) return requiredBlocks;
        }

        public void WaitForFree()
        {
            lock (this)
            {
                while (true)
                {
                    CheckFailed();
                    if (closed) return;
                    Monitor.Wait(this);
                }
            }
        }

        public void WaitForFinished()
        {
            lock (this)
            {
                while (true)
                {
                    CheckFailed();
                    if (succeeded) return;
                    Monitor.Wait(this);
                }
            }
        }

        public void CheckFailed()
        {
            lock (this)
            {
                if (!failed) return;
                if (failedException != null) throw failedException;
                fail("Failed");
            }
        }

        public short GetPriorityClass() => 0;

        private void SetFailed(Exception e)
        {
            Console.Error.WriteLine("Failed: " + e);
            lock (this)
            {
                failed = true;
                failedException = e;
                Monitor.PulseAll(this);
            }
        }

        public void FailOnDiskError(IOException e) => SetFailed(e);

        public void FailOnDiskError(ChecksumFailedException e) => SetFailed(e);

        public void SetSplitfileBlocks(int requiredBlocks, int remainingBlocks)
        {
            lock (this) this.requiredBlocks = requiredBlocks;
        }

        public void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max, byte[]? customSplitfileKey, bool compressed, bool bottomLayer, bool definitiveAnyway) { }

        public void QueueHeal(byte[] data, byte[] cryptoKey, byte cryptoAlgorithm) { }

        public void OnClosed()
        {
            lock (this)
            {
                closed = true;
                Monitor.PulseAll(this);
            }
        }

        public void OnFetchedBlock() { }

        public void OnFailedBlock() { }

        public void OnResume(int succeededBlocks, int failedBlocks, ClientMetadata mimeType, long finalSize) { }

        public void Fail(FetchException e) => SetFailed(e);

        public void MaybeAddToBinaryBlob(ClientCHKBlock decodedBlock) { }

        public bool WantBinaryBlob() => false;

        public BaseSendableGet? GetSendableGet() => null;

        public void RestartedAfterDataCorruption() { }

        public void ClearCooldown() { }

        public void ReduceCooldown(long wakeupTime) { }

        public IHasKeyListener? GetHasKeyListener() => null;

        public IKeySalter GetSalter() => salt;
    }

    [Fact]
    public void testCancel()
    {
        size = 32768 * 6;
        var data = new BarrierRandomAccessBuffer(GenerateData(random, size));
        HashResult[] hashes = GetHashes(data);
        data.Pause();
        context.earlyEncode = true;
        var storage = new SplitFileInserterStorage(data, size, cb, null, new ClientMetadata(), false, null, smallRAFFactory, false,
            context, cryptoAlgorithm, cryptoKey, null, hashes, smallBucketFactory, checker, random, memoryLimitedJobRunner,
            jobRunner, ticker, keys, false, 0, 0, 0, 0);
        storage.Start();
        assertEquals(Status.STARTED, storage.GetStatus());
        assertEquals(1, storage.segments.Length);
        SplitFileInserterSegmentStorage segment = storage.segments[0];
        segment.OnFailure(0, new InsertException(InsertExceptionMode.INTERNAL_ERROR));
        data.Proceed(); // Now it will complete encoding, and then report in, and then fail.
        assertThrows<InsertException>(cb.WaitForFinishedEncode);
        assertFalse(segment.IsEncoding());
        assertEquals(Status.FAILED, storage.GetStatus());
    }

    [Fact]
    public void testCancelAlt()
    {
        // We need to check that onFailed() isn't called until after all the cross segment encode threads have finished.
        TestCancelAlt(random, 32768 * 6);
    }

    [Fact]
    public void testCancelAltCrossSegment() => TestCancelAlt(random, CHKBlock.DATA_LENGTH * 128 * 21);

    private void TestCancelAlt(JavaRandom r, long size)
    {
        // FIXME (fred) tricky to wait for "all threads are in pread()", when # threads != # segments.
        // So just set max threads to 1 (only affects this test).
        memoryLimitedJobRunner.SetMaxThreads(1);
        var data = new BarrierRandomAccessBuffer(GenerateData(r, size));
        HashResult[] hashes = GetHashes(data);
        data.Pause();
        InsertContext context = baseContext.Clone();
        context.earlyEncode = true;
        var storage = new SplitFileInserterStorage(data, size, cb, null, new ClientMetadata(), false, null, smallRAFFactory, false,
            context, cryptoAlgorithm, cryptoKey, null, hashes, smallBucketFactory, checker, r, memoryLimitedJobRunner,
            jobRunner, ticker, keys, false, 0, 0, 0, 0);
        storage.Start();
        assertEquals(Status.STARTED, storage.GetStatus());
        if (storage.crossSegments != null) assertTrue(AllCrossSegmentsEncoding(storage));
        else assertTrue(AllSegmentsEncoding(storage));
        SplitFileInserterSegmentStorage segment = storage.segments[0];
        assertTrue(memoryLimitedJobRunner.GetRunningThreads() > 0);
        // Wait for one segment to be in pread().
        data.WaitForWaiting();
        segment.OnFailure(0, new InsertException(InsertExceptionMode.INTERNAL_ERROR));
        assertFalse(cb.HasFailed()); // Callback must not have been called yet.
        data.Proceed(); // Now it will complete encoding, and then report in, and then fail.
        assertThrows<InsertException>(cb.WaitForFinishedEncode);
        if (storage.segments.Length > 2)
        {
            assertFalse(cb.HasFinishedEncode());
            assertTrue(AnySegmentNotEncoded(storage));
        }
        assertEquals(0, memoryLimitedJobRunner.GetRunningThreads());
        assertFalse(AnySegmentEncoding(storage));
        assertEquals(Status.FAILED, storage.GetStatus());
    }

    private static bool AllSegmentsEncoding(SplitFileInserterStorage storage) => storage.segments.All(s => s.IsEncoding());

    private static bool AllCrossSegmentsEncoding(SplitFileInserterStorage storage) => storage.crossSegments == null || storage.crossSegments.All(s => s.IsEncoding());

    private static bool AnySegmentEncoding(SplitFileInserterStorage storage) =>
        storage.segments.Any(s => s.IsEncoding()) || (storage.crossSegments != null && storage.crossSegments.Any(s => s.IsEncoding()));

    private static bool AnySegmentNotEncoded(SplitFileInserterStorage storage) =>
        storage.segments.Any(s => !s.HasEncoded()) || (storage.crossSegments != null && storage.crossSegments.Any(s => !s.HasEncodedSuccessfully()));

    [Fact]
    public void testPersistentSmallSplitfileNoLastBlockCompletion()
    {
        ILockableRandomAccessBuffer data = GenerateData(random, size, bigRAFFactory);
        HashResult[] hashes = GetHashes(data);
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, true, baseContext.Clone(), cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        AssertProperSegmentStateAndGet(storage);
        executor.WaitForIdle();
        SplitFileInserterStorage resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
        SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(resumed);
        for (int i = 0; i < segment.totalBlockCount; i++) segment.OnInsertedBlock(i, segment.EncodeBlock(i).GetClientKey());
        cb.WaitForSucceededInsert();
        assertEquals(Status.SUCCEEDED, resumed.GetStatus());
    }

    [Fact]
    public void testPersistentSmallSplitfileNoLastBlockCompletionAfterResume()
    {
        data = GenerateData(random, size, bigRAFFactory);
        HashResult[] hashes = GetHashes(data);
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, true, baseContext.Clone(), cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        AssertProperSegmentStateAndGet(storage);
        SplitFileInserterStorage? resumed = null;
        for (int i = 0; i < storage.segments[0].totalBlockCount; i++)
        {
            executor.WaitForIdle();
            resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
            SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(resumed);
            segment.OnInsertedBlock(i, segment.EncodeBlock(i).GetClientKey());
        }
        cb.WaitForSucceededInsert();
        assertNotNull(resumed);
        assertEquals(Status.SUCCEEDED, resumed!.GetStatus());
    }

    [Fact]
    public void testPersistentSmallSplitfileWithLastBlockCompletionAfterResume()
    {
        data = GenerateData(random, size, bigRAFFactory);
        hashes = GetHashes(data);
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, true, baseContext.Clone(), cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        AssertProperSegmentStateAndGet(storage);
        SplitFileInserterStorage? resumed = null;
        for (int i = 0; i < storage.segments[0].totalBlockCount; i++)
        {
            executor.WaitForIdle();
            resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
            SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(resumed);
            segment.OnInsertedBlock(i, segment.EncodeBlock(i).GetClientKey());
        }
        cb.WaitForSucceededInsert();
        assertNotNull(resumed);
        assertEquals(Status.SUCCEEDED, resumed!.GetStatus());
    }

    [Fact]
    public void testPersistentSmallSplitfileNoLastBlockFailAfterResume()
    {
        data = GenerateData(random, size, bigRAFFactory);
        hashes = GetHashes(data);
        context.consecutiveRNFsCountAsSuccess = 0;
        context.maxInsertRetries = 2;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, true, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        AssertProperSegmentStateAndGet(storage);
        SplitFileInserterStorage? resumed = null;
        for (int i = 0; i < 3; i++)
        {
            executor.WaitForIdle();
            resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
            SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(resumed);
            segment.OnFailure(0, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        }
        InsertException e = assertThrows<InsertException>(cb.WaitForSucceededInsert);
        assertEquals(InsertExceptionMode.TOO_MANY_RETRIES_IN_BLOCKS, e.mode);
        assertNotNull(e.errorCodes);
        assertEquals(3, e.errorCodes!.GetErrorCount(InsertExceptionMode.ROUTE_NOT_FOUND));
        assertEquals(3, e.errorCodes.TotalCount());
        assertEquals(Status.FAILED, resumed!.GetStatus());
    }

    [Fact]
    public void testPersistentSmallSplitfileNoLastBlockChooseAfterResume()
    {
        ILockableRandomAccessBuffer data = GenerateData(random, size, bigRAFFactory);
        HashResult[] hashes = GetHashes(data);
        context.consecutiveRNFsCountAsSuccess = 0;
        context.maxInsertRetries = 1;
        SplitFileInserterStorage storage = CreateSplitFileInserterStorage(data, size, cb, true, context, cryptoAlgorithm, cryptoKey, hashes, random, memoryLimitedJobRunner, keys);
        AssertProperSegmentStateAndGet(storage);
        SplitFileInserterStorage? resumed = null;
        int totalBlockCount = storage.segments[0].totalBlockCount;

        bool[] chosenBlocks = new bool[totalBlockCount];
        // Choose and fail all blocks.
        for (int i = 0; i < totalBlockCount; i++)
        {
            executor.WaitForIdle();
            resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
            SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(resumed);
            BlockInsert? chosen = segment.ChooseBlock();
            assertNotNull(chosen);
            keys.AddInsert(chosen!);
            assertFalse(chosenBlocks[chosen!.blockNumber]);
            chosenBlocks[chosen.blockNumber] = true;
            segment.OnFailure(chosen.blockNumber, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        }
        keys.Clear();
        // Choose and succeed all blocks.
        chosenBlocks = new bool[totalBlockCount];
        for (int i = 0; i < totalBlockCount; i++)
        {
            executor.WaitForIdle();
            resumed = CreateSplitFileInserterStorage(storage, data, cb, memoryLimitedJobRunner, keys);
            SplitFileInserterSegmentStorage segment = AssertProperSegmentStateAndGet(resumed);
            BlockInsert? chosen = segment.ChooseBlock();
            assertNotNull(chosen);
            keys.AddInsert(chosen!);
            assertFalse(chosenBlocks[chosen!.blockNumber]);
            chosenBlocks[chosen.blockNumber] = true;
            segment.OnInsertedBlock(chosen.blockNumber, segment.EncodeBlock(chosen.blockNumber).GetClientKey());
        }
        cb.WaitForSucceededInsert();
        assertNotNull(resumed);
        assertEquals(Status.SUCCEEDED, resumed!.GetStatus());
    }

    private SplitFileInserterStorage CreateSplitFileInserterStorage(SplitFileInserterStorage storage, ILockableRandomAccessBuffer data, MyCallback cb,
        MemoryLimitedJobRunner memoryLimitedJobRunner, MyKeysFetchingLocally keys) =>
        new(storage.GetRAF(), data, cb, random, memoryLimitedJobRunner, jobRunner, ticker, keys, fg, persistentFileTracker, null);

    private SplitFileInserterStorage CreateSplitFileInserterStorage(ILockableRandomAccessBuffer data, long size, MyCallback cb, bool persistent,
        InsertContext baseContext, byte cryptoAlgorithm, byte[]? cryptoKey, HashResult[] hashes, JavaRandom r, MemoryLimitedJobRunner memoryLimitedJobRunner,
        IKeysFetchingLocally keys)
    {
        var storage = new SplitFileInserterStorage(data, size, cb, null, new ClientMetadata(), false, null, smallRAFFactory, persistent,
            baseContext, cryptoAlgorithm, cryptoKey, null, hashes, smallBucketFactory, checker, r, memoryLimitedJobRunner,
            jobRunner, ticker, keys, false, 0, 0, 0, 0);
        storage.Start();
        cb.WaitForFinishedEncode();
        return storage;
    }

    private SplitFileFetcherStorage CreateFetcherStorage(Metadata m1, FetchCallbackForTestingSplitFileInserter fcb, List<COMPRESSOR_TYPE> decompressors,
        short cmode, FetchContext fctx, RandomSource r, IKeysFetchingLocally keys) =>
        new(m1, fcb, decompressors, new ClientMetadata(), false, cmode, fctx, false, salt, URI, URI, true, [], r, smallBucketFactory,
            smallRAFFactory, jobRunner, ticker, memoryLimitedJobRunner, checker, false, null, null, keys);

    private static SplitFileInserterSegmentStorage AssertProperSegmentStateAndGet(SplitFileInserterStorage storage)
    {
        assertEquals(1, storage.segments.Length);
        SplitFileInserterSegmentStorage segment = storage.segments[0];
        assertEquals(2, segment.dataBlockCount);
        assertEquals(3, segment.checkBlockCount);
        assertEquals(0, segment.crossCheckBlockCount);
        assertEquals(Status.ENCODED, storage.GetStatus());
        return segment;
    }
}

/// <summary>Port of the test helper freenet.support.io.BarrierRandomAccessBuffer: blocks I/O until Proceed().</summary>
public class BarrierRandomAccessBuffer : ILockableRandomAccessBuffer
{
    private readonly ILockableRandomAccessBuffer underlying;
    private bool proceed = true;
    private int waiting;

    public BarrierRandomAccessBuffer(ILockableRandomAccessBuffer underlying) => this.underlying = underlying;

    public long Size() => underlying.Size();

    /// <summary>Wait until some threads are waiting for the proceed flag.</summary>
    public void WaitForWaiting()
    {
        lock (this)
        {
            if (proceed) throw new ArgumentException();
            while (waiting == 0) Monitor.Wait(this);
        }
    }

    /// <summary>Wait until the proceed flag is set.</summary>
    private void WaitForClear()
    {
        lock (this)
        {
            waiting++;
            if (waiting == 1) Monitor.PulseAll(this);
            while (!proceed) Monitor.Wait(this);
            waiting--;
        }
    }

    public void Pread(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        WaitForClear();
        underlying.Pread(fileOffset, buf, bufOffset, length);
    }

    public void Pwrite(long fileOffset, byte[] buf, int bufOffset, int length)
    {
        WaitForClear();
        underlying.Pwrite(fileOffset, buf, bufOffset, length);
    }

    public void Close() => underlying.Close();

    public void Free() => underlying.Free();

    public RAFLock LockOpen() => underlying.LockOpen();

    public void OnResume(ClientContext context) => throw new NotSupportedException();

    public void StoreTo(DataOutputStream dos) => throw new NotSupportedException();

    public void Proceed()
    {
        lock (this)
        {
            proceed = true;
            Monitor.PulseAll(this);
        }
    }

    public void Pause()
    {
        lock (this) proceed = false;
    }

    public override int GetHashCode() => underlying.GetHashCode();

    public override bool Equals(object? obj) =>
        ReferenceEquals(this, obj) || (obj != null && obj.GetType() == GetType() && underlying.Equals(((BarrierRandomAccessBuffer)obj).underlying));
}
