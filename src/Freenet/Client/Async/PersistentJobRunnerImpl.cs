using Freenet.Compat;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Client.Async;

/// <summary>
/// Runs persistent jobs and periodically suspends them all to write a checkpoint
/// (port of freenet.client.async.PersistentJobRunnerImpl).
/// </summary>
public abstract class PersistentJobRunnerImpl : IPersistentJobRunner
{
    internal readonly IExecutor executor;
    internal readonly ITicker ticker;
    /// <summary>The number of jobs actually running.</summary>
    private int runningJobs;
    /// <summary>If true, we must suspend and write to disk.</summary>
    private bool mustCheckpoint;
    /// <summary>Jobs queued to run after the write finishes.</summary>
    private readonly List<QueuedJob> queuedJobs = [];
    private ClientContext? context;
    private long lastCheckpointed;
    internal const int WRITE_AT_PRIORITY = NativeThread.HIGH_PRIORITY - 1;
    internal readonly long checkpointInterval;
    /// <summary>Not to be used by child classes.</summary>
    private readonly object sync = new();
    protected readonly object serializeCheckpoints = new();
    private bool willCheck;
    /// <summary>Have we started loading? If so, we should accept jobs.</summary>
    private bool loading;
    /// <summary>Is checkpointing enabled at the moment?</summary>
    private bool enableCheckpointing;
    /// <summary>Have we loaded from disk at least once, regardless of enableCheckpointing?</summary>
    private bool loaded;
    /// <summary>True if checkpoint is in progress.</summary>
    private bool writing;
    /// <summary>True if we should reject all new jobs.</summary>
    private bool killed;

    protected PersistentJobRunnerImpl(IExecutor executor, ITicker ticker, long interval)
    {
        this.executor = executor;
        this.ticker = ticker;
        lastCheckpointed = Java.CurrentTimeMillis();
        checkpointInterval = interval;
    }

    public void Start(ClientContext context)
    {
        lock (sync) this.context = context;
    }

    public void Queue(IPersistentJob job, int threadPriority)
    {
        lock (sync)
        {
            if (!loading) throw new PersistenceDisabledException();
            if (killed) throw new PersistenceDisabledException();
            if (context == null) throw new InvalidOperationException();
            if (mustCheckpoint && enableCheckpointing) queuedJobs.Add(new QueuedJob(job, threadPriority));
            else
            {
                executor.Execute(new JobRunnable(this, job, threadPriority, context));
                runningJobs++;
            }
        }
    }

    public void QueueInternal(IPersistentJob job, int threadPriority)
    {
        lock (sync)
        {
            if (!loading) throw new PersistenceDisabledException();
            if (killed) throw new PersistenceDisabledException();
            if (context == null) throw new InvalidOperationException();
            if (writing)
            {
                Logger.Error(this, "Internal job must not be queued during writing! They should have finished before we start writing and cannot be started \"externally\"!", new Exception("error"));
                queuedJobs.Add(new QueuedJob(job, threadPriority));
            }
            else
            {
                if (mustCheckpoint && Logger.ShouldLog(LogLevel.MINOR, this)) Logger.Minor(this, "Delaying checkpoint...");
                runningJobs++;
                executor.Execute(new JobRunnable(this, job, threadPriority, context));
            }
        }
    }

    public void QueueInternal(IPersistentJob job)
    {
        try
        {
            QueueInternal(job, NativeThread.NORM_PRIORITY);
        }
        catch (PersistenceDisabledException e)
        {
            Logger.Error(this, "Dropping internal job because persistence has been turned off!: " + e, e);
        }
    }

    public void QueueNormalOrDrop(IPersistentJob job)
    {
        try
        {
            Queue(job, NativeThread.NORM_PRIORITY);
        }
        catch (PersistenceDisabledException)
        {
        }
    }

    private sealed class JobRunnable(PersistentJobRunnerImpl outer, IPersistentJob job, int threadPriority, ClientContext context) : IPrioRunnable
    {
        public void Run()
        {
            bool ret = false;
            try
            {
                ret = job.Run(context);
            }
            catch (Exception t)
            {
                Logger.Error(this, "Caught " + t + " running job " + job, t);
            }
            finally
            {
                outer.HandleCompletion(ret, threadPriority);
            }
        }

        public int GetPriority() => threadPriority;

        public override string ToString() => "JobRunnable for " + job;
    }

    public void HandleCompletion(bool ret, int threadPriority)
    {
        lock (sync)
        {
            runningJobs--;
            // Even if not going to checkpoint indirectly, somebody might be waiting, need to notify.
            if (runningJobs == 0) Monitor.PulseAll(sync);
            if (!enableCheckpointing) return;
            if (ret) mustCheckpoint = true;
            if (!mustCheckpoint && Java.CurrentTimeMillis() - lastCheckpointed > checkpointInterval) mustCheckpoint = true;
            if (!mustCheckpoint)
            {
                DelayedCheckpoint();
                return;
            }
            if (runningJobs != 0) return;
            if (!killed)
            {
                writing = true;
                if (threadPriority < WRITE_AT_PRIORITY)
                {
                    CheckpointOffThread();
                    return;
                }
            }
        }
        Checkpoint(false);
    }

    private sealed record QueuedJob(IPersistentJob Job, int ThreadPriority);

