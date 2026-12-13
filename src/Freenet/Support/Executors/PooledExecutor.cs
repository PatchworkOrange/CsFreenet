using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.IO;

namespace Freenet.Support;

/// <summary>
/// Pooled Executor implementation. Create a thread pool for each priority level and reuse idle
/// threads. Converted from freenet.support.PooledExecutor.
/// </summary>
public class PooledExecutor : IExecutor
{
    /// <summary>All threads running or waiting, by priority.</summary>
    private readonly int[] runningThreads = new int[NativeThread.JAVA_PRIORITY_RANGE + 1];

    /// <summary>Threads waiting for a job, by priority.</summary>
    private readonly List<MyThread>[] waitingThreads;

    private volatile int waitingThreadsCount;
    private readonly long[] threadCounter;
    private long jobCount;
    private long jobMisses;
    private static bool logMINOR;
    private ITicker ticker;

    public void SetTicker(ITicker ticker)
    {
        lock (this) this.ticker = ticker;
    }

    public PooledExecutor()
    {
        waitingThreads = new List<MyThread>[runningThreads.Length];
        threadCounter = new long[runningThreads.Length];
        for (int i = 0; i < runningThreads.Length; i++) waitingThreads[i] = [];
        waitingThreadsCount = 0;
    }

    /// <summary>Maximum time a thread will wait for a job.</summary>
    internal static readonly int TIMEOUT = (int)TimeSpan.FromMinutes(1).TotalMilliseconds;

