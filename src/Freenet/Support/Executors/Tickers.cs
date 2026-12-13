using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.IO;

namespace Freenet.Support;

/// <summary>
/// The node's ticker: one max-priority thread that runs timed jobs (fast ones directly, the rest
/// via the executor). Converted from freenet.support.PrioritizedTicker.
/// </summary>
public class PrioritizedTicker : ITicker, IRunnable
{
    private static volatile bool logMINOR;

    static PrioritizedTicker()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PrioritizedTicker))));
    }

    /// <summary>A queued job; equal when it wraps the same job object (whatever the name).</summary>
    private sealed class Job
    {
        internal readonly string name;
        internal readonly IRunnable job;

        internal Job(string name, IRunnable job)
        {
            this.name = name;
            this.job = job;
        }

        public override bool Equals(object o) => o is Job j && ReferenceEquals(j.job, job);

        public override int GetHashCode() => job.GetHashCode();

        public override string ToString() => name + ":" + job;
    }

    /// <summary>Time → Job or Job[].</summary>
    private readonly SortedDictionary<long, object> timedJobsByTime = new();
    private readonly Dictionary<Job, long> timedJobsQueued = new();
    internal readonly NativeThread myThread;
    internal readonly IExecutor executor;
    internal const int MAX_SLEEP_TIME = 200;

    public PrioritizedTicker(IExecutor executor, int portNumber)
    {
        this.executor = executor;
        myThread = new NativeThread(this, "Ticker thread for " + portNumber, NativeThread.MAX_PRIORITY, false);
        myThread.SetDaemon(true);
    }

    public void Start()
    {
        Logger.Normal(this, "Starting Ticker");
        Console.WriteLine("Starting Ticker");
        myThread.Start();
    }

    public void Run()
    {
        if (logMINOR) Logger.Minor(this, "In Ticker.run()");
        while (true)
        {
            try
            {
                RealRun();
            }
            catch (Exception t)
            {
                Logger.Error(this, "Caught in PacketSender: " + t, t);
                Console.Error.WriteLine("Caught in PacketSender: " + t);
            }
        }
    }

    private void RealRun()
    {
        long now = Java.CurrentTimeMillis();
        List<Job> jobsToRun = null;
        long sleepTime = MAX_SLEEP_TIME;
        lock (timedJobsByTime)
        {
            while (timedJobsByTime.Count > 0)
            {
                long tRun = timedJobsByTime.Keys.First();
                if (tRun <= now)
                {
                    jobsToRun ??= [];
                    object o = timedJobsByTime[tRun];
                    timedJobsByTime.Remove(tRun);
                    if (o is Job[] arr)
                    {
                        foreach (Job r in arr)
                        {
                            jobsToRun.Add(r);
                            timedJobsQueued.Remove(r);
                        }
                    }
                    else
                    {
                        var r = (Job)o;
                        jobsToRun.Add(r);
                        timedJobsQueued.Remove(r);
                    }
                }
                else
                {
                    sleepTime = System.Math.Min(sleepTime, tRun - now);
                    break;
                }
            }
        }

        if (jobsToRun != null)
        {
            foreach (Job r in jobsToRun)
            {
                if (logMINOR) Logger.Minor(this, "Running " + r);
                if (r.job is IFastRunnable)
                {
                    // Run directly *on the ticker thread*, it's fast.
                    try { r.job.Run(); }
                    catch (Exception t) { Logger.Error(this, "Caught " + t + " running " + r, t); }
                }
                else
                {
                    try
                    {
                        executor.Execute(r.job, r.name, true);
                    }
                    catch (Exception t)
                    {
                        Logger.Error(this, "Caught in PacketSender: " + t, t);
                        Console.Error.WriteLine("Caught in PacketSender: " + t);
                        Console.Error.WriteLine("Will retry above failed operation...");
                        QueueTimedJob(r.job, r.name, 200, true, false);
                    }
                }
            }
        }

        if (sleepTime > 0)
        {
            try { Sleep(sleepTime); }
            catch (ThreadInterruptedException) { }
        }
    }

    protected virtual void Sleep(long sleepTime)
    {
        if (logMINOR) Logger.Minor(this, "Sleeping for " + sleepTime);
        lock (this) Monitor.Wait(this, (int)sleepTime);
    }

    public void QueueTimedJob(IRunnable job, long offset) => QueueTimedJob(job, "Scheduled job: " + job, offset, false, false);

    public void QueueTimedJob(IRunnable runner, string name, long offset, bool runOnTickerAnyway, bool noDupes)
    {
        long now = Java.CurrentTimeMillis();
        if (offset < 0) offset = 0;
        QueueTimedJobInner(runner, name, now + offset, offset, runOnTickerAnyway, noDupes);
    }

    public void QueueTimedJobAbsolute(IRunnable runner, string name, long time, bool runOnTickerAnyway, bool noDupes)
    {
        long now = Java.CurrentTimeMillis();
        QueueTimedJobInner(runner, name, time, time - now, runOnTickerAnyway, noDupes);
    }

    private void QueueTimedJobInner(IRunnable runner, string name, long runJobAt, long offset, bool runOnTickerAnyway, bool noDupes)
    {
        if (noDupes) runOnTickerAnyway = true;
        if (offset <= 0 && !runOnTickerAnyway)
        {
            if (logMINOR) Logger.Minor(this, "Running directly: " + runner);
            executor.Execute(runner, name);
            return;
        }
        var job = new Job(name, runner);
        lock (timedJobsByTime)
        {
            if (noDupes && timedJobsQueued.TryGetValue(job, out long alreadyQueuedAt))
            {
                if (alreadyQueuedAt <= runJobAt)
                {
                    Logger.Normal(this, "Not re-running as already queued: " + runner + " for " + name);
                    return;
                }
                RemoveQueuedJobInner(job, alreadyQueuedAt);
            }
            if (!timedJobsByTime.TryGetValue(runJobAt, out object o)) timedJobsByTime[runJobAt] = job;
            else if (o is Job j) timedJobsByTime[runJobAt] = new[] { j, job };
            else if (o is Job[] r)
            {
                var jobs = new Job[r.Length + 1];
                Array.Copy(r, jobs, r.Length);
                jobs[^1] = job;
                timedJobsByTime[runJobAt] = jobs;
            }
            timedJobsQueued[job] = runJobAt;
        }
        if (offset < MAX_SLEEP_TIME) WakeUp();
    }

    internal void WakeUp()
    {
        lock (this) Monitor.PulseAll(this);
    }

    public IExecutor GetExecutor() => executor;

    internal int QueuedJobs()
    {
        lock (timedJobsByTime) return timedJobsQueued.Count;
    }

    internal int QueuedJobsUniqueTimes()
    {
        lock (timedJobsByTime) return timedJobsByTime.Count;
    }

    public void RemoveQueuedJob(IRunnable runnable)
    {
        var job = new Job(null, runnable);
        lock (timedJobsByTime)
        {
            if (timedJobsQueued.Remove(job, out long t)) RemoveQueuedJobInner(job, t);
        }
    }

    private void RemoveQueuedJobInner(Job job, long t)
    {
        if (!timedJobsByTime.TryGetValue(t, out object o)) return;
        if (o is Job)
        {
            timedJobsByTime.Remove(t);
            return;
        }
        var jobs = (Job[])o;
        var newJobs = jobs.Where(j => !j.Equals(job)).ToArray();
        if (newJobs.Length == 0) timedJobsByTime.Remove(t);
        else if (newJobs.Length == 1) timedJobsByTime[t] = newJobs[0];
        else timedJobsByTime[t] = newJobs;
    }
}

