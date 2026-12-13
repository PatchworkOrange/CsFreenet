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
using static Freenet.Client.Async.SplitFileInserterSegmentStorage;
using static Freenet.Client.Async.SplitFileInserterStorage;
using static Freenet.Client.InsertException;

namespace Freenet.Client.Async.Tests;

/// <summary>Port of ClientRequestSelectorTest.</summary>
[Collection("SplitFileStorage")]
public class ClientRequestSelectorTest : IDisposable
{
    readonly ILockableRandomAccessBufferFactory smallRAFFactory = new ByteArrayRandomAccessBufferFactory();
    readonly IBucketFactory smallBucketFactory = new ArrayBucketFactory();
    readonly IBucketFactory bigBucketFactory;
    readonly string dir;
    readonly InsertContext baseContext;
    readonly WaitableExecutor executor;
    readonly ITicker ticker;
    readonly byte cryptoAlgorithm = Key.ALGO_AES_CTR_256_SHA256;
    readonly byte[] cryptoKey;
    readonly ChecksumChecker checker = new CRCChecksumChecker();
    readonly MemoryLimitedJobRunner memoryLimitedJobRunner;
    readonly IPersistentJobRunner jobRunner;

    public ClientRequestSelectorTest()
    {
        dir = Path.Combine(Path.GetTempPath(), "client-request-selector-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        executor = new WaitableExecutor(new PooledExecutor());
        ticker = new CheatingTicker(executor);
        RandomSource r = new DummyRandomSource(12345);
        var fg = new FilenameGenerator(r, true, dir, "freenet-test");
        bigBucketFactory = new TempBucketFactory(executor, fg, 0, 0, r, false, 0, null!);
        baseContext = HighLevelSimpleClientImpl.MakeDefaultInsertContext(bigBucketFactory, new SimpleEventProducer());
        cryptoKey = new byte[32];
        r.NextBytes(cryptoKey);
        memoryLimitedJobRunner = new MemoryLimitedJobRunner(9 * 1024 * 1024L, 20, executor, NativeThread.JAVA_PRIORITY_RANGE);
        jobRunner = new DummyJobRunner(executor, null);
    }

    public void Dispose() => FileUtil.RemoveAll(dir);

    private sealed class MyCallback : ISplitFileInserterStorageCallback
    {
        private bool finishedEncode, succeededInsert;
        private InsertException? failed;

        public void OnFinishedEncode() { lock (this) { finishedEncode = true; Monitor.PulseAll(this); } }
        public void OnHasKeys() { lock (this) Monitor.PulseAll(this); }
        public void EncodingProgress() { }
        public void OnSucceeded(Metadata metadata) { lock (this) { succeededInsert = true; Monitor.PulseAll(this); } }
        public void OnFailed(InsertException e) { lock (this) { failed = e; Monitor.PulseAll(this); } }
        public void OnInsertedBlock() { }
        public void ClearCooldown() { }
        public short GetPriorityClass() => 0;

        private void WaitFor(Func<bool> c)
        {
            lock (this)
                while (!c())
                {
                    if (failed != null) throw failed;
                    Monitor.Wait(this);
                }
        }

        public void WaitForFinishedEncode() => WaitFor(() => finishedEncode);
        public void WaitForSucceededInsert() => WaitFor(() => succeededInsert);
    }

    private HashResult[] GetHashes(ILockableRandomAccessBuffer data)
    {
        // As in fred's test: hashes of nothing (the data is copied from the raw stream).
        using Stream @is = new RAFInputStream(data, 0, data.Size());
        using var hashStream = new MultiHashInputStream(@is, HashType.SHA256.bitmask);
        FileUtil.Copy(@is, new NullOutputStream(), data.Size());
        return hashStream.GetResults();
    }

    private static ILockableRandomAccessBuffer GenerateData(JavaRandom random, long size, ILockableRandomAccessBufferFactory f)
    {
        ILockableRandomAccessBuffer thing = f.MakeRAF(size);
        BucketTools.Fill(thing, random, 0, size);
        return new ReadOnlyRandomAccessBuffer(thing);
    }

    [Fact]
    public void testSmallSplitfileChooseCompletion()
    {
        var r = new JavaRandom(12121);
        long size = 65536; // Exact multiple, so no last block
        ILockableRandomAccessBuffer data = GenerateData(r, size, smallRAFFactory);
        HashResult[] hashes = GetHashes(data);
        var cb = new MyCallback();
        InsertContext context = baseContext.Clone();
        context.maxInsertRetries = 2;
        var keys = new ClientRequestSelector(true, false, false, null);
        var storage = new SplitFileInserterStorage(data, size, cb, null, new ClientMetadata(), false, null, smallRAFFactory, false, context,
            cryptoAlgorithm, cryptoKey, null, hashes, smallBucketFactory, checker, r, memoryLimitedJobRunner, jobRunner, ticker, keys, false, 0, 0, 0, 0);
        storage.Start();
        cb.WaitForFinishedEncode();
        Assert.Equal(1, storage.segments.Length);
        SplitFileInserterSegmentStorage segment = storage.segments[0];
        Assert.Equal(2, segment.dataBlockCount);
        Assert.Equal(3, segment.checkBlockCount);
        Assert.Equal(0, segment.crossCheckBlockCount);
        Assert.Equal(Status.ENCODED, storage.GetStatus());
        var chosenBlocks = new bool[segment.totalBlockCount];
        // Choose and fail all blocks.
        for (int i = 0; i < segment.totalBlockCount; i++)
        {
            BlockInsert? c = segment.ChooseBlock();
            Assert.NotNull(c);
            keys.AddRunningInsert(c!);
            Assert.False(chosenBlocks[c!.blockNumber]);
            chosenBlocks[c.blockNumber] = true;
            segment.OnFailure(c.blockNumber, new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND));
        }
        Assert.Null(segment.ChooseBlock());
        for (int i = 0; i < segment.totalBlockCount; i++) keys.RemoveRunningInsert(new BlockInsert(segment, i));
        // Choose and succeed all blocks.
        chosenBlocks = new bool[segment.totalBlockCount];
        for (int i = 0; i < segment.totalBlockCount; i++)
        {
            BlockInsert? c = segment.ChooseBlock();
            keys.AddRunningInsert(c!);
            Assert.NotNull(c);
            Assert.False(chosenBlocks[c!.blockNumber]);
            chosenBlocks[c.blockNumber] = true;
            segment.OnInsertedBlock(c.blockNumber, segment.EncodeBlock(c.blockNumber).GetClientKey());
        }
        cb.WaitForSucceededInsert();
        Assert.Equal(Status.SUCCEEDED, storage.GetStatus());
    }
}

