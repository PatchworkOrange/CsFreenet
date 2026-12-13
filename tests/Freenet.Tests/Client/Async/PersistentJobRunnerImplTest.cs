using Freenet.Client.Async;
using Freenet.Support;
using Freenet.Support.IO;
using Freenet.Support.Tests;
using Xunit;

namespace Freenet.Tests.Client.Async;

public class PersistentJobRunnerImplTest
{
    private readonly WaitableExecutor exec = new(new PooledExecutor());
    private readonly ITicker ticker;
    private readonly JobRunner jobRunner;
    private readonly ClientContext context = new();

    public PersistentJobRunnerImplTest()
    {
        ticker = new CheatingTicker(exec);
        jobRunner = new JobRunner(exec, ticker, 1000);
        jobRunner.Start(context);
        jobRunner.OnStarted(false);
        exec.WaitForIdle();
        jobRunner.GrabHasCheckpointed();
    }

    private sealed class WakeableJob : IPersistentJob
    {
        private bool wake, started, finished;

        public bool Run(ClientContext context)
        {
            lock (this)
            {
                started = true;
                Monitor.PulseAll(this);
                while (!wake) Monitor.Wait(this);
                finished = true;
                Monitor.PulseAll(this);
            }
            return false;
        }

        public void WakeUp() { lock (this) { wake = true; Monitor.PulseAll(this); } }
        public bool Finished() { lock (this) return finished; }
        public void WaitForStarted() { lock (this) while (!started) Monitor.Wait(this); }
    }

    private sealed class JobRunner(IExecutor executor, ITicker ticker, long interval) : PersistentJobRunnerImpl(executor, ticker, interval)
    {
        private bool hasCheckpointed;

        public override bool NewSalt() => false;

        protected override void InnerCheckpoint(bool shutdown)
        {
            lock (this) { hasCheckpointed = true; Monitor.PulseAll(this); }
        }

        public bool GrabHasCheckpointed()
        {
            lock (this) { bool ret = hasCheckpointed; hasCheckpointed = false; return ret; }
        }

        public new void OnLoading() => base.OnLoading();
        public new void OnStarted(bool noWrite) => base.OnStarted(noWrite);
    }

    [Fact]
    public void TestWaitForCheckpoint()
    {
        jobRunner.OnLoading();
        var w = new WakeableJob();
        jobRunner.Queue(w, NativeThread.NORM_PRIORITY);
        w.WaitForStarted();
        bool started = false, finished = false, checkpointed = false;
        var sync = new object();
        var t = new Thread(() =>
        {
            lock (sync) { started = true; Monitor.PulseAll(sync); }
            jobRunner.WaitAndCheckpoint();
            checkpointed = jobRunner.GrabHasCheckpointed();
            lock (sync) { finished = true; Monitor.PulseAll(sync); }
        });
        t.Start();
        lock (sync) while (!started) Monitor.Wait(sync);
        w.WakeUp();
        lock (sync) while (!finished) Monitor.Wait(sync);
        Assert.True(checkpointed);
        Assert.True(w.Finished());
    }

    [Fact]
    public void TestDisabledCheckpointing()
    {
        jobRunner.SetCheckpointASAP();
        exec.WaitForIdle();
        Assert.False(jobRunner.MustCheckpoint()); // Has checkpointed, now false.
        jobRunner.DisableWrite();
        Assert.False(jobRunner.MustCheckpoint());
        jobRunner.SetCheckpointASAP();
        Assert.False(jobRunner.MustCheckpoint());
        // Run a job which will request a checkpoint.
        jobRunner.Queue(new PersistentJob(_ => true), NativeThread.NORM_PRIORITY);
        exec.WaitForIdle();
        Assert.False(jobRunner.MustCheckpoint());
    }
}
