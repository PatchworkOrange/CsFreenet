using System.Runtime.InteropServices;
using Freenet.Compat;

namespace Freenet.Support.IO;

/// <summary>
/// A thread with a Java-style priority (1-10) which, on Linux, is also applied as a native nice
/// level so low-priority work really yields to the packet sender. .NET's Thread is sealed, so
/// this wraps one instead of extending it: subclasses override <see cref="RealRun"/>, or pass an
/// <see cref="IRunnable"/>. Converted from freenet.support.io.NativeThread.
/// </summary>
public class NativeThread : IThreadView
{
    public static readonly bool _loadNative;
    private static bool _disabled;

    /// <summary>Java's Thread.MAX_PRIORITY - Thread.MIN_PRIORITY.</summary>
    public const int JAVA_PRIORITY_RANGE = 10 - 1;

    private static readonly int NATIVE_PRIORITY_BASE;
    public static readonly int NATIVE_PRIORITY_RANGE;

    private int currentPriority = 10;
    private readonly bool dontCheckRenice;

    public static readonly bool HAS_THREE_NICE_LEVELS;
    public static readonly bool HAS_ENOUGH_NICE_LEVELS;
    public static readonly bool HAS_PLENTY_NICE_LEVELS;

    /// <summary>Thread priority levels (Java priority values). Converted from NativeThread.PriorityLevel.</summary>
    public sealed class PriorityLevel : JavaEnum<PriorityLevel>
    {
        public static readonly PriorityLevel MIN_PRIORITY = new(0, nameof(MIN_PRIORITY), 1);
        public static readonly PriorityLevel LOW_PRIORITY = new(1, nameof(LOW_PRIORITY), 3);
        public static readonly PriorityLevel NORM_PRIORITY = new(2, nameof(NORM_PRIORITY), 5);
        public static readonly PriorityLevel HIGH_PRIORITY = new(3, nameof(HIGH_PRIORITY), 7);
        public static readonly PriorityLevel MAX_PRIORITY = new(4, nameof(MAX_PRIORITY), 10);

        private static readonly PriorityLevel[] all = [MIN_PRIORITY, LOW_PRIORITY, NORM_PRIORITY, HIGH_PRIORITY, MAX_PRIORITY];

        public readonly int value;

        private PriorityLevel(int ordinal, string name, int value) : base(ordinal, name)
        {
            this.value = value;
        }

        public static PriorityLevel[] Values() => (PriorityLevel[])all.Clone();

        public static PriorityLevel FromValue(int value) => all.FirstOrDefault(l => l.value == value) ?? throw new ArgumentException();
    }

    public static readonly int ENOUGH_NICE_LEVELS = 5;

    public const int MIN_PRIORITY = 1;
    public const int LOW_PRIORITY = 3;
    public const int NORM_PRIORITY = 5;
    public const int HIGH_PRIORITY = 7;
    public const int MAX_PRIORITY = 10;

    /// <summary>The Java priority of the current thread (Thread.currentThread().getPriority()); 5 for threads not started by NativeThread.</summary>
    [ThreadStatic] private static int threadPriority;

    public static int CurrentThreadPriority => threadPriority == 0 ? NORM_PRIORITY : threadPriority;

    [ThreadStatic] private static NativeThread current;

    /// <summary>The NativeThread running on this thread, or null.</summary>
    public static NativeThread CurrentNativeThread => current;

    static NativeThread()
    {
        bool maybeLoadNative = OperatingSystem.IsLinux();
        if (maybeLoadNative)
        {
            try
            {
                NATIVE_PRIORITY_BASE = LinuxNativeThread.getpriority(0, 0);
                NATIVE_PRIORITY_RANGE = 20 - NATIVE_PRIORITY_BASE;
                Console.WriteLine("Using the NativeThread implementation (base nice level is " + NATIVE_PRIORITY_BASE + ')');
                HAS_THREE_NICE_LEVELS = NATIVE_PRIORITY_RANGE >= 3;
                HAS_ENOUGH_NICE_LEVELS = NATIVE_PRIORITY_RANGE >= ENOUGH_NICE_LEVELS;
                HAS_PLENTY_NICE_LEVELS = NATIVE_PRIORITY_RANGE >= JAVA_PRIORITY_RANGE;
                if (!(HAS_ENOUGH_NICE_LEVELS && HAS_THREE_NICE_LEVELS))
                    Console.Error.WriteLine("WARNING!!! The process has been niced down to a level which won't allow it to schedule threads properly! LOWER THE NICE LEVEL!!");
                _loadNative = true;
                return;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                // Fall through to the non-native defaults.
            }
        }
        NATIVE_PRIORITY_BASE = 0;
        NATIVE_PRIORITY_RANGE = 19;
        HAS_THREE_NICE_LEVELS = true;
        HAS_ENOUGH_NICE_LEVELS = true;
        HAS_PLENTY_NICE_LEVELS = true;
        _loadNative = false;
    }

    private static class LinuxNativeThread
    {
        // On Linux, PRIO_PROCESS (0) with who=0 applies to the calling thread only.
        [DllImport("libc", SetLastError = true)]
        internal static extern int getpriority(int which, int who);

        [DllImport("libc", SetLastError = true)]
        internal static extern int setpriority(int which, int who, int prio);
    }

