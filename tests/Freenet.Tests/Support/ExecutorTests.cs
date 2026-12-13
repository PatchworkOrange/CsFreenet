using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

/// <summary>Converted from freenet.support.SizeUtilTest.</summary>
public class SizeUtilTest
{
    private readonly string[][] valAndExpected =
    [
        ["1", "B"],
        ["1024", "KiB"],
        ["1048576", "MiB"],
        ["1073741824", "GiB"],
        ["1099511627776", "TiB"],
    ];

    [Fact]
    public void TestFormatSizeLong()
    {
        long methodLong = long.Parse(valAndExpected[0][0]);
        assertEquals(SizeUtil.FormatSize(methodLong), "1 " + valAndExpected[0][1]);
        for (int i = 1; i < valAndExpected.Length; i++)
        {
            methodLong = long.Parse(valAndExpected[i][0]);
            assertEquals(SizeUtil.FormatSize(methodLong), "1.0 " + valAndExpected[i][1]);
        }
    }

    [Fact]
    public void TestFormatSizeLong_WithIntermediateValues()
    {
        string[] actualValue = ["1.0", "1.25", "1.5", "1.75"];
        for (int i = 1; i < valAndExpected.Length; i++)
        {
            long methodLong = long.Parse(valAndExpected[i][0]);
            for (int j = 0; j < 4; j++)
                assertEquals(SizeUtil.FormatSize(methodLong + methodLong * j / 4), actualValue[j] + " " + valAndExpected[i][1]);
        }
    }
}

/// <summary>Converted from freenet.support.SerialExecutorTest.</summary>
public class SerialExecutorTest
{
    [Fact]
    public void TestBlocking()
    {
        var exec = new SerialExecutor(NativeThread.NORM_PRIORITY);
        exec.Start(new PooledExecutor(), "test");
        var flag = new object();
        bool value = false;
        exec.Execute(new PrioRunnable(() =>
        {
            lock (flag)
            {
                value = true;
                Monitor.PulseAll(flag);
            }
        }, NativeThread.NORM_PRIORITY));
        lock (flag)
        {
            while (!value) assertTrue("timed out", Monitor.Wait(flag, 10000));
        }
    }
}

/// <summary>java.util.concurrent.SynchronousQueue (put blocks until a consumer takes the item).</summary>
internal sealed class SynchronousQueue<T>
{
    private readonly SemaphoreSlim taken = new(0);
    private readonly SemaphoreSlim offered = new(0);
    private readonly object putLock = new();
    private T item;

    public void Put(T value)
    {
        lock (putLock)
        {
            item = value;
            offered.Release();
            taken.Wait();
        }
    }

    public bool Poll(int timeoutMillis, out T value)
    {
        if (!offered.Wait(timeoutMillis))
        {
            value = default;
            return false;
        }
        value = item;
        taken.Release();
        return true;
    }
}

/// <summary>Converted from freenet.support.PrioritizedSerialExecutorTest.</summary>
public class PrioritizedSerialExecutorTest
{
    private readonly IExecutor realExec = new PooledExecutor();
    private readonly PrioritizedSerialExecutor exec = new(NativeThread.MAX_PRIORITY, 10, 5, true);
    private readonly SynchronousQueue<string> completingJob = new();
    private readonly List<string> completedJobs = [];
    private volatile bool notOnThread;

    private sealed class J : IPrioRunnable
    {
        private readonly PrioritizedSerialExecutorTest t;
        private readonly int prio;
        private readonly string name;

        internal J(PrioritizedSerialExecutorTest t, string name, int prio)
        {
            this.t = t;
            this.name = name;
            this.prio = prio;
        }

        public int GetPriority() => prio;

        public void Run()
        {
            lock (this) Monitor.PulseAll(this);
            if (!t.exec.OnThread()) t.notOnThread = true;
            t.completingJob.Put(name);
        }

        public override string ToString() => name;
    }

    private void Q(string j, int i, bool waitForStart)
    {
        var job = new J(this, j, i);
        lock (job)
        {
            exec.Execute(job, j);
            if (waitForStart) Monitor.Wait(job, 5000);
        }
    }