/// <summary>A simple timer-based ticker (used by tests and tools). Converted from freenet.support.TrivialTicker.</summary>
public class TrivialTicker : ITicker
{
    private readonly IExecutor executor;
    private readonly Dictionary<IRunnable, System.Threading.Timer> jobs = new(ReferenceEqualityComparer.Instance);
    private bool running = true;

    public TrivialTicker(IExecutor executor)
    {
        this.executor = executor;
    }

    public void QueueTimedJob(IRunnable job, long offset) => QueueTimedJob(job, "Delayed task: " + job, offset, false, false);

    public void QueueTimedJob(IRunnable job, string name, long offset, bool runOnTickerAnyway, bool noDupes)
    {
        lock (this)
        {
            if (!running) return;
            if (noDupes && jobs.ContainsKey(job)) return;
            System.Threading.Timer t = null;
            t = new System.Threading.Timer(_ =>
            {
                lock (this)
                {
                    // We must do this before job.run() in case the job re-schedules itself.
                    if (jobs.TryGetValue(job, out var cur) && ReferenceEquals(cur, t)) jobs.Remove(job);
                }
                t.Dispose();
                if (job is IFastRunnable) job.Run();
                else executor.Execute(job, name);
            }, null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            jobs[job] = t;
            t.Change(System.Math.Max(0, offset), System.Threading.Timeout.Infinite);
        }
    }

    public void CancelTimedJob(IRunnable job) => RemoveQueuedJob(job);

    public void RemoveQueuedJob(IRunnable job)
    {
        lock (this)
        {
            if (!running) return;
            if (jobs.Remove(job, out var t)) t.Dispose();
        }
    }

    public void RescheduleTimedJob(IRunnable job, string name, long newOffset)
    {
        lock (this)
        {
            RemoveQueuedJob(job);
            QueueTimedJob(job, name, newOffset, false, false); // Don't dupe-check, we are synchronized
        }
    }

    /// <summary>Stop: cancel all pending timers.</summary>
    public void Shutdown()
    {
        lock (this)
        {
            running = false;
            foreach (var t in jobs.Values)
            {
                using var done = new ManualResetEvent(false);
                if (t.Dispose(done)) done.WaitOne();
            }
            jobs.Clear();
        }
    }

    public IExecutor GetExecutor() => executor;

    /// <summary>(Java recursed into itself here, overflowing the stack; this schedules relative to now as intended.)</summary>
    public void QueueTimedJobAbsolute(IRunnable runner, string name, long time, bool runOnTickerAnyway, bool noDupes) =>
        QueueTimedJob(runner, name, time - Java.CurrentTimeMillis(), runOnTickerAnyway, noDupes);
}
