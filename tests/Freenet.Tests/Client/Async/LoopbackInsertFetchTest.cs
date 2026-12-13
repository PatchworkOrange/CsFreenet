using Freenet.Client;
using Freenet.Client.Async;
using Freenet.Client.Events;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Support.IO;
using Freenet.Support.Tests;
using Xunit;

namespace Freenet.Client.Async.Tests;

/// <summary>
/// Inserts and fetches through the whole client layer (ClientPutter/SingleFileInserter/
/// SplitFileInserter, ClientGetter/SingleFileFetcher/SplitFileFetcher) against an in-memory
/// network. The test drives the schedulers itself, as the RequestStarter threads will.
/// </summary>
public class LoopbackInsertFetchTest : IDisposable
{
    private readonly string dir;
    private readonly ClientContext ctx;
    private readonly NodeClientCore core;
    private readonly ClientRequestScheduler[] scheds;
    private readonly LoopbackNetwork net;
    private readonly WaitableExecutor exec;

    public LoopbackInsertFetchTest()
    {
        if (Environment.GetEnvironmentVariable("LOOPLOG") is string lvl)
            Logger.SetupStdoutLogging(LogLevelExtensions.ValueOf(lvl), lvl == "MINOR" ? "freenet.client.async:MINOR" : "");
        dir = Path.Combine(Path.GetTempPath(), "loopback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        exec = new WaitableExecutor(new PooledExecutor());
        var random = new DummyRandomSource(1234);
        var weak = new JavaRandom(5678);
        ctx = new ClientContext { fastWeakRandom = weak, mainExecutor = exec, ticker = new CheatingTicker(exec), random = random };
        ctx.dummyJobRunner = new DummyJobRunner(exec, ctx);
        ctx.jobRunner = ctx.dummyJobRunner;
        var fg = new FilenameGenerator(weak, false, dir, "temp-");
        var tbf = new TempBucketFactory(exec, fg, 4096, 64L * 1024 * 1024, weak, false, 0, new MasterSecret());
        ctx.tempBucketFactory = tbf;
        ctx.tempRAFFactory = tbf;
        ctx.persistentRAFFactory = tbf;
        ctx.fg = fg;
        ctx.archiveManager = new ArchiveManager(200, 4L * 1024 * 1024, 4L * 1024 * 1024, 1000, tbf);
        ctx.memoryLimitedJobRunner = new MemoryLimitedJobRunner(64L * 1024 * 1024, 4, exec, NativeThread.JAVA_PRIORITY_RANGE);
        // The two node settings the insert compressor reads (fred's defaults).
        var config = new Freenet.Config.Config();
        var nodeConfig = config.CreateSubConfig("node");
        long ratioBytes = 8L * 1024 * 1024;
        int minPercent = 10;
        nodeConfig.Register("amountOfDataToCheckCompressionRatio", ratioBytes, 0, true, true, "", "", LongCallback.From(() => ratioBytes, v => ratioBytes = v), true);
        nodeConfig.Register("minimumCompressionPercentage", minPercent, 0, true, true, "", "", IntCallback.From(() => minPercent, v => minPercent = v), false);
        ctx.config = config;
        ctx.rc = new RealCompressor();
        ctx.rc.SetClientContext(ctx);

        var node = new Freenet.Node.Node(exec);
        // its own executor: the checker thread never ends, and WaitForIdle waits for the main one
        var checker = new DatastoreChecker(node, false, new PooledExecutor(), "Datastore checker");
        core = new NodeClientCore(node, checker, tbf);
        node.SetClientCore(core);
        var names = new[] { "CHK fetch", "SSK fetch", "CHK insert", "SSK insert" };
        scheds = new ClientRequestScheduler[4];
        for (int i = 0; i < 4; i++)
        {
            var starter = new RequestStarter(names[i], i >= 2, i % 2 == 1);
            scheds[i] = new ClientRequestScheduler(i >= 2, i % 2 == 1, false, random, starter, node, core, names[i], ctx);
            starter.SetScheduler(scheds[i]);
        }
        ctx.InitSchedulers(scheds[0], scheds[1], scheds[2], scheds[3], scheds[0], scheds[1], scheds[2], scheds[3]);
        checker.SetContext(ctx);
        checker.Start();
        net = new LoopbackNetwork((ssk, rt) => [ssk ? scheds[1] : scheds[0]]);
        core.loopback = net;
        ctx.uskManager = new USKManager(core);
        ctx.uskManager.Init(ctx);
    }

    public void Dispose()
    {
        ctx.rc.Shutdown();
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    /// <summary>Plays the RequestStarters: send everything the schedulers hand out until done.</summary>
    private void Pump(Func<bool> done, int timeoutMs = 60000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            bool any = false;
            foreach (var s in scheds)
            {
                ChosenBlock? b;
                while ((b = s.GrabRequest()) != null)
                {
                    any = true;
                    b.Send(core, s);
                }
            }
            if (!any) Thread.Sleep(5);
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("request did not complete");
        }
    }

    private sealed class PutCallback : IClientPutCallback
    {
        public FreenetURI? uri;
        public InsertException? failure;
        public volatile bool finished;
        private readonly IRequestClient rc = new RequestClientBuilder().Build();
        public void OnResume(ClientContext context) { }
        public IRequestClient GetRequestClient() => rc;
        public void OnGeneratedURI(FreenetURI uri, BaseClientPutter state) => this.uri = uri;
        public void OnGeneratedMetadata(IBucket metadata, BaseClientPutter state) { }
        public void OnFetchable(BaseClientPutter state) { }
        public void OnSuccess(BaseClientPutter state) => finished = true;
        public void OnFailure(InsertException e, BaseClientPutter state) { failure = e; finished = true; }
    }

    private sealed class GetCallback : IClientGetCallback
    {
        public FetchResult? result;
        public FetchException? failure;
        public volatile bool finished;
        private readonly IRequestClient rc = new RequestClientBuilder().Build();
        public void OnResume(ClientContext context) { }
        public IRequestClient GetRequestClient() => rc;
        public void OnSuccess(FetchResult result, ClientGetter state) { this.result = result; finished = true; }
        public void OnFailure(FetchException e, ClientGetter state) { failure = e; finished = true; }
    }

    private FreenetURI Insert(byte[] data, FreenetURI target, string? mime = null, bool dontCompress = false)
    {
        var ictx = HighLevelSimpleClientImpl.MakeDefaultInsertContext(ctx.tempBucketFactory, new SimpleEventProducer());
        ictx.dontCompress = dontCompress;
        var cb = new PutCallback();
        var putter = new ClientPutter(cb, new ArrayBucket(data), target, mime == null ? null! : new ClientMetadata(mime), ictx,
            RequestStarter.INTERACTIVE_PRIORITY_CLASS, false, null!, false, ctx, null!, -1);
        ctx.Start(putter);
        Pump(() => cb.finished);
        exec.WaitForIdle();
        if (cb.failure != null) throw cb.failure;
        return cb.uri!;
    }

    private FetchResult Fetch(FreenetURI uri)
    {
        var fctx = HighLevelSimpleClientImpl.MakeDefaultFetchContext(long.MaxValue, long.MaxValue, ctx.tempBucketFactory, new SimpleEventProducer());
        var cb = new GetCallback();
        var getter = new ClientGetter(cb, uri, fctx, RequestStarter.INTERACTIVE_PRIORITY_CLASS);
        ctx.Start(getter);
        Pump(() => cb.finished);
        if (cb.failure != null) throw cb.failure;
        return cb.result!;
    }

    private static byte[] RandomData(int n, int seed)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b);
        return b;
    }

    [Fact]
    public void SmallCHKRoundTrip()
    {
        byte[] data = System.Text.Encoding.UTF8.GetBytes("Hello Freenet, from a C# node!");
        FreenetURI uri = Insert(data, FreenetURI.EMPTY_CHK_URI, "text/plain");
        Assert.Equal("CHK", uri.GetKeyType());
        Assert.Equal(2, net.Count);   // the data block, and a metadata block carrying the MIME type
        FetchResult r = Fetch(uri);
        Assert.Equal(data, BucketTools.ToByteArray(r.AsBucket()));
        Assert.Equal("text/plain", r.GetMimeType());
    }

    [Fact]
    public void SameDataSameCHK()
    {
        byte[] data = RandomData(5000, 1);
        FreenetURI a = Insert(data, FreenetURI.EMPTY_CHK_URI, dontCompress: true);
        FreenetURI b = Insert(data, FreenetURI.EMPTY_CHK_URI, dontCompress: true);
        Assert.Equal(a.ToString(), b.ToString());
    }

    [Fact]
    public void CompressibleData()
    {
        byte[] data = new byte[200_000];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)"freenet "[i % 8];
        FreenetURI uri = Insert(data, FreenetURI.EMPTY_CHK_URI, "application/octet-stream");
        Assert.True(net.Count < 10, "compressed insert used " + net.Count + " blocks");
        Assert.Equal(data, BucketTools.ToByteArray(Fetch(uri).AsBucket()));
    }

    [Fact]
    public void SplitfileRoundTrip()
    {
        byte[] data = RandomData(300_000, 2);   // ~10 data blocks, FEC check blocks added
        FreenetURI uri = Insert(data, FreenetURI.EMPTY_CHK_URI, dontCompress: true);
        Assert.True(net.Count > 10);
        Assert.Equal(data, BucketTools.ToByteArray(Fetch(uri).AsBucket()));
    }

    [Fact]
    public void FetchMissingKeyFails()
    {
        byte[] data = RandomData(1000, 3);
        FreenetURI uri = Insert(data, FreenetURI.EMPTY_CHK_URI, dontCompress: true);
        foreach (var k in net.Keys()) net.Remove(k);
        var e = Assert.Throws<FetchException>(() => Fetch(uri));
        Assert.Equal(FetchException.FetchExceptionMode.DATA_NOT_FOUND, e.mode);
    }

    [Fact]
    public void KSKRoundTrip()
    {
        byte[] data = System.Text.Encoding.UTF8.GetBytes("keyword signed key test");
        FreenetURI uri = Insert(data, new FreenetURI("KSK@loopback-test"), "text/plain");
        Assert.Equal("KSK", uri.GetKeyType());
        Assert.Equal(data, BucketTools.ToByteArray(Fetch(new FreenetURI("KSK@loopback-test")).AsBucket()));
    }

    [Fact]
    public void SSKRoundTripAndCollision()
    {
        var key = InsertableClientSSK.CreateRandom(new DummyRandomSource(99), "site");
        FreenetURI insertURI = key.GetInsertURI();
        byte[] data = RandomData(2000, 4);
        FreenetURI uri = Insert(data, insertURI, dontCompress: true);
        Assert.Equal("SSK", uri.GetKeyType());
        Assert.Equal(data, BucketTools.ToByteArray(Fetch(uri).AsBucket()));
        // Another insert to the same SSK collides. Even the same file does: as in fred, the CHK
        // under an SSK gets a random crypto key, so the SSK's metadata block differs each time.
        var e = Assert.Throws<InsertException>(() => Insert(RandomData(2000, 5), insertURI, dontCompress: true));
        Assert.Equal(InsertException.InsertExceptionMode.COLLISION, e.GetMode());
    }

    [Fact]
    public void SplitfileRecoversMissingBlocks()
    {
        byte[] data = RandomData(300_000, 6);
        FreenetURI uri = Insert(data, FreenetURI.EMPTY_CHK_URI, dontCompress: true);
        Key top = new ClientCHK(uri).GetNodeKey(false);
        int removed = 0;
        foreach (var k in net.Keys())
        {
            if (k.Equals(top)) continue;
            if (removed++ % 3 == 0) net.Remove(k);   // about a third of the blocks
        }
        Assert.Equal(data, BucketTools.ToByteArray(Fetch(uri).AsBucket()));
    }

    private static Freenet.Support.Api.ManifestElement Element(string name, byte[] data, string mime) =>
        new(name, new ArrayBucket(data), mime, data.Length);

    [Fact]
    public void SiteInsertAndFetchFiles()
    {
        byte[] index = System.Text.Encoding.UTF8.GetBytes("<html><body>index</body></html>");
        byte[] page = System.Text.Encoding.UTF8.GetBytes("<html><body>a sub page</body></html>");
        byte[] big = RandomData(100_000, 7);
        var sub = new Dictionary<string, object> { ["page.html"] = Element("page.html", page, "text/html") };
        var root = new Dictionary<string, object>
        {
            ["index.html"] = Element("index.html", index, "text/html"),
            ["sub"] = sub,
            ["big.bin"] = Element("big.bin", big, "application/octet-stream"),
        };
        var ictx = HighLevelSimpleClientImpl.MakeDefaultInsertContext(ctx.tempBucketFactory, new SimpleEventProducer());
        var cb = new PutCallback();
        var putter = new DefaultManifestPutter(cb, root, RequestStarter.INTERACTIVE_PRIORITY_CLASS, FreenetURI.EMPTY_CHK_URI, "index.html", ictx, false, null!, ctx);
        ctx.Start(putter);
        Pump(() => cb.finished);
        exec.WaitForIdle();
        if (cb.failure != null) throw cb.failure;
        FreenetURI site = cb.uri!;
        Assert.Equal(index, BucketTools.ToByteArray(Fetch(site.PushMetaString("index.html")).AsBucket()));
        Assert.Equal(page, BucketTools.ToByteArray(Fetch(site.PushMetaString("sub").PushMetaString("page.html")).AsBucket()));
        Assert.Equal(big, BucketTools.ToByteArray(Fetch(site.PushMetaString("big.bin")).AsBucket()));
        // As in fred, the bare site URI is not a file (FProxy redirects it to add a path).
        var e = Assert.Throws<FetchException>(() => Fetch(site));
        Assert.Equal(FetchException.FetchExceptionMode.NOT_ENOUGH_PATH_COMPONENTS, e.mode);
    }
}