    private void Checkpoint(bool shutdown)
    {
        lock (sync)
        {
            if (!enableCheckpointing)
            {
                writing = false;
                Monitor.PulseAll(sync);
                return;
            }
        }
        lock (serializeCheckpoints)
        {
            try
            {
                InnerCheckpoint(shutdown);
            }
            catch (Exception t)
            {
                Logger.Error(this, "Unable to save: " + t, t);
            }
        }
        lock (sync)
        {
            mustCheckpoint = false;
            writing = false;
            foreach (QueuedJob job in queuedJobs.ToArray())
            {
                runningJobs++;
                executor.Execute(new JobRunnable(this, job.Job, job.ThreadPriority, context!));
            }
            UpdateLastCheckpointed();
            queuedJobs.Clear();
            Monitor.PulseAll(sync);
        }
    }

    public void DelayedCheckpoint()
    {
        lock (sync)
        {
            if (killed || !enableCheckpointing) return;
            if (willCheck) return;
            ticker.QueueTimedJob(new PrioRunnable(() =>
            {
                lock (sync)
                {
                    willCheck = false;
                    if (!(mustCheckpoint || Java.CurrentTimeMillis() - lastCheckpointed > checkpointInterval)) return;
                    if (killed || !enableCheckpointing) return;
                    if (runningJobs != 0) return;
                    writing = true;
                }
                Checkpoint(false);
            }, WRITE_AT_PRIORITY), checkpointInterval);
            willCheck = true;
        }
    }

    public void CheckpointOffThread()
    {
        executor.Execute(new PrioRunnable(() =>
        {
            lock (sync)
            {
                if (killed || !enableCheckpointing)
                {
                    writing = false;
                    Monitor.PulseAll(sync);
                    return;
                }
            }
            Checkpoint(false);
        }, WRITE_AT_PRIORITY));
    }

    public void SetCheckpointASAP()
    {
        lock (sync)
        {
            if (!enableCheckpointing) return;
            mustCheckpoint = true;
            if (runningJobs != 0) return;
        }
        CheckpointOffThread();
    }

    protected void UpdateLastCheckpointed() => lastCheckpointed = Java.CurrentTimeMillis();

    protected abstract void InnerCheckpoint(bool shutdown);

    public abstract bool NewSalt();

    protected internal void OnLoading()
    {
        lock (sync) loading = true;
    }

    protected internal void OnStarted(bool noWrite)
    {
        lock (sync)
        {
            loading = true;
            if (!noWrite) enableCheckpointing = true;
            loaded = true;
            UpdateLastCheckpointed();
            writing = true;
        }
        CheckpointOffThread();
    }

    public void Shutdown()
    {
        lock (sync) killed = true;
    }

    public bool ShuttingDown()
    {
        lock (sync) return killed;
    }

    /// <summary>Typically called after Shutdown() to wait for current jobs to complete. Does not check killed for this reason.</summary>
    public void WaitForIdleAndCheckpoint()
    {
        lock (sync)
        {
            while (runningJobs > 0 || writing)
            {
                if (!enableCheckpointing) return;
                Console.WriteLine("Waiting to shutdown: " + runningJobs + " running" + (writing ? " (writing)" : ""));
                Monitor.Wait(sync);
            }
        }
        Checkpoint(true);
    }

    /// <summary>Wait until a checkpoint has been completed, or if the job runner becomes idle, do it here.</summary>
    /// <exception cref="PersistenceDisabledException"/>
    public void WaitAndCheckpoint()
    {
        lock (sync)
        {
            if (!enableCheckpointing) return;
            // Set flag to ensure further jobs are queued, we want to write soon!
            mustCheckpoint = true;
            while (runningJobs > 0)
            {
                if (!enableCheckpointing) return;
                if (killed) throw new PersistenceDisabledException();
                Logger.Error(this, "Waiting for " + runningJobs + " to finish before checkpoint");
                Monitor.Wait(sync);
            }
            if (writing)
            {
                while (writing)
                {
                    if (!enableCheckpointing) return;
                    if (killed) throw new PersistenceDisabledException();
                    Monitor.Wait(sync);
                }
                return;
            }
            writing = true;
        }
        Checkpoint(true);
    }

    /// <summary>Set the killed flag and wait until we are not writing.</summary>
    protected void KillAndWaitForNotWriting()
    {
        lock (sync)
        {
            killed = true;
            while (writing) Monitor.Wait(sync);
        }
    }

    public void WaitForNotWriting()
    {
        lock (sync)
        {
            while (writing) Monitor.Wait(sync);
        }
    }

    public void KillAndWaitForNotRunning()
    {
        lock (sync)
        {
            killed = true;
            while (runningJobs > 0 || writing) Monitor.Wait(sync);
        }
    }

    public bool IsKilledOrNotLoaded()
    {
        lock (sync) return killed || !loaded;
    }

    public bool HasLoaded()
    {
        lock (sync) return loaded;
    }

    protected ClientContext? GetClientContext() => context;

    public ICheckpointLock Lock()
    {
        lock (sync)
        {
            if (killed) throw new PersistenceDisabledException();
            while (writing || (mustCheckpoint && enableCheckpointing))
            {
                Monitor.Wait(sync);
                if (killed) throw new PersistenceDisabledException();
            }
            runningJobs++;
        }
        return new CheckpointLockImpl(this);
    }

    private sealed class CheckpointLockImpl(PersistentJobRunnerImpl outer) : ICheckpointLock
    {
        public void Unlock(bool forceWrite, int threadPriority) => outer.HandleCompletion(forceWrite, threadPriority);
    }

    public void DisableWrite()
    {
        lock (sync)
        {
            enableCheckpointing = false;
            mustCheckpoint = false;
            Monitor.PulseAll(sync);
        }
    }

    internal bool MustCheckpoint()
    {
        lock (sync) return mustCheckpoint;
    }
}
