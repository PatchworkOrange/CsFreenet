namespace Freenet.Compat;

/// <summary>
/// java.lang.Thread for subclassing: .NET's Thread is sealed, so this wraps one. Override Run(),
/// or pass a runnable. Daemon maps to IsBackground.
/// </summary>
public class JavaThread : IRunnable, IThreadView
{
    private readonly Thread thread;
    private readonly IRunnable? target;

    public JavaThread() : this(null, null) { }

    public JavaThread(string name) : this(null, name) { }

    public JavaThread(IRunnable? target, string? name = null)
    {
        this.target = target;
        thread = new Thread(() =>
        {
            osThreadId = ThreadRegistry.CurrentOsThreadId();
            ThreadRegistry.Register(this);
            try { Run(); }
            finally { ThreadRegistry.Unregister(this); }
        });
        if (name != null) thread.Name = name;
    }

    public virtual void Run() => target?.Run();

    /// <summary>Thread.sleep(millis).</summary>
    public static void Sleep(long millis) => Thread.Sleep(TimeSpan.FromMilliseconds(Math.Max(0, millis)));

    /// <summary>Thread.currentThread().</summary>
    public static Thread CurrentThread() => Thread.CurrentThread;

    private volatile int osThreadId;

    private int priority = 5;

    public long GetId() => thread.ManagedThreadId;

    public int GetPriority() => priority;

    public long GetJobId() => GetId();

    public string GetState() => thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? "WAITING" : thread.IsAlive ? "RUNNABLE" : "TERMINATED";

    public string GetThreadGroupName() => "main";

    public long GetCpuTimeNanos() => ThreadRegistry.CpuTimeNanos(osThreadId);

    public void Start() => thread.Start();

    public void Join() => thread.Join();

    public bool Join(long millis) => thread.Join(TimeSpan.FromMilliseconds(millis));

    public bool IsAlive() => thread.IsAlive;

    public void Interrupt() => thread.Interrupt();

    public void SetDaemon(bool daemon) => thread.IsBackground = daemon;

    public bool IsDaemon() => thread.IsBackground;

    public string? GetName() => thread.Name;

    public void SetName(string name) => thread.Name = name;

    public void SetPriority(int p) => priority = p;

    public Thread UnderlyingThread => thread;
}

/// <summary>java.lang.Thread instance methods on .NET threads (Thread.currentThread()).</summary>
public static class JavaThreadExtensions
{
    /// <summary>Thread.setName: .NET allows renaming since .NET Core 3; ignore failures like a SecurityException.</summary>
    public static void SetName(this Thread t, string name)
    {
        try { t.Name = name; } catch (InvalidOperationException) { }
    }

    public static string? GetName(this Thread t) => t.Name;

    public static int GetPriority(this Thread t) => Freenet.Support.IO.NativeThread.CurrentNativeThread is { } nt && ReferenceEquals(nt.GetThread(), t) ? nt.GetPriority() : 5;

    public static long GetId(this Thread t) => t.ManagedThreadId;

    public static bool IsDaemon(this Thread t) => t.IsBackground;
}