    public void Start() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, this);

    public void Execute(IRunnable job) => Execute(job, "<noname>");

    public void Execute(IRunnable job, string jobName) => Execute(job, jobName, false);

    public void Execute(IRunnable runnable, string jobName, bool fromTicker)
    {
        int prio = NativeThread.NORM_PRIORITY;
        if (runnable is IPrioRunnable pr) prio = pr.GetPriority();
        if (logMINOR) Logger.Minor(this, "Executing " + runnable + " as " + jobName + " at prio " + prio);
        if (prio < NativeThread.MIN_PRIORITY || prio > NativeThread.MAX_PRIORITY)
            throw new ArgumentException("Unreconized priority level : " + prio + '!');

        var job = new Job(runnable, jobName);
        while (true)
        {
            MyThread t = null;
            bool miss = false;
            lock (this)
            {
                jobCount++;
                if (waitingThreads[prio - 1].Count > 0)
                {
                    t = waitingThreads[prio - 1][^1];
                    waitingThreads[prio - 1].RemoveAt(waitingThreads[prio - 1].Count - 1);
                    if (t != null) waitingThreadsCount--;
                    if (logMINOR) Logger.Minor(this, "Reusing thread " + t);
                }
                else
                {
                    // Will create a new thread. If the current thread's priority is lower, it
                    // can't raise it (without root), so ask the ticker (max priority) to do it.
                    if (ticker != null && !fromTicker && NativeThread.UsingNativeCode() && prio > NativeThread.CurrentThreadPriority)
                    {
                        ticker.QueueTimedJob(runnable, jobName, 0, true, false);
                        return;
                    }
                    miss = true;
                }
            }
            if (miss)
            {
                long threadNo = Interlocked.Increment(ref threadCounter[prio - 1]) - 1;
                t = new MyThread(this, "Pooled thread awaiting work @" + threadNo + " for prio " + prio, job, threadNo, prio, !fromTicker);
                t.SetDaemon(true);
                lock (this)
                {
                    runningThreads[prio - 1]++;
                    jobMisses++;
                    if (logMINOR) Logger.Minor(this, "Jobs: " + jobMisses + " misses of " + jobCount + " starting urgently " + jobName);
                }
                t.Start();
                return;
            }

            // Hand the job to the waiting thread.
            lock (t)
            {
                if (!t.alive) continue;
                if (t.nextJob != null) continue;
                t.nextJob = job;
                Monitor.PulseAll(t);
            }
            if (logMINOR)
                lock (this)
                    Logger.Minor(this, "Not starting: Jobs: " + jobMisses + " misses of " + jobCount + " starting urgently " + jobName);
            return;
        }
    }

    public int[] RunningThreads()
    {
        lock (this)
        {
            var result = new int[runningThreads.Length];
            for (int i = 0; i < result.Length; i++) result[i] = runningThreads[i] - waitingThreads[i].Count;
            return result;
        }
    }

    public int[] WaitingThreads()
    {
        lock (this)
        {
            var result = new int[waitingThreads.Length];
            for (int i = 0; i < result.Length; i++) result[i] = waitingThreads[i].Count;
            return result;
        }
    }

    public int GetWaitingThreadsCount() => waitingThreadsCount;

    private sealed class Job
    {
        internal readonly IRunnable runnable;
        internal readonly string name;
        internal readonly int id;

        internal Job(IRunnable runnable, string name)
        {
            this.runnable = runnable;
            this.name = name;
            id = Random.Shared.Next();
        }

        public override string ToString() => name + ":" + runnable;
    }

    private sealed class MyThread : NativeThread
    {
        private readonly PooledExecutor owner;
        private readonly string defaultName;
        internal volatile bool alive = true;
        internal Job nextJob;
        private Job job;
        private readonly long threadNo;
        private bool removed;

        internal MyThread(PooledExecutor owner, string defaultName, Job firstJob, long threadCounter, int prio, bool dontCheckRenice)
            : base(defaultName, prio, dontCheckRenice)
        {
            this.owner = owner;
            this.defaultName = defaultName;
            threadNo = threadCounter;
            nextJob = firstJob;
        }

        public override long GetJobId()
        {
            lock (this)
                return job != null ? job.id : nextJob != null ? nextJob.id : 0;
        }

        public override void RealRun()
        {
            int nativePriority = GetNativePriority();
            try
            {
                InnerRun(nativePriority);
            }
            finally
            {
                if (!removed)
                    lock (owner)
                        owner.runningThreads[nativePriority - 1]--;
            }
        }

        private void InnerRun(int nativePriority)
        {
            long ranJobs = 0;
            while (true)
            {
                lock (this)
                {
                    job = nextJob;
                    nextJob = null;
                }

                if (job == null)
                {
                    lock (owner)
                    {
                        owner.waitingThreads[nativePriority - 1].Add(this);
                        owner.waitingThreadsCount++;
                    }
                    lock (this)
                    {
                        if (nextJob == null)
                        {
                            SetName(defaultName);
                            try { Monitor.Wait(this, TIMEOUT); }
                            catch (ThreadInterruptedException) { }
                        }
                    }
                    lock (owner)
                    {
                        if (owner.waitingThreads[nativePriority - 1].Remove(this)) owner.waitingThreadsCount--;
                        lock (this)
                        {
                            job = nextJob;
                            nextJob = null;
                            // FIXME Fortify thinks this is double-checked locking. Technically this is
                            // true, if we've timed out but there's a job waiting.
                            if (job == null) alive = false;
                        }
                        if (!alive)
                        {
                            owner.runningThreads[nativePriority - 1]--;
                            if (logMINOR) Logger.Minor(this, "Exiting having executed " + ranJobs + " jobs : " + this);
                            removed = true;
                            return;
                        }
                    }
                }

                // Run the job
                try
                {
                    SetName(job.name + "(" + threadNo + ")");
                    job.runnable.Run();
                }
                catch (Exception t)
                {
                    Logger.Error(this, "Caught " + t + " running job " + job, t);
                }
                ranJobs++;
            }
        }
    }
}

/// <summary>Runs jobs one at a time, in order, on a thread borrowed from another executor. Converted from freenet.support.SerialExecutor.</summary>
public class SerialExecutor : IExecutor
{
    private static volatile bool logMINOR;

