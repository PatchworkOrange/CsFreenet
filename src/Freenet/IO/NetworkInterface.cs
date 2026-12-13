using System.Net;
using System.Net.Sockets;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support;

namespace Freenet.IO;

/// <summary>
/// Listens on one port on several addresses ("bindTo"), accepting connections only from allowed
/// hosts. Used by FCP, FProxy and the other TCP services.
/// </summary>
public class NetworkInterface : IDisposable
{
    private static volatile bool logMINOR;

    static NetworkInterface()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(NetworkInterface))));
    }

    public const string DEFAULT_BIND_TO = AllowedHosts.DEFAULT_BIND_TO;

    private readonly object sync = new();
    private readonly List<Acceptor> acceptors = [];
    private readonly Queue<Socket> acceptedSockets = new();
    protected readonly AllowedHosts allowedHosts;
    private int timeout;
    private readonly int port;
    private int runningAcceptors;
    private volatile bool shutdown;
    private readonly IExecutor executor;

    /// <summary>Set by the node's shutdown hook (WrapperManager.hasShutdownHookBeenTriggered()).</summary>
    public static volatile bool ShutdownHookTriggered;

    // FIXME make configurable
    internal const int maxQueueLength = 100;

    public static NetworkInterface Create(int port, string? bindTo, string? allowedHosts, IExecutor executor, bool ignoreUnbindableIP6)
    {
        var iface = new NetworkInterface(port, allowedHosts, executor);
        iface.BindOrReport(bindTo, ignoreUnbindableIP6);
        return iface;
    }

    protected void BindOrReport(string? bindTo, bool ignoreUnbindableIP6)
    {
        string[]? failedBind = SetBindTo(bindTo, ignoreUnbindableIP6);
        if (failedBind != null)
            Console.Error.WriteLine("Could not bind to some of the interfaces specified for port " + port + " : [" + string.Join(", ", failedBind) + "]");
    }

    protected NetworkInterface(int port, string? allowedHosts, IExecutor executor)
    {
        this.port = port;
        this.allowedHosts = new AllowedHosts(allowedHosts);
        this.executor = executor;
    }

    public int GetPort() => port;

    /// <summary>The stream for an accepted connection; the SSL interface wraps it in TLS.</summary>
    public virtual Stream GetStream(Socket socket) => new NetworkStream(socket, true);

    /// <summary>Binds to the given comma-separated addresses; returns those that failed, or null.</summary>
    public string[]? SetBindTo(string? bindTo, bool ignoreUnbindableIP6)
    {
        if (string.IsNullOrEmpty(bindTo)) bindTo = DEFAULT_BIND_TO;
        var bindToTokenList = Java.Tokenize(bindTo, ",").Select(t => t.JavaTrim()).ToList();
        List<string>? brokenList = null;
        // Stop the old acceptors.
        foreach (Acceptor acceptor in GrabAcceptors()) acceptor.Close();
        lock (sync)
        {
            while (runningAcceptors > 0)
            {
                Monitor.Wait(sync);
                if (shutdown || ShutdownHookTriggered) return null;
            }
        }
        foreach (string address in bindToTokenList)
        {
            IPEndPoint? addr = null;
            Socket? serverSocket = null;
            try
            {
                InetAddress ia = InetAddress.GetByName(address);
                addr = new IPEndPoint(ia.ToIPAddress(), port);
                serverSocket = new Socket(addr.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                if (addr.AddressFamily == AddressFamily.InterNetworkV6) serverSocket.DualMode = false;
                // SO_REUSEADDR: on Windows it would allow stealing the port, so use the default (exclusive) there.
                if (!OperatingSystem.IsWindows()) serverSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                serverSocket.Bind(addr);
                serverSocket.Listen(50); // Java's default backlog
                var acceptor = new Acceptor(this, serverSocket);
                lock (sync)
                {
                    acceptors.Add(acceptor);
                    runningAcceptors++;
                    executor.Execute(acceptor, "Network Interface Acceptor for " + addr);
                }
            }
            catch (Exception e) when (e is SocketException or IOException)
            {
                serverSocket?.Dispose();
                if (e is SocketException && ignoreUnbindableIP6 && addr != null && addr.AddressFamily == AddressFamily.InterNetworkV6) continue;
                Console.Error.WriteLine("Unable to bind to address " + address + " for port " + port);
                Logger.Error(this, "Unable to bind to address " + address + " for port " + port);
                (brokenList ??= []).Add(address);
            }
        }
        // Signal at the end, even if the last one didn't succeed.
        lock (sync) Monitor.PulseAll(sync);
        return brokenList?.ToArray();
    }

    public void SetAllowedHosts(string? allowedHosts) => this.allowedHosts.SetAllowedHosts(allowedHosts);

    /// <summary>Sets the accept timeout in ms (0 = none): Accept() then returns null when it expires.</summary>
    public void SetSoTimeout(int timeout)
    {
        this.timeout = timeout;
    }

    /// <summary>Waits for a connection; null on shutdown, if not bound, or (with a timeout set) on timeout.</summary>
    public Socket? Accept()
    {
        lock (sync)
        {
            Socket? socket;
            while (!acceptedSockets.TryDequeue(out socket))
            {
                if (shutdown) return null;
                if (ShutdownHookTriggered) return null;
                if (acceptors.Count == 0) return null;
                if (timeout > 0)
                {
                    Monitor.Wait(sync, timeout);
                    acceptedSockets.TryDequeue(out socket);
                    break;
                }
                Monitor.Wait(sync);
            }
            return socket;
        }
    }

    public void Dispose() => Close();

    public void Close()
    {
        shutdown = true;
        foreach (Acceptor acceptor in GrabAcceptors()) acceptor.Close();
        lock (sync)
        {
            Monitor.PulseAll(sync);
            while (acceptedSockets.TryDequeue(out Socket? s)) s.Dispose();
        }
    }

    private Acceptor[] GrabAcceptors()
    {
        lock (sync)
        {
            Acceptor[] old = acceptors.ToArray();
            acceptors.Clear();
            return old;
        }
    }

    private void AcceptorStopped()
    {
        lock (sync)
        {
            runningAcceptors--;
            Monitor.PulseAll(sync);
        }
    }

    private sealed class Acceptor(NetworkInterface iface, Socket serverSocket) : IRunnable
    {
        private volatile bool closed;

        public void Close()
        {
            closed = true;
            serverSocket.Dispose();
        }

        public void Run()
        {
            try
            {
                while (!closed)
                {
                    try
                    {
                        Socket clientSocket = serverSocket.Accept();
                        InetAddress clientAddress = InetAddress.FromIPAddress(((IPEndPoint)clientSocket.RemoteEndPoint!).Address);
                        if (logMINOR) Logger.Minor(typeof(Acceptor), "Connection from " + clientAddress);
                        AddressIdentifier.AddressType clientAddressType = AddressIdentifier.GetAddressType(clientAddress.GetHostAddress());
                        bool queued = false;
                        if (iface.allowedHosts.Allowed(clientAddressType, clientAddress))
                        {
                            lock (iface.sync)
                            {
                                if (iface.acceptedSockets.Count <= maxQueueLength)
                                {
                                    iface.acceptedSockets.Enqueue(clientSocket);
                                    Monitor.PulseAll(iface.sync);
                                    queued = true;
                                }
                            }
                        }
                        if (!queued)
                        {
                            clientSocket.Dispose();
                            Logger.Normal(typeof(Acceptor), "Denied connection to " + clientAddress);
                        }
                    }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException or IOException)
                    {
                        if (logMINOR) Logger.Minor(this, "Caught " + e);
                    }
                }
            }
            finally
            {
                iface.AcceptorStopped();
            }
        }
    }

    public string GetAllowedHosts() => allowedHosts.GetAllowedHosts();

    public bool IsBound()
    {
        lock (sync) return acceptors.Count != 0;
    }

    public void WaitBound()
    {
        lock (sync)
        {
            if (acceptors.Count != 0) return;
            while (true)
            {
                Logger.Error(this, "Network interface isn't bound, waiting");
                Monitor.Wait(sync);
                if (acceptors.Count != 0)
                {
                    Logger.Error(this, "Finished waiting, network interface is now bound");
                    return;
                }
                if (shutdown || ShutdownHookTriggered) return;
            }
        }
    }
}

/// <summary>A NetworkInterface whose connections use TLS (see <see cref="SSL"/>).</summary>
public class SSLNetworkInterface : NetworkInterface
{
    public static new NetworkInterface Create(int port, string? bindTo, string? allowedHosts, IExecutor executor, bool ignoreUnbindableIP6)
    {
        var iface = new SSLNetworkInterface(port, allowedHosts, executor);
        iface.BindOrReport(bindTo, ignoreUnbindableIP6);
        return iface;
    }

    protected SSLNetworkInterface(int port, string? allowedHosts, IExecutor executor) : base(port, allowedHosts, executor) { }

    /// <summary>The TLS handshake is done here (Java does it lazily on first use of the socket).</summary>
    public override Stream GetStream(Socket socket) => SSL.AuthenticateAsServer(new NetworkStream(socket, true));
}