/// <summary>Tests for the request selection tree (no fred equivalent).</summary>
public class GrabArrayTest
{
    private sealed class Item(long wake) : IRandomGrabArrayItem
    {
        public long wake = wake;
        private RandomGrabArray? parent;
        public long GetWakeupTime(ClientContext context, long now) => wake;
        public bool KnowsParentGrabArray() => true;
        public void SetParentGrabArray(RandomGrabArray? p) => parent = p;
        public RandomGrabArray? GetParentGrabArray() => parent;
        IRequestSelectionTreeNode? IRequestSelectionTreeNode.GetParentGrabArray() => parent;
        public bool ReduceWakeupTime(long w, ClientContext c) => false;
        public void ClearWakeupTime(ClientContext c) { }
    }

    private sealed class NoExclusion : IRandomGrabArrayItemExclusionList
    {
        public long Exclude(IRandomGrabArrayItem item, ClientContext context, long now) => 0;
    }

    private static ClientContext Ctx() => new() { fastWeakRandom = new JavaRandom(1) };

    [Theory]
    [InlineData(5)]
    [InlineData(50)]
    [InlineData(3000)]
    public void AddRemoveAndChooseAll(int n)
    {
        var root = new ClientRequestSelector(true, false, false, null);
        var ctx = Ctx();
        var rga = new RandomGrabArray(null, root);
        var items = Enumerable.Range(0, n).Select(_ => new Item(0)).ToList();
        foreach (var it in items) rga.Add(it, ctx);
        foreach (var it in items) rga.Add(it, ctx); // duplicates ignored
        Assert.Equal(n, rga.Size());
        foreach (var it in items) Assert.Same(rga, it.GetParentGrabArray());
        // Cancelled items are removed when chosen; finish them one by one.
        var seen = new HashSet<Item>();
        for (int i = 0; i < n; i++)
        {
            var ret = rga.RemoveRandom(new NoExclusion(), ctx, 1000);
            Assert.NotNull(ret);
            var item = (Item)ret!.item!;
            Assert.True(seen.Add(item));
            item.wake = -1;
        }
        Assert.Null(rga.RemoveRandom(new NoExclusion(), ctx, 1000));
        Assert.Equal(0, rga.Size());
    }