    private void WaitFor(int count)
    {
        for (int completed = 0; completed < count; completed++)
        {
            if (!completingJob.Poll(5000, out string s)) fail("Hang?");
            completedJobs.Add(s);
        }
    }

    [Fact]
    public void TestRun()
    {
        assertTrue(completedJobs.Count == 0);
        Q("J1", 0, false);
        Q("J2", 0, false);
        Q("J3", 0, false);
        Q("J4", 0, false);
        Thread.Yield();
        Thread.Sleep(10);
        assertTrue(completedJobs.Count == 0); // not started yet!
        exec.Start(realExec, "testRun"); // start !
        WaitFor(4);
        assertTrue(completedJobs.Contains("J1"));
        assertTrue(completedJobs.Contains("J2"));
        assertTrue(completedJobs.Contains("J3"));
        assertTrue(completedJobs.Contains("J4"));
        assertFalse(exec.OnThread());
        assertFalse(notOnThread);
    }

    [Fact]
    public void TestRunPrio()
    {
        assertTrue(completedJobs.Count == 0);
        Q("JM", 9, false);
        Q("J8", 8, false);
        assertTrue(completedJobs.Count == 0); // not started yet!
        assertEquals(0, exec.GetWaitingThreadsCount());
        exec.Start(realExec, "testRunPrio"); // start !
        WaitFor(1); // JM
        Q("J2", 2, false);
        Q("JN", 4, false);
        Q("JO", 2, false);
        Q("JP", 3, false);
        assertEquals(0, exec.GetQueueSize(9));
        assertEquals(1, exec.GetQueueSize(3));
        assertEquals(2, exec.GetQueueSize(2));
        WaitFor(2); // J8,JN
        assertEquals(0, exec.GetQueueSize(9));
        assertEquals(0, exec.GetQueueSize(4));
        assertEquals(2, exec.GetQueueSize(2));
        Thread.Yield();
        Thread.Sleep(10);
        Q("JQ", 4, false);
        Q("JR", 0, false);
        assertEquals(1, exec.GetQueueSize(4));
        assertEquals(2, exec.GetQueueSize(2));
        assertEquals(0, exec.GetQueueSize(1));
        assertEquals(1, exec.GetQueueSize(0));
        int[] r = exec.GetQueuedJobsCountByPriority();
        assertTrue(r.SequenceEqual(new[] { 1, 0, 2, 0, 1, 0, 0, 0, 0, 0 }) || r.SequenceEqual(new[] { 1, 0, 2, 1, 1, 0, 0, 0, 0, 0 }));
        WaitFor(5); // JP, JQ, J2, JO, JR
        int i = 0;
        foreach (string s in new[] { "JM", "J8", "JN", "JP", "JQ", "J2", "JO", "JR" }) assertEquals(s, s, completedJobs[i++]);
    }
}

/// <summary>Counts outstanding jobs so a test can wait for them. Converted from freenet.support.WaitableExecutor.</summary>
public class WaitableExecutor : IExecutor
{
    private readonly IExecutor underlying;
    private int count;

    public WaitableExecutor(IExecutor exec)
    {
        underlying = exec;
    }

    private sealed class Wrapper : IRunnable
    {
        private readonly WaitableExecutor owner;
        private readonly IRunnable job;

        internal Wrapper(WaitableExecutor owner, IRunnable job)
        {
            this.owner = owner;
            this.job = job;
        }

        public void Run()
        {
            try
            {
                job.Run();
            }
            finally
            {
                lock (owner)
                {
                    owner.count--;
                    if (owner.count == 0) Monitor.PulseAll(owner);
                }
            }
        }
    }

    public void Execute(IRunnable job)
    {
        lock (this) count++;
        underlying.Execute(new Wrapper(this, job));
    }

    public void Execute(IRunnable job, string jobName)
    {
        lock (this) count++;
        underlying.Execute(new Wrapper(this, job), jobName);
    }

    public void Execute(IRunnable job, string jobName, bool fromTicker)
    {
        lock (this) count++;
        underlying.Execute(new Wrapper(this, job), jobName, fromTicker);
    }

    public int[] WaitingThreads() => underlying.WaitingThreads();
    public int[] RunningThreads() => underlying.RunningThreads();
    public int GetWaitingThreadsCount() => underlying.GetWaitingThreadsCount();