    private readonly Thread thread;
    private readonly IRunnable target;

    public NativeThread(string name, int priority, bool dontCheckRenice) : this(null, name, priority, dontCheckRenice) { }

    public NativeThread(IRunnable r, string name, int priority, bool dontCheckRenice)
    {
        target = r;
        currentPriority = priority;
        this.dontCheckRenice = dontCheckRenice;
        thread = new Thread(Run) { Name = name };
    }

    private void Run()
    {
        current = this;
        osThreadId = ThreadRegistry.CurrentOsThreadId();
        ThreadRegistry.Register(this);
        try
        {
            if (!SetNativePriority(currentPriority)) Console.Error.WriteLine("setNativePriority(" + currentPriority + ") has failed!");
            target?.Run();
            RealRun();
        }
        finally
        {
            ThreadRegistry.Unregister(this);
        }
    }

    private volatile int osThreadId;

    public long GetId() => thread.ManagedThreadId;

    public int GetPriority() => currentPriority;

    public virtual long GetJobId() => GetId();

    public string GetState() => thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? "WAITING" : thread.IsAlive ? "RUNNABLE" : "TERMINATED";

    public string GetThreadGroupName() => "main";

    public long GetCpuTimeNanos() => ThreadRegistry.CpuTimeNanos(osThreadId);

    string? IThreadView.GetName() => GetName();

    /// <summary>Override to provide the thread's body (when no IRunnable was given).</summary>
    public virtual void RealRun() { }

    public void Start() => thread.Start();

    public void SetDaemon(bool daemon) => thread.IsBackground = daemon;

    public bool IsDaemon() => thread.IsBackground;

    public string GetName() => thread.Name;

    public void SetName(string name)
    {
        try { thread.Name = name; } catch (InvalidOperationException) { }
    }

    public bool IsAlive() => thread.IsAlive;

    public void Join() => thread.Join();

    public bool Join(int millis) => thread.Join(millis);

    public void Interrupt() => thread.Interrupt();

    /// <summary>The underlying .NET thread.</summary>
    public Thread GetThread() => thread;

    private static ThreadPriority ToDotNet(int prio) => prio switch
    {
        <= 2 => ThreadPriority.Lowest,
        <= 4 => ThreadPriority.BelowNormal,
        <= 6 => ThreadPriority.Normal,
        <= 8 => ThreadPriority.AboveNormal,
        _ => ThreadPriority.Highest,
    };

    private bool SetNativePriority(int prio)
    {
        Logger.Minor(this, "setNativePriority(" + prio + ")");
        threadPriority = prio;
        try { Thread.CurrentThread.Priority = ToDotNet(prio); } catch (Exception) { }
        if (!_loadNative)
        {
            Logger.Minor(this, "_loadNative is false");
            return true;
        }
        int realPrio = LinuxNativeThread.getpriority(0, 0);
        if (_disabled)
        {
            Logger.Normal(this, "Not setting native priority as disabled due to renicing");
            return false;
        }
        if (NATIVE_PRIORITY_BASE != realPrio && !dontCheckRenice)
        {
            // The user has reniced freenet or we didn't use the PacketSender to create the thread:
            // either way it's bad for us. Let's display a warning and disable the native priorities.
            _disabled = true;
            Logger.Error(this, "Freenet has detected it has been reniced : THAT'S BAD, DON'T DO IT! Nice level detected statically: " + NATIVE_PRIORITY_BASE + " actual nice level: " + realPrio + " on " + this);
            Console.Error.WriteLine("Freenet has detected it has been reniced : THAT'S BAD, DON'T DO IT! Nice level detected statically: " + NATIVE_PRIORITY_BASE + " actual nice level: " + realPrio + " on " + this);
            return false;
        }
        int linuxPriority = NATIVE_PRIORITY_BASE + NATIVE_PRIORITY_RANGE - (NATIVE_PRIORITY_RANGE * (prio - MIN_PRIORITY)) / JAVA_PRIORITY_RANGE;
        if (linuxPriority == realPrio) return true; // Ok
        // Sanity check: tell the user if we have been reniced since the start
        if (prio < currentPriority)
            throw new InvalidOperationException("You're trying to set a thread priority above the current value!! It's not possible if you aren't root" +
                                                " and shouldn't ever occur in our code. (asked=" + prio + ':' + linuxPriority + " currentMax=" + currentPriority + ':' +
                                                NATIVE_PRIORITY_BASE + ") SHOULD NOT HAPPEN, please report!");
        Logger.Minor(this, "Setting native priority to " + linuxPriority + " (base=" + NATIVE_PRIORITY_BASE + ") for " + this);
        return LinuxNativeThread.setpriority(0, 0, linuxPriority) > -1;
    }

    public int GetNativePriority() => currentPriority;

    public static bool UsingNativeCode() => _loadNative && !_disabled;

    public static string NormalizeName(string name)
    {
        if (name.Contains(" for ")) name = name[..name.IndexOf(" for ", StringComparison.Ordinal)];
        if (name.IndexOf('@') != -1) name = name[..name.IndexOf('@')];
        if (name.IndexOf('(') != -1) name = name[..name.IndexOf('(')];
        return name.Trim();
    }

    public string GetNormalizedName() => NormalizeName(GetName());

    public override string ToString() => "Thread[" + GetName() + "," + currentPriority + "]";
}