    [Fact]
    public void AllInCooldownReturnsEarliestWakeup()
    {
        var root = new ClientRequestSelector(true, false, false, null);
        var ctx = Ctx();
        var rga = new RandomGrabArray(null, root);
        rga.Add(new Item(5000), ctx);
        rga.Add(new Item(3000), ctx);
        var ret = rga.RemoveRandom(new NoExclusion(), ctx, 1000);
        Assert.NotNull(ret);
        Assert.Null(ret!.item);
        Assert.Equal(3000, ret.wakeupTime);
        Assert.Equal(3000, rga.GetWakeupTime(ctx, 1000));
        Assert.Equal(0, rga.GetWakeupTime(ctx, 4000)); // expired
    }

    [Fact]
    public void RemoveSpecificAcrossBlocks()
    {
        var root = new ClientRequestSelector(true, false, false, null);
        var ctx = Ctx();
        var rga = new RandomGrabArray(null, root);
        var items = Enumerable.Range(0, 2500).Select(_ => new Item(0)).ToList();
        foreach (var it in items) rga.Add(it, ctx);
        foreach (var it in items.Where((_, i) => i % 3 == 0)) rga.Remove(it, ctx);
        Assert.Equal(2500 - 834, rga.Size());
        Assert.False(rga.Contains(items[0]));
        Assert.True(rga.Contains(items[1]));
        Assert.True(rga.Contains(items[2498]));
        Assert.Null(items[0].GetParentGrabArray());
    }

    [Fact]
    public void SectoredFairlyChoosesClients()
    {
        var root = new ClientRequestSelector(true, false, false, null);
        var ctx = Ctx();
        var srga = new SectoredRandomGrabArraySimple<string, string>("top", null, root);
        var a = new Item(0);
        var b = new Item(0);
        var c = new Item(0);
        srga.Add("A", a, ctx);
        srga.Add("B", b, ctx);
        srga.Add("C", c, ctx);
        Assert.Equal(3, srga.Size());
        var counts = new Dictionary<IRandomGrabArrayItem, int> { [a] = 0, [b] = 0, [c] = 0 };
        for (int i = 0; i < 3000; i++) counts[srga.RemoveRandom(new NoExclusion(), ctx, 1000)!.item!]++;
        foreach (var v in counts.Values) Assert.InRange(v, 800, 1200);
        // Finishing an item empties its RGA, which is then removed from the sectored array.
        a.wake = -1;
        b.wake = -1;
        c.wake = -1;
        Assert.Null(srga.RemoveRandom(new NoExclusion(), ctx, 1000));
        Assert.True(srga.IsEmpty());
    }
}

/// <summary>Registers requests with a ClientRequestScheduler and grabs them back (no fred equivalent).</summary>
public class ClientRequestSchedulerTest
{
    private sealed class Token(int n) : ISendableRequestItem, ISendableRequestItemKey
    {
        public readonly int n = n;
        public void Dump() { }
        public ISendableRequestItemKey GetKey() => this;
        public override bool Equals(object? o) => o is Token t && t.n == n;
        public override int GetHashCode() => n;
    }

