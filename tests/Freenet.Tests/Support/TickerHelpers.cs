using Freenet.Compat;
using Freenet.Support;

namespace Freenet.Support.Tests;

/// <summary>A ticker that runs every job immediately on the executor (test helper).</summary>
public class CheatingTicker(IExecutor exec) : ITicker
{
    internal readonly IExecutor underlying = exec;

    public void QueueTimedJob(IRunnable job, long offset) => underlying.Execute(job);

    public void QueueTimedJob(IRunnable job, string name, long offset, bool runOnTickerAnyway, bool noDupes) => underlying.Execute(job);

    public IExecutor GetExecutor() => underlying;

    public void RemoveQueuedJob(IRunnable job) => throw new NotSupportedException();

    public void QueueTimedJobAbsolute(IRunnable job, string name, long time, bool runOnTickerAnyway, bool noDupes) => underlying.Execute(job);
}

/// <summary>A ticker that drops timed jobs, to avoid sleeping in unit tests.</summary>
public class SpeedyTicker : ITicker
{
    public void QueueTimedJob(IRunnable job, long offset) { }

    public void QueueTimedJob(IRunnable job, string name, long offset, bool runOnTickerAnyway, bool noDupes) { }

    public IExecutor GetExecutor() => throw new NotSupportedException();

    public void RemoveQueuedJob(IRunnable job) => throw new NotSupportedException();

    public void QueueTimedJobAbsolute(IRunnable runner, string name, long time, bool runOnTickerAnyway, bool noDupes) => throw new NotSupportedException();
}
