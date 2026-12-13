// Port of the test-node part of freenet.node.NodeStarter (globalTestInit, createTestNode,
// TestNodeParameters): many nodes in one process, configured from a SimpleFieldSet.
using Freenet.Compat;
using Freenet.Config;
using Freenet.Crypt;
using Freenet.Support;

namespace Freenet.Node;

public partial class NodeStarter
{
    /// <summary>Parameters for a test node (NodeStarter.TestNodeParameters).</summary>
    public sealed class TestNodeParameters
    {
        public int port;
        public int opennetPort;
        public FileInfo baseDirectory = new("freenet-test-node-" + Guid.NewGuid());
        public bool disableProbabilisticHTLs;
        public short maxHTL;
        public int dropProb;
        public RandomSource random = null!;
        public IExecutor executor = null!;
        public int threadLimit = 500;
        public long storeSize;
        public bool ramStore;
        public bool enableSwapping;
        public bool enableARKs;
        public bool enableULPRs;
        public bool enablePerNodeFailureTables;
        public bool enableSwapQueueing;
        public bool enablePacketCoalescing;
        public int outputBandwidthLimit;
        public bool enableFOAF;
        public bool connectToSeednodes;
        public bool longPingTimes;
        public bool useSlashdotCache;
        public string? ipAddressOverride;
        public bool enableFCP;
        public bool enablePlugins;

        /// <summary>FCP port (fred always uses 9481 for test nodes; set it to run several FCP nodes).</summary>
        public int fcpPort = 9481;

        /// <summary>Run the web interface (fred's test nodes never do); on fproxyPort, loopback only.</summary>
        public bool enableFProxy;

        public int fproxyPort = 8888;
    }

    /// <summary>
    /// VM-wide init for test nodes (many nodes may be created afterwards). Returns randomSource,
    /// or a new Yarrow if it is null. Unlike Java, a second call is allowed if it asks for the
    /// same (test) mode, so several test classes can share a process.
    /// </summary>
    public static RandomSource GlobalTestInit(FileInfo baseDirectory, bool enablePlug, LogLevel logThreshold, string details, bool noDNS, RandomSource? randomSource)
    {
        lock (GlobalRandomLock)
        {
            if (isStarted && !isTestingVM) throw new InvalidOperationException();
            if (!isStarted) Logger.SetupStdoutLogging(logThreshold, details);
            isStarted = true;
            isTestingVM = true;
        }
        Directory.CreateDirectory(baseDirectory.FullName);
        // enablePlug kept a non-daemon thread alive in the JVM; .NET processes don't need it.
        DNSRequester.DISABLE = noDNS;
        return randomSource ?? new Yarrow();
    }

