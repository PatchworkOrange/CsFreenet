using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.IO;

namespace Freenet.Support;

/// <summary>A job that needs a block of memory while it runs.</summary>
public abstract class MemoryLimitedJob
{
    protected internal readonly long initialAllocation;

    protected MemoryLimitedJob(long initial)
    {
        initialAllocation = initial;
    }

    public abstract int GetPriority();

    /// <summary>
    /// Runs the job. Return true to release the whole chunk automatically; false if the job
    /// keeps (and later releases) it.
    /// </summary>
    public abstract bool Start(MemoryLimitedChunk chunk);
}

/// <summary>The memory allocated to a running job; released all at once or in parts.</summary>
public sealed class MemoryLimitedChunk
{
    private readonly MemoryLimitedJobRunner memoryLimitedJobRunner;
    private long used;

    internal MemoryLimitedChunk(MemoryLimitedJobRunner memoryLimitedJobRunner, long used)
    {
        this.memoryLimitedJobRunner = memoryLimitedJobRunner;
        if (used < 0) throw new ArgumentException("used < 0");
        this.used = used;
    }

    /// <summary>Releases everything left; ends the job's slot.</summary>
    public long Release()
    {
        long released;
        lock (this)
        {
            if (used == 0) return 0;
            released = used;
            used = 0;
        }
        memoryLimitedJobRunner.Deallocate(released, true);
        return released;
    }

    /// <summary>Releases part of the chunk; the slot ends when nothing is left.</summary>
    public long Release(long amount)
    {
        bool finishedThread;
        lock (this)
        {
            if (amount > used) throw new ArgumentException("Only have " + used + " in use but asked to release " + amount);
            used -= amount;
            finishedThread = used == 0;
        }
        memoryLimitedJobRunner.Deallocate(amount, finishedThread);
        return amount;
    }

    internal MemoryLimitedJobRunner GetRunner() => memoryLimitedJobRunner;
}

/// <summary>
/// Runs jobs by priority, limiting the total memory they hold and the number running at once.
/// </summary>
public class MemoryLimitedJobRunner
{
    public const int THREAD_PRIORITY = NativeThread.LOW_PRIORITY;

    public long capacity;
    private long counter;
    private readonly LinkedList<MemoryLimitedJob>[] jobs;
    private readonly IExecutor executor;
    private int runningThreads;
    private int maxThreads;
    private bool shutdown;

    private static volatile bool logMINOR;

    static MemoryLimitedJobRunner()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(MemoryLimitedJobRunner))));
    }

    public MemoryLimitedJobRunner(long capacity, int maxThreads, IExecutor executor, int priorities)
    {
        this.capacity = capacity;
        counter = 0;
        jobs = new LinkedList<MemoryLimitedJob>[priorities];
        for (int i = 0; i < jobs.Length; i++) jobs[i] = new LinkedList<MemoryLimitedJob>();
        this.executor = executor;
        this.maxThreads = maxThreads;
    }

    public void QueueJob(MemoryLimitedJob job)
    {
        lock (this)
        {
            if (shutdown) return;
            if (job.initialAllocation > capacity) throw new ArgumentException("Job size " + job.initialAllocation + " > capacity " + capacity);
            if (logMINOR) Logger.Minor(this, "Queueing job " + job + " at priority " + job.GetPriority());
            jobs[job.GetPriority()].AddLast(job);
            MaybeStartJobs();
        }
    }

    internal void Deallocate(long size, bool finishedThread)
    {
        lock (this)
        {
            if (size == 0) return; // legal no-op
            if (size < 0) throw new ArgumentException("size < 0");
            System.Diagnostics.Debug.Assert(size <= counter);
            counter -= size;
            if (finishedThread)
            {
                runningThreads--;
                if (shutdown) Monitor.PulseAll(this);
            }
            MaybeStartJobs();
        }
    }

    private void MaybeStartJobs()
    {
        if (shutdown) return;
        while (true)
        {
            MemoryLimitedJob? job = null;
            int prio = 0;
            for (; prio < jobs.Length; prio++)
            {
                job = jobs[prio].First?.Value;
                if (job != null) break;
            }
            if (job == null) return;
            if (job.initialAllocation + counter > capacity || runningThreads >= maxThreads) return;
            jobs[prio].RemoveFirst();
            StartJob(job);
        }
    }

    private void StartJob(MemoryLimitedJob job)
    {
        counter += job.initialAllocation;
        runningThreads++;
        if (logMINOR) Logger.Minor(this, "Starting job " + job);
        executor.Execute(new PrioRunnable(() =>
        {
            var chunk = new MemoryLimitedChunk(this, job.initialAllocation);
            if (job.Start(chunk)) chunk.Release();
        }, THREAD_PRIORITY));
    }

    internal long Used()
    {
        lock (this) return counter;
    }

    public void SetMaxThreads(int val)
    {
        lock (this)
        {
            maxThreads = val;
            MaybeStartJobs();
        }
    }

    public int GetMaxThreads()
    {
        lock (this) return maxThreads;
    }

    public long GetCapacity()
    {
        lock (this) return capacity;
    }

    public void SetCapacity(long val)
    {
        lock (this)
        {
            capacity = val;
            MaybeStartJobs();
        }
    }

    public void Shutdown()
    {
        lock (this) shutdown = true;
    }

    /// <summary>Stops starting jobs and waits for the running ones to finish.</summary>
    public void WaitForShutdown()
    {
        lock (this)
        {
            shutdown = true;
            while (runningThreads > 0) Monitor.Wait(this);
        }
    }

    public int GetRunningThreads()
    {
        lock (this) return runningThreads;
    }
}
