using Freenet.Compat;

namespace Freenet.Node;

/// <summary>
/// Converted from freenet.node.NodeStarter. This file contains the part of NodeStarter needed by
/// the support layer (the global SecureRandom). The node bootstrap members are converted with the
/// rest of freenet.node (phase 4) as another part of this partial class.
/// </summary>
public partial class NodeStarter
{
    /// <summary>freenet-ext build (there is no freenet-ext jar here; fred's last release used 29).</summary>
    public static readonly int extBuildNumber = 29;

    public static readonly string extRevisionNumber = "v29";

    private static bool isTestingVM;
    private static bool isStarted;

    /// <summary>If false, this is some sort of multi-node testing VM.</summary>
    public static bool IsTestingVM()
    {
        lock (GlobalRandomLock)
        {
            if (isStarted) return isTestingVM;
            throw new InvalidOperationException();
        }
    }

    /// <summary>Marks the process as a normal node (false) or a test VM (true).</summary>
    public static void SetStarted(bool testingVM)
    {
        lock (GlobalRandomLock)
        {
            isStarted = true;
            isTestingVM = testingVM;
        }
    }

    private Freenet.Config.FreenetFilePersistentConfig? cfg;
    private Node? node;
    private static LoggingConfigHandler? logConfigHandler;

    private NodeStarter() { }

    public NodeStarter Get() => this;

    /// <summary>The running node (null until Start has created it).</summary>
    public Node? GetNode() => node;

    /// <summary>
    /// Start the node from a config file (default freenet.ini in the current directory), as
    /// fred's NodeStarter.start under the wrapper. Returns null on success, or an exit code.
    /// </summary>
    public int? Start(string[] args)
    {
        lock (GlobalRandomLock)
        {
            if (isStarted) throw new InvalidOperationException();
            isStarted = true;
            isTestingVM = false;
        }
        if (args.Length > 1)
        {
            Console.WriteLine("Usage: Freenet <configFile>");
            return -1;
        }
        string configFilename;
        if (args.Length == 0)
        {
            Console.WriteLine("Using default config filename freenet.ini");
            configFilename = "freenet.ini";
        }
        else configFilename = args[0];

        try
        {
            Console.WriteLine("Creating config from " + configFilename);
            cfg = Freenet.Config.FreenetFilePersistentConfig.ConstructFreenetFilePersistentConfig(configFilename);
        }
        catch (IOException e)
        {
            Console.WriteLine("Error : " + e);
            return -1;
        }

        // First, set up logging. It is global, and may be shared between several nodes.
        Freenet.Config.SubConfig loggingConfig = cfg.CreateSubConfig("logger");
        var executor = new Freenet.Support.PooledExecutor();
        try
        {
            Console.WriteLine("Creating logger...");
            logConfigHandler = new LoggingConfigHandler(loggingConfig, executor);
        }
        catch (Freenet.Config.InvalidConfigValueException e)
        {
            Console.Error.WriteLine("Error: could not set up logging: " + e.Message);
            return -2;
        }

        string builtWithMessage = "Freenet build #" + Version.BuildNumber() + " on " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
        Freenet.Support.Logger.Normal(this, builtWithMessage);
        Console.WriteLine(builtWithMessage);

        Console.WriteLine("Starting executor...");
        executor.Start();
        // (The JVM needed a non-daemon "plug" thread to stay alive; the launcher's Main waits instead.)

        Freenet.Config.SubConfig sslConfig = cfg.CreateSubConfig("ssl");
        Freenet.Crypt.SSL.Init(sslConfig);

        try
        {
            node = new Node(cfg, null!, null!, logConfigHandler, this, executor);
            node.Start(false);
            Console.WriteLine("Node initialization completed.");
        }
        catch (NodeInitException e)
        {
            Console.Error.WriteLine("Failed to load node: " + e.exitCode + " : " + e.Message);
            Console.Error.WriteLine(e);
            Environment.Exit(e.exitCode);
        }
        return null;
    }

    /// <summary>Called when the process is asked to stop (Ctrl+C, SIGTERM, service stop).</summary>
    public int Stop(int exitCode)
    {
        Console.Error.WriteLine("Shutting down with exit code " + exitCode);
        node?.Park();
        return exitCode;
    }

    /// <summary>No service wrapper to restart us: exit and let the service manager restart the process.</summary>
    public void Restart() => Environment.Exit(NodeInitException.EXIT_RESTART_FAILED);

    private static NodeStarter? running;

    /// <summary>
    /// Process entry point (Java: WrapperManager.start(new NodeStarter(), args)). Starts the node
    /// and blocks until the process is asked to stop.
    /// </summary>
    public static int Main(string[] args)
    {
        var ns = new NodeStarter();
        running = ns;
        var stopped = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, e) =>
        {
            // handle Ctrl+C ourselves (WrapperManager.stop(0) in Java), then exit normally so the
            // shutdown hook runs
            e.Cancel = true;
            stopped.Set();
        };
        System.Runtime.InteropServices.PosixSignalRegistration? sigterm = null;
        try
        {
            // SIGTERM (systemd stop; on Windows, console close / shutdown)
            sigterm = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, ctx =>
            {
                ctx.Cancel = true;
                stopped.Set();
            });
        }
        catch (PlatformNotSupportedException) { }
        int? r = ns.Start(args);
        if (r != null) return r.Value;
        stopped.Wait();
        GC.KeepAlive(sigterm);
        int code = ns.Stop(0);
        Environment.Exit(code);
        return code;
    }

    /// <summary>Memory limit in MB: -1 unknown, -2 unlimited.</summary>
    public static long GetMemoryLimitMB()
    {
        long limit = GetMemoryLimitBytes();
        if (limit <= 0) return limit;
        if (limit == long.MaxValue) return -2;
        limit /= 1024 * 1024;
        if (limit > int.MaxValue) return -1;
        return limit;
    }

    /// <summary>Memory limit in bytes (the GC's available memory), -1 if unknown.</summary>
    public static long GetMemoryLimitBytes()
    {
        long maxMemory = JavaRuntime.GetRuntime().MaxMemory();
        if (maxMemory == long.MaxValue) return maxMemory;
        if (maxMemory <= 0) return -1;
        return maxMemory;
    }

    private static readonly object GlobalRandomLock = new();
    private static JavaSecureRandom globalSecureRandom;

    /// <summary>Get the global SecureRandom (OS CSPRNG), creating it on first use.</summary>
    public static JavaSecureRandom GetGlobalSecureRandom()
    {
        lock (GlobalRandomLock)
        {
            if (globalSecureRandom == null)
            {
                globalSecureRandom = new JavaSecureRandom();
                globalSecureRandom.NextBytes(new byte[16]); // Force it to seed itself so it blocks now not later.
            }
            return globalSecureRandom;
        }
    }
}
