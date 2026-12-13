/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
// Hand port of freenet.node.diagnostics.threads.DefaultThreadDiagnostics.
// Java reads per-thread CPU time from ThreadMXBean; here ThreadRegistry supplies it
// (from /proc on Linux, ProcessThread on Windows).
using Freenet.Compat;
using Freenet.Support;

namespace Freenet.Node.Diagnostics.Threads;

/// <summary>Periodically snapshots the node's threads (with CPU used per interval) into NodeThreadInfo.</summary>
public partial class DefaultThreadDiagnostics : IRunnable, IThreadDiagnostics
{
    private readonly string name;
    private readonly int monitorInterval;
    private readonly NodeStats nodeStats;
    private readonly ITicker ticker;

    /// <summary>Sleep interval to calculate % CPU used by each thread.</summary>
    private const int DEFAULT_MONITOR_INTERVAL = 1000;
    private const string DEFAULT_MONITOR_THREAD_NAME = "NodeDiagnostics: thread monitor";

    private readonly AtomicReference<NodeThreadSnapshot> nodeThreadSnapshot =
        new(new NodeThreadSnapshot(new List<NodeThreadInfo>(), DEFAULT_MONITOR_INTERVAL));

    /// <summary>Tracks each job's CPU time between intervals.</summary>
    private readonly Dictionary<long, ThreadSnapshot> threadSnapshot = new();

    public DefaultThreadDiagnostics(NodeStats nodeStats, ITicker ticker, string name, int monitorInterval)
    {
        this.nodeStats = nodeStats;
        this.ticker = ticker;
        this.name = name;
        this.monitorInterval = monitorInterval;
    }

    public DefaultThreadDiagnostics(NodeStats nodeStats, ITicker ticker)
        : this(nodeStats, ticker, DEFAULT_MONITOR_THREAD_NAME, DEFAULT_MONITOR_INTERVAL) { }

    public virtual NodeThreadSnapshot GetThreadSnapshot() => nodeThreadSnapshot.Get();

    private void ScheduleNext(int interval) => ticker.QueueTimedJob(this, name, interval, false, true);

    public virtual void Start() => ScheduleNext(0);

    public virtual void Stop() => ticker.RemoveQueuedJob(this);

    private void ScheduleNext() => ScheduleNext(monitorInterval);

    /// <summary>CPU nanoseconds the thread's job used since the previous snapshot (0 the first time).</summary>
    private long GetCpuTimeDelta(IThreadView thread)
    {
        long jobId, current;
        string? tname;
        lock (thread)
        {
            tname = thread.GetName();
            current = Math.Max(0, thread.GetCpuTimeNanos());
            jobId = thread.GetJobId();
        }
        threadSnapshot.TryGetValue(jobId, out var snapshot);
        long cpuUsage = current - (snapshot != null ? snapshot.GetCpu() : 0);
        threadSnapshot[jobId] = new ThreadSnapshot(current, tname ?? "");
        return cpuUsage;
    }

    /// <summary>CPU time and thread name at the moment of measurement (pooled threads get renamed).</summary>
    public partial class ThreadSnapshot
    {
        internal readonly long cpu;
        internal readonly string name;

        public ThreadSnapshot(long cpu, string name)
        {
            this.cpu = cpu;
            this.name = name;
        }

        public virtual string GetName() => name;

        public virtual long GetCpu() => cpu;
    }

    private void PurgeInactiveThreads(IList<NodeThreadInfo> threads)
    {
        var active = new HashSet<long>(threads.Select(t => t.GetJobId()));
        foreach (long key in threadSnapshot.Keys.ToList())
            if (!active.Contains(key)) threadSnapshot.Remove(key);
    }

    private string GetJobName(IThreadView thread) =>
        threadSnapshot.TryGetValue(thread.GetJobId(), out var ts) ? ts.GetName() : thread.GetName() ?? "";

    public virtual void Run()
    {
        var threads = new List<NodeThreadInfo>();
        foreach (IThreadView? thread in nodeStats.GetThreads())
        {
            if (thread == null || thread.GetJobId() == 0) continue;
            threads.Add(new NodeThreadInfo(
                thread.GetId(),
                thread.GetJobId(),
                GetCpuTimeDelta(thread),
                GetJobName(thread),
                thread.GetPriority(),
                thread.GetThreadGroupName(),
                thread.GetState()));
        }
        nodeThreadSnapshot.Set(new NodeThreadSnapshot(threads, monitorInterval));
        PurgeInactiveThreads(threads);
        ScheduleNext();
    }
}