    public void WaitForIdle()
    {
        lock (this)
            while (count > 0) Monitor.Wait(this);
    }

    public bool IsIdle()
    {
        lock (this) return count == 0;
    }
}

/// <summary>Converted from freenet.support.PrioritizedTickerTest.</summary>
public class PrioritizedTickerTest
{
    private readonly WaitableExecutor realExec;
    private readonly MyTicker ticker;
    private int runCount;
    private readonly IRunnable simpleRunnable;
    private readonly IRunnable simpleRunnable2;

    private sealed class MyTicker : PrioritizedTicker
    {
        private bool sleeping;
        private readonly object sleepSync = new();

        public MyTicker(IExecutor executor, int portNumber) : base(executor, portNumber) { }

        protected override void Sleep(long sleepTime)
        {
            if (sleepTime == MAX_SLEEP_TIME)
                lock (sleepSync)
                {
                    sleeping = true;
                    Monitor.PulseAll(sleepSync);
                }
            base.Sleep(sleepTime);
            if (sleepTime == MAX_SLEEP_TIME)
                lock (sleepSync) sleeping = false;
        }

        public void WaitForSleeping()
        {
            lock (sleepSync)
                while (!sleeping) Monitor.Wait(sleepSync);
        }

        public void WaitForIdle()
        {
            while (QueuedJobsUniqueTimes() > 0) WaitForSleeping();
            WaitForSleeping();
        }

        public int Jobs() => QueuedJobs();

        public int Unique() => QueuedJobsUniqueTimes();
    }

    public PrioritizedTickerTest()
    {
        realExec = new WaitableExecutor(new PooledExecutor());
        ticker = new MyTicker(realExec, 0);
        ticker.Start();
        simpleRunnable = new Runnable(() => { lock (this) runCount++; });
        simpleRunnable2 = new Runnable(() => { lock (this) runCount += 10; });
    }

    private enum BlockTickerJobState
    {
        WAITING,
        BLOCKING,
        FINISHED,
    }

    private sealed class BlockTickerJob : IFastRunnable
    {
        private BlockTickerJobState state = BlockTickerJobState.WAITING;
        private bool proceed;

        public void Run()
        {
            lock (this)
            {
                state = BlockTickerJobState.BLOCKING;
                Monitor.PulseAll(this);
                while (!proceed) Monitor.Wait(this);
                state = BlockTickerJobState.FINISHED;
                Monitor.PulseAll(this);
            }
        }

        public void WaitForBlocking()
        {
            lock (this)
                while (state != BlockTickerJobState.BLOCKING) Monitor.Wait(this);
        }

        public void WaitForFinished()
        {
            lock (this)
                while (state != BlockTickerJobState.FINISHED) Monitor.Wait(this);
        }

        public void UnblockAndWait()
        {
            lock (this)
            {
                WaitForBlocking();
                proceed = true;
                Monitor.PulseAll(this);
                WaitForFinished();
            }
        }
    }

    private int RunCount
    {
        get { lock (this) return runCount; }
    }

    [Fact]
    public void TestSimple()
    {
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        ticker.QueueTimedJob(simpleRunnable, 0);
        ticker.WaitForIdle();
        realExec.WaitForIdle();
        assertEquals(RunCount, 1);
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        var blocker = new BlockTickerJob();
        ticker.QueueTimedJob(blocker, "Block the ticker", 0, true, false);
        blocker.WaitForBlocking();
        ticker.QueueTimedJob(simpleRunnable, "test", 0, true, false);
        assertTrue(ticker.Jobs() == 1);
        blocker.UnblockAndWait();
        ticker.WaitForIdle();
        realExec.WaitForIdle();
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        assertEquals(RunCount, 2);
    }

    [Fact]
    public void TestRemove()
    {
        assertTrue(ticker.Jobs() == 0);
        var blocker = new BlockTickerJob();
        ticker.QueueTimedJob(blocker, "Block the ticker", 0, true, false);
        blocker.WaitForBlocking();
        ticker.QueueTimedJob(simpleRunnable, "test", 0, true, false);
        assertTrue(ticker.Jobs() == 1);
        assertTrue(ticker.Unique() == 1);
        ticker.RemoveQueuedJob(simpleRunnable);
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        assertTrue(RunCount == 0);
        blocker.UnblockAndWait();
    }