    /// <summary>Create a test node (NodeStarter.createTestNode). The caller starts it.</summary>
    public static Node CreateTestNode(TestNodeParameters p)
    {
        lock (GlobalRandomLock)
        {
            if (!isStarted || !isTestingVM) throw new InvalidOperationException("Call globalTestInit() first!");
        }
        var portDir = JavaIO.NewFile(p.baseDirectory, p.port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(portDir.FullName);

        var configFS = new SimpleFieldSet(false);
        if (p.outputBandwidthLimit > 0)
        {
            configFS.Put("node.outputBandwidthLimit", p.outputBandwidthLimit);
            configFS.Put("node.throttleLocalTraffic", true);
        }
        else
        {
            // Even with throttleLocalTraffic=false, requests still count in NodeStats.
            configFS.Put("node.outputBandwidthLimit", 16 * 1024 * 1024);
            configFS.Put("node.throttleLocalTraffic", false);
        }
        configFS.Put("node.useSlashdotCache", p.useSlashdotCache);
        configFS.Put("node.listenPort", p.port);
        configFS.Put("node.disableProbabilisticHTLs", p.disableProbabilisticHTLs);
        configFS.Put("fproxy.enabled", p.enableFProxy);
        if (p.enableFProxy)
        {
            configFS.Put("fproxy.port", p.fproxyPort);
            configFS.PutSingle("fproxy.bindTo", "127.0.0.1");
            configFS.PutSingle("fproxy.allowedHosts", "127.0.0.1");
            configFS.PutSingle("fproxy.allowedHostsFullAccess", "127.0.0.1");
            configFS.Put("fproxy.ssl", false);
            configFS.Put("fproxy.hasCompletedWizard", true);
        }
        configFS.Put("fcp.enabled", p.enableFCP);
        configFS.Put("fcp.port", p.fcpPort);
        configFS.Put("fcp.ssl", false);
        configFS.Put("pluginmanager.enabled", p.enablePlugins);
        configFS.Put("console.enabled", false);
        configFS.PutSingle("pluginmanager.loadplugin", "");
        configFS.Put("node.updater.enabled", false);
        configFS.PutSingle("node.install.tempDir", JavaIO.NewFile(portDir, "temp").ToString());
        configFS.PutSingle("node.install.storeDir", JavaIO.NewFile(portDir, "store").ToString());
        configFS.Put("fcp.persistentDownloadsEnabled", false);
        configFS.PutSingle("node.throttleFile", JavaIO.NewFile(portDir, "throttle.dat").ToString());
        configFS.PutSingle("node.install.nodeDir", portDir.ToString());
        configFS.PutSingle("node.install.userDir", portDir.ToString());
        configFS.PutSingle("node.install.runDir", portDir.ToString());
        configFS.PutSingle("node.install.cfgDir", portDir.ToString());
        configFS.Put("node.maxHTL", p.maxHTL);
        configFS.Put("node.testingDropPacketsEvery", p.dropProb);
        configFS.Put("node.alwaysAllowLocalAddresses", true);
        configFS.Put("node.includeLocalAddressesInNoderefs", true);
        configFS.Put("node.enableARKs", false);
        configFS.Put("node.load.threadLimit", p.threadLimit);
        if (p.ramStore) configFS.PutSingle("node.storeType", "ram");
        configFS.Put("node.storeSize", p.storeSize);
        configFS.Put("node.disableHangCheckers", true);
        configFS.Put("node.enableSwapping", p.enableSwapping);
        configFS.Put("node.enableSwapQueueing", p.enableSwapQueueing);
        configFS.Put("node.enableARKs", p.enableARKs);
        configFS.Put("node.enableULPRDataPropagation", p.enableULPRs);
        configFS.Put("node.enablePerNodeFailureTables", p.enablePerNodeFailureTables);
        configFS.Put("node.enablePacketCoalescing", p.enablePacketCoalescing);
        configFS.Put("node.publishOurPeersLocation", p.enableFOAF);
        configFS.Put("node.routeAccordingToOurPeersLocation", p.enableFOAF);
        configFS.Put("node.opennet.enabled", p.opennetPort > 0);
        configFS.Put("node.opennet.listenPort", p.opennetPort);
        configFS.Put("node.opennet.alwaysAllowLocalAddresses", true);
        configFS.Put("node.opennet.oneConnectionPerIP", false);
        configFS.Put("node.opennet.assumeNATed", true);
        configFS.Put("node.opennet.connectToSeednodes", p.connectToSeednodes);
        configFS.Put("node.encryptTempBuckets", false);
        configFS.Put("node.encryptPersistentTempBuckets", false);
        configFS.Put("node.enableRoutedPing", true);
        if (p.ipAddressOverride != null) configFS.PutSingle("node.ipAddressOverride", p.ipAddressOverride);
        if (p.longPingTimes)
        {
            configFS.Put("node.maxPingTime", 100000);
            configFS.Put("node.subMaxPingTime", 50000);
        }
        configFS.Put("node.respondBandwidth", true);
        configFS.Put("node.respondBuild", true);
        configFS.Put("node.respondIdentifier", true);
        configFS.Put("node.respondLinkLengths", true);
        configFS.Put("node.respondLocation", true);
        configFS.Put("node.respondStoreSize", true);
        configFS.Put("node.respondUptime", true);

        var config = new PersistentConfig(configFS);
        var node = new Node(config, p.random, p.random, null!, null!, p.executor);
        // All testing environments connect the nodes as they want.
        node.GetPeers().RemoveAllPeers();
        return node;
    }
}
