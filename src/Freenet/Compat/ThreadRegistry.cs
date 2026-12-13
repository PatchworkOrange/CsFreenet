using System.Collections.Concurrent;
using System.Diagnostics;

namespace Freenet.Compat;

/// <summary>A live thread as seen by diagnostics (java.lang.Thread's informational getters).</summary>
public interface IThreadView
{
    long GetId();

    string? GetName();

    int GetPriority();

    /// <summary>PooledExecutor job id, or the thread id for other threads.</summary>
    long GetJobId();

    string GetState();

    /// <summary>Thread group name ("main" for everything: .NET has no thread groups).</summary>
    string GetThreadGroupName();

    /// <summary>Accumulated CPU time in nanoseconds, or -1 if unavailable.</summary>
    long GetCpuTimeNanos();
}

/// <summary>
/// Stands in for Java's root ThreadGroup: every NativeThread and JavaThread registers itself
/// while running, so activeCount()/enumerate() see the node's threads.
/// </summary>
public static class ThreadRegistry
{
    private static readonly ConcurrentDictionary<long, IThreadView> live = new();

    [ThreadStatic] private static long cpuOsTid;

    public static void Register(IThreadView t) => live[t.GetId()] = t;

    public static void Unregister(IThreadView t) => live.TryRemove(t.GetId(), out _);

    public static int ActiveCount() => live.Count;

    public static IThreadView[] Snapshot() => live.Values.ToArray();

    /// <summary>Best-effort CPU time of a managed thread (Linux: /proc task stat; elsewhere -1).</summary>
    public static long CpuTimeNanos(int osThreadId)
    {
        if (osThreadId <= 0) return -1;
        try
        {
            if (OperatingSystem.IsLinux())
            {
                string stat = File.ReadAllText("/proc/self/task/" + osThreadId + "/stat");
                int close = stat.LastIndexOf(')');
                string[] f = stat[(close + 2)..].Split(' ');
                // fields after ')' start at index 3 (state); utime=14, stime=15 -> f[11], f[12]
                long ticks = long.Parse(f[11]) + long.Parse(f[12]);
                return ticks * 10_000_000L; // USER_HZ is 100 on all mainstream Linux kernels
            }
            if (OperatingSystem.IsWindows())
            {
                foreach (ProcessThread pt in Process.GetCurrentProcess().Threads)
                    if (pt.Id == osThreadId) return pt.TotalProcessorTime.Ticks * 100;
            }
        }
        catch (Exception) { }
        return -1;
    }

    /// <summary>The OS thread id of the calling thread (for CpuTimeNanos).</summary>
    public static int CurrentOsThreadId()
    {
        try
        {
            if (OperatingSystem.IsLinux()) return (int)Interop.gettid();
            if (OperatingSystem.IsWindows()) return (int)Interop.GetCurrentThreadId();
        }
        catch (Exception) { }
        return 0;
    }

    private static class Interop
    {
        [System.Runtime.InteropServices.DllImport("libc", SetLastError = false)]
        internal static extern int gettid();

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        internal static extern uint GetCurrentThreadId();
    }
}

/// <summary>java.lang.ThreadGroup, reduced to the root group backed by ThreadRegistry.</summary>
public sealed class JavaThreadGroup
{
    public static readonly JavaThreadGroup Root = new();

    private JavaThreadGroup() { }

    public string GetName() => "main";

    public JavaThreadGroup? GetParent() => null;

    public int ActiveCount() => ThreadRegistry.ActiveCount();

    /// <summary>Copies live threads into the array; returns how many were copied.</summary>
    public int Enumerate(IThreadView?[] into)
    {
        var snap = ThreadRegistry.Snapshot();
        int n = Math.Min(snap.Length, into.Length);
        Array.Copy(snap, into, n);
        return n;
    }
}