    [Fact]
    public void TestRemoveTwoInSameMillisecond()
    {
        var blocker = new BlockTickerJob();
        ticker.QueueTimedJob(blocker, "Block the ticker", 0, true, false);
        blocker.WaitForBlocking();
        long tRunAt = Java.CurrentTimeMillis();
        ticker.QueueTimedJobAbsolute(simpleRunnable, "test1", tRunAt, true, false);
        ticker.QueueTimedJobAbsolute(simpleRunnable2, "test2", tRunAt, true, false);
        assertTrue(ticker.Jobs() == 2);
        assertTrue(ticker.Unique() == 1);
        ticker.RemoveQueuedJob(simpleRunnable);
        assertTrue(ticker.Jobs() == 1);
        assertTrue(ticker.Unique() == 1);
        ticker.RemoveQueuedJob(simpleRunnable);
        assertTrue(ticker.Jobs() == 1);
        assertTrue(ticker.Unique() == 1);
        ticker.RemoveQueuedJob(simpleRunnable2);
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        ticker.RemoveQueuedJob(simpleRunnable2);
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        blocker.UnblockAndWait();
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        assertTrue(RunCount == 0);
    }

    [Fact]
    public void TestDeduping()
    {
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        var blocker = new BlockTickerJob();
        ticker.QueueTimedJob(blocker, "Block the ticker", 0, true, false);
        blocker.WaitForBlocking();
        long runAt = Java.CurrentTimeMillis();
        ticker.QueueTimedJobAbsolute(simpleRunnable, "De-dupe test", runAt, true, true);
        assertTrue(ticker.Jobs() == 1);
        assertTrue(ticker.Unique() == 1);
        ticker.QueueTimedJobAbsolute(simpleRunnable, "De-dupe test", runAt + 1, true, true);
        assertTrue(ticker.Jobs() == 1);
        assertTrue(ticker.Unique() == 1);
        blocker.UnblockAndWait();
        ticker.WaitForIdle();
        realExec.WaitForIdle();
        assertEquals(RunCount, 1);
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        // Now backwards
        blocker = new BlockTickerJob();
        ticker.QueueTimedJob(blocker, "Block the ticker", 0, true, false);
        blocker.WaitForBlocking();
        runAt = Java.CurrentTimeMillis();
        ticker.QueueTimedJobAbsolute(simpleRunnable, "De-dupe test", runAt + 1, false, true);
        assertTrue(ticker.Jobs() == 1);
        assertTrue(ticker.Unique() == 1);
        ticker.QueueTimedJobAbsolute(simpleRunnable, "De-dupe test", runAt, false, true);
        assertTrue(ticker.Jobs() == 1);
        assertTrue(ticker.Unique() == 1);
        blocker.UnblockAndWait();
        ticker.WaitForIdle();
        realExec.WaitForIdle();
        assertTrue(ticker.Jobs() == 0);
        assertTrue(ticker.Unique() == 0);
        assertEquals(RunCount, 2);
    }
}

/// <summary>TrivialTicker runs, removes and dedupes jobs (no Java test existed; its queueTimedJobAbsolute overflowed the stack).</summary>
public class TrivialTickerTest
{
    [Fact]
    public void TestRunRemoveAbsolute()
    {
        var exec = new WaitableExecutor(new PooledExecutor());
        var t = new TrivialTicker(exec);
        int n = 0;
        var done = new ManualResetEventSlim();
        var job = new Runnable(() => { Interlocked.Increment(ref n); done.Set(); });
        t.QueueTimedJobAbsolute(job, "abs", Java.CurrentTimeMillis() + 20, false, false);
        assertTrue(done.Wait(5000));
        exec.WaitForIdle();
        assertEquals(1, n);
        var never = new Runnable(() => Interlocked.Add(ref n, 100));
        t.QueueTimedJob(never, "x", 200, false, false);
        t.QueueTimedJob(never, "x", 200, false, true); // dupe, ignored
        t.RemoveQueuedJob(never);
        Thread.Sleep(400);
        assertEquals(1, n);
        t.Shutdown();
    }
}