    static SerialExecutor()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SerialExecutor))));
    }

    private readonly System.Collections.Concurrent.BlockingCollection<IRunnable> jobs;
    private readonly object syncLock = new();
    private readonly int priority;
    private volatile bool threadWaiting;
    private volatile bool threadStarted;
    private string name;
    private IExecutor realExecutor;
    private static readonly int NEWJOB_TIMEOUT = (int)TimeSpan.FromMinutes(5).TotalMilliseconds;
    private Thread runningThread;
    private readonly IRunnable runner;

    public SerialExecutor(int priority) : this(priority, 0) { }

    /// <param name="bound">Maximum queue length (0 = unbounded); Java's offer() drops jobs when full.</param>
    public SerialExecutor(int priority, int bound)
    {
        jobs = bound > 0 ? new(new System.Collections.Concurrent.ConcurrentQueue<IRunnable>(), bound) : new(new System.Collections.Concurrent.ConcurrentQueue<IRunnable>());
        this.priority = priority;
        runner = new PrioRunnable(RunnerRun, priority);
    }

    private void RunnerRun()
    {
        lock (syncLock) runningThread = Thread.CurrentThread;
        try
        {
            while (true)
            {
                lock (syncLock) threadWaiting = true;
                IRunnable job = null;
                try
                {
                    jobs.TryTake(out job, NEWJOB_TIMEOUT);
                }
                catch (ThreadInterruptedException)
                {
                    // Ignore
                }
                lock (syncLock) threadWaiting = false;
                if (job == null)
                {
                    lock (syncLock) threadStarted = false;
                    return;
                }
                try
                {
                    job.Run();
                }
                catch (Exception t)
                {
                    Logger.Error(this, "Caught " + t, t);
                    Logger.Error(this, "While running " + job + " on " + this);
                }
            }
        }
        finally
        {
            lock (syncLock) runningThread = null;
        }
    }

    public void Start(IExecutor realExecutor, string name)
    {
        this.realExecutor = realExecutor;
        this.name = name;
        lock (syncLock)
        {
            if (jobs.Count > 0) ReallyStart();
        }
    }

    private void ReallyStart()
    {
        lock (syncLock) threadStarted = true;
        if (logMINOR) Logger.Minor(this, "Starting thread... " + name + " : " + runner);
        realExecutor.Execute(runner, name);
    }

    public void Execute(IRunnable job) => Execute(job, "<noname>");

    public void Execute(IRunnable job, string jobName)
    {
        if (logMINOR) Logger.Minor(this, "Running " + jobName + " : " + job + " started=" + threadStarted + " waiting=" + threadWaiting);
        jobs.TryAdd(job);
        lock (syncLock)
        {
            if (!threadStarted && realExecutor != null) ReallyStart();
        }
    }

    public void Execute(IRunnable job, string jobName, bool fromTicker) => Execute(job, jobName);

    public int[] RunningThreads()
    {
        var retval = new int[NativeThread.JAVA_PRIORITY_RANGE + 1];
        if (threadStarted && !threadWaiting) retval[priority] = 1;
        return retval;
    }

    public int[] WaitingThreads()
    {
        var retval = new int[NativeThread.JAVA_PRIORITY_RANGE + 1];
        lock (syncLock)
        {
            if (threadStarted && threadWaiting) retval[priority] = 1;
        }
        return retval;
    }

    public int GetWaitingThreadsCount()
    {
        lock (syncLock) return threadStarted && threadWaiting ? 1 : 0;
    }

    /// <summary>True if called from the thread currently running this executor's jobs.</summary>
    public bool OnThread()
    {
        lock (syncLock) return Thread.CurrentThread == runningThread;
    }
}

/// <summary>
/// Runs jobs one at a time on a borrowed thread, highest internal priority (lowest index) first.
/// Converted from freenet.support.PrioritizedSerialExecutor.
/// </summary>
public class PrioritizedSerialExecutor : IExecutor
{
    private static volatile bool logMINOR;

