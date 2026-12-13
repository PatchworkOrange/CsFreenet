using Freenet.Client.Async;
using Freenet.Node;
using Freenet.Support.IO;

namespace Freenet.Support;

/// <summary>
/// A PersistentJobRunner that isn't persistent. Convenient for transient requests, code doesn't
/// need messy if(persistent) everywhere.
/// </summary>
public class DummyJobRunner : IPersistentJobRunner
{
    private static volatile bool logMINOR;

    static DummyJobRunner()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(DummyJobRunner))));
    }

    internal readonly IExecutor executor;
    internal readonly ClientContext? context;

    public DummyJobRunner(IExecutor executor, ClientContext? context)
    {
        this.executor = executor;
        this.context = context;
    }

    public void Queue(IPersistentJob job, int priority)
    {
        if (logMINOR) Logger.Minor(this, "Running job off thread: " + job);
        executor.Execute(new PrioRunnable(() =>
        {
            if (logMINOR) Logger.Minor(this, "Starting job " + job);
            job.Run(context!);
        }, priority));
    }

    public void QueueNormalOrDrop(IPersistentJob job) => Queue(job, NativeThread.NORM_PRIORITY);

    public void SetCheckpointASAP()
    {
        // Ignore.
    }

    public bool HasLoaded() => true;

    public void QueueInternal(IPersistentJob job, int threadPriority) => Queue(job, threadPriority);

    public void QueueInternal(IPersistentJob job) => QueueInternal(job, NativeThread.NORM_PRIORITY);

    public ICheckpointLock Lock() => NoopLock.Instance;

    private sealed class NoopLock : ICheckpointLock
    {
        public static readonly NoopLock Instance = new();

        public void Unlock(bool forceWrite, int threadPriority)
        {
            // Do nothing.
        }
    }

    public bool NewSalt() => false;

    public bool ShuttingDown() => false;
}