    private sealed class Requester(IRequestClient c) : ClientRequester(RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS, c)
    {
        public override void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) { }
        public override void Cancel(ClientContext context) { }
        public override FreenetURI GetURI() => null!;
        public override bool IsFinished() => false;
        protected override void InnerNotifyClients(ClientContext context) { }
        protected override void InnerToNetwork(ClientContext context) { }
        protected override IClientBaseCallback GetCallback() => null!;
    }

    private sealed class FakeInsert(ClientRequester parent, int blocks) : SendableInsert(false, false)
    {
        public readonly List<int> succeeded = [];
        private readonly Queue<int> todo = new(Enumerable.Range(0, blocks));
        public override void OnSuccess(ISendableRequestItem keyNum, ClientKey key, ClientContext context) { lock (succeeded) succeeded.Add(((Token)keyNum).n); }
        public override void OnFailure(LowLevelPutException e, ISendableRequestItem keyNum, ClientContext context) { }
        public override bool CanWriteClientCache() => false;
        public override bool LocalRequestOnly() => false;
        public override bool ForkOnCacheable() => true;
        public override void OnEncode(ISendableRequestItem token, ClientKey key, ClientContext context) { }
        public override bool IsEmpty() { lock (todo) return todo.Count == 0; }
        protected override void InnerOnResume(ClientContext context) { }
        public override short GetPriorityClass() => parent.GetPriorityClass();
        public override ISendableRequestItem? ChooseKey(IKeysFetchingLocally keys, ClientContext context)
        {
            lock (todo)
            {
                if (todo.Count == 0) return null;
                var t = new Token(todo.Dequeue());
                return keys.HasInsert(t) ? null : t;
            }
        }
        public override long CountAllKeys(ClientContext context) => blocks;
        public override long CountSendableKeys(ClientContext context) => todo.Count;
        public override ISendableRequestSender GetSender(ClientContext context) => null!;
        public override bool IsCancelled() => false;
        public override IRequestClient GetClient() => parent.GetClient();
        public override ClientRequester GetClientRequest() => parent;
        public override bool IsSSK() => false;
    }

    [Fact]
    public void RegisterGrabAndComplete()
    {
        var exec = new WaitableExecutor(new PooledExecutor());
        var random = new DummyRandomSource(42);
        var ctx = new ClientContext { fastWeakRandom = new JavaRandom(7), mainExecutor = exec, ticker = new CheatingTicker(exec), random = random };
        ctx.dummyJobRunner = new DummyJobRunner(exec, ctx);
        ctx.jobRunner = ctx.dummyJobRunner;
        var node = new Freenet.Node.Node(exec);
        var core = new NodeClientCore(node, null, null);
        node.SetClientCore(core);
        var starter = new RequestStarter("CHK insert", true, false);
        var sched = new ClientRequestScheduler(true, false, false, random, starter, node, core, "CHK insert", ctx);
        starter.SetScheduler(sched);
        ctx.InitSchedulers(sched, sched, sched, sched, sched, sched, sched, sched);

        var client = new RequestClientBuilder().Build();
        var req = new FakeInsert(new Requester(client), 3);
        sched.RegisterInsert(req, false);
        var chosen = new List<int>();
        for (int i = 0; i < 3; i++)
        {
            ChosenBlock? block = sched.GrabRequest();
            Assert.NotNull(block);
            Assert.True(block!.forkOnCacheable);
            Assert.Null(block.key);
            Assert.True(sched.AddRunningInsert(req, block.token.GetKey()));
            chosen.Add(((Token)block.token).n);
            block.OnInsertSuccess(null!, ctx);
        }
        exec.WaitForIdle();
        Assert.Equal(new[] { 0, 1, 2 }, chosen.OrderBy(x => x).ToArray());
        lock (req.succeeded) Assert.Equal(3, req.succeeded.Count);
        // Everything sent: the request is empty and is dropped from the tree.
        Assert.Null(sched.GrabRequest());
        Assert.False(sched.GetSelector().HasInsert(new Token(0)));
    }
}