    static PrioritizedSerialExecutor()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PrioritizedSerialExecutor))));
    }

    private readonly LinkedList<IRunnable>[] jobs;
    private readonly int priority;
    private readonly int defaultPriority;
    private bool waiting;
    private readonly bool invertOrder;
    private string name;
    private IExecutor realExecutor;
    private bool running;
    private readonly IExecutorIdleCallback callback;
    private static readonly long DEFAULT_JOB_TIMEOUT = (long)TimeSpan.FromMinutes(5).TotalMilliseconds;
    private readonly long jobTimeout;
    private readonly Runner runner;
    private readonly IDatabaseJobStats statistics;

    private sealed class Runner : IPrioRunnable
    {
        private readonly PrioritizedSerialExecutor owner;
        internal Thread current;

        internal Runner(PrioritizedSerialExecutor owner)
        {
            this.owner = owner;
        }

        public int GetPriority() => owner.priority;

        public void Run()
        {
            var jobs = owner.jobs;
            lock (jobs)
            {
                if (current != null && current.IsAlive)
                {
                    Logger.Error(this, "Already running a thread for " + this + " !!", new Exception("error"));
                    return;
                }
                current = Thread.CurrentThread;
            }
            try
            {
                bool calledIdleCallback = false;
                while (true)
                {
                    IRunnable job;
                    lock (jobs)
                    {
                        job = CheckQueue();
                        if (job == null)
                        {
                            owner.waiting = true;
                            try { Monitor.Wait(jobs, (int)System.Math.Min(int.MaxValue, owner.jobTimeout)); }
                            catch (ThreadInterruptedException) { }
                            owner.waiting = false;
                            job = CheckQueue();
                            if (job == null && (calledIdleCallback || owner.callback == null))
                            {
                                owner.running = false;
                                current = null;
                                return;
                            }
                        }
                    }
                    if (job == null)
                    {
                        try { owner.callback.OnIdle(); }
                        catch (Exception t) { Logger.Error(this, "Idle callback failed: " + t, t); }
                        calledIdleCallback = true;
                        continue;
                    }
                    calledIdleCallback = false;
                    try
                    {
                        if (logMINOR) Logger.Minor(this, "Running job " + job);
                        long start = Java.CurrentTimeMillis();
                        job.Run();
                        long end = Java.CurrentTimeMillis();
                        if (logMINOR) Logger.Minor(this, "Job " + job + " took " + (end - start) + "ms");
                        owner.statistics?.ReportDatabaseJob(job.ToString(), end - start);
                    }
                    catch (Exception t)
                    {
                        Logger.Error(this, "Caught " + t, t);
                        Logger.Error(this, "While running " + job + " on " + this);
                    }
                }
            }
            finally
            {
                lock (jobs)
                {
                    current = null;
                    owner.running = false;
                }
            }
        }

        private IRunnable CheckQueue()
        {
            var jobs = owner.jobs;
            if (!owner.invertOrder)
            {
                for (int i = 0; i < jobs.Length; i++)
                {
                    if (jobs[i].Count > 0)
                    {
                        if (logMINOR) Logger.Minor(this, "Chosen job at priority " + i);
                        var r = jobs[i].First.Value;
                        jobs[i].RemoveFirst();
                        return r;
                    }
                }
            }
            else
            {
                for (int i = jobs.Length - 1; i >= 0; i--)
                {
                    if (jobs[i].Count > 0)
                    {
                        if (logMINOR) Logger.Minor(this, "Chosen job at priority " + i);
                        var r = jobs[i].First.Value;
                        jobs[i].RemoveFirst();
                        return r;
                    }
                }
            }
            return null;
        }
    }

    /// <param name="priority">The thread priority to run at.</param>
    /// <param name="internalPriorityCount">The number of internal priorities (queues).</param>
    /// <param name="defaultPriority">Internal priority for jobs that aren't IPrioRunnable.</param>
    /// <param name="invertOrder">Run the highest index first.</param>
    /// <param name="jobTimeout">How long the thread waits for a new job before exiting.</param>
    /// <param name="callback">Called when the queue becomes empty (once, before the thread exits).</param>
    public PrioritizedSerialExecutor(int priority, int internalPriorityCount, int defaultPriority, bool invertOrder, long jobTimeout,
                                     IExecutorIdleCallback callback, IDatabaseJobStats statistics)
    {
        jobs = new LinkedList<IRunnable>[internalPriorityCount];
        for (int i = 0; i < jobs.Length; i++) jobs[i] = new LinkedList<IRunnable>();
        this.priority = priority;
        this.defaultPriority = defaultPriority;
        this.invertOrder = invertOrder;
        this.jobTimeout = jobTimeout;
        this.callback = callback;
        this.statistics = statistics;
        runner = new Runner(this);
    }

    public PrioritizedSerialExecutor(int priority, int internalPriorityCount, int defaultPriority, bool invertOrder)
        : this(priority, internalPriorityCount, defaultPriority, invertOrder, DEFAULT_JOB_TIMEOUT, null, null) { }

    public void Start(IExecutor realExecutor, string name)
    {
        this.realExecutor = realExecutor;
        this.name = name;
        lock (jobs)
        {
            if (jobs.Any(l => l.Count > 0)) ReallyStart();
        }
    }

    private void ReallyStart()
    {
        lock (jobs)
        {
            if (running)
            {
                Logger.Error(this, "Not reallyStart()ing: ALREADY RUNNING", new Exception("error"));
                return;
            }
            running = true;
            if (logMINOR) Logger.Minor(this, "Starting thread... " + name + " : " + runner, new Exception("debug"));
            realExecutor.Execute(runner, name);
        }
    }

    public void Execute(IRunnable job) => Execute(job, "<noname>");

    public void Execute(IRunnable job, string jobName)
    {
        int prio = defaultPriority;
        if (job is IPrioRunnable pr) prio = pr.GetPriority();
        Execute(job, prio, jobName);
    }

    public void Execute(IRunnable job, int prio, string jobName)
    {
        lock (jobs)
        {
            if (logMINOR) Logger.Minor(this, "Queueing " + jobName + " : " + job + " priority " + prio + ", executor state: running=" + running + " waiting=" + waiting);
            jobs[prio].AddLast(job);
            Monitor.PulseAll(jobs);
            if (!running && realExecutor != null) ReallyStart();
        }
    }

    /// <summary>Queue the job unless the same object is already queued at this priority.</summary>
    public void ExecuteNoDupes(IRunnable job, int prio, string jobName)
    {
        lock (jobs)
        {
            foreach (var j in jobs[prio])
            {
                if (Equals(j, job))
                {
                    if (logMINOR) Logger.Minor(this, "Not queueing job: Job already queued: " + job);
                    return;
                }
            }
            if (logMINOR) Logger.Minor(this, "Queueing " + jobName + " : " + job + " priority " + prio + ", executor state: running=" + running + " waiting=" + waiting);
            jobs[prio].AddLast(job);
            Monitor.PulseAll(jobs);
            if (!running && realExecutor != null) ReallyStart();
        }
    }

    public void Execute(IRunnable job, string jobName, bool fromTicker) => Execute(job, jobName);

    public int[] RunningThreads()
    {
        var retval = new int[NativeThread.JAVA_PRIORITY_RANGE + 1];
        if (running) retval[priority] = 1;
        return retval;
    }

    public int[] WaitingThreads()
    {
        var retval = new int[NativeThread.JAVA_PRIORITY_RANGE + 1];
        lock (jobs)
        {
            if (waiting) retval[priority] = 1;
        }
        return retval;
    }

    public bool OnThread()
    {
        Thread running = Thread.CurrentThread;
        lock (jobs) return runner.current == running;
    }

    public int[] GetQueuedJobsCountByPriority()
    {
        lock (jobs) return jobs.Select(l => l.Count).ToArray();
    }

    public IRunnable[][] GetQueuedJobsByPriority()
    {
        lock (jobs) return jobs.Select(l => l.ToArray()).ToArray();
    }

    public int GetQueueSize(int priority)
    {
        lock (jobs) return jobs[priority].Count;
    }

    public int GetWaitingThreadsCount()
    {
        lock (jobs) return waiting ? 1 : 0;
    }

    public bool AnyQueued()
    {
        lock (jobs) return jobs.Any(l => l.Count > 0);
    }
}

/// <summary>Java's Tanuki wrapper keepalive (extends the startup timeout during slow work). There is no wrapper in .NET, so this does nothing. Converted from freenet.support.WrapperKeepalive.</summary>
public sealed class WrapperKeepalive : IDisposable
{
    public void Start() { }

    public void Dispose() { }
}
