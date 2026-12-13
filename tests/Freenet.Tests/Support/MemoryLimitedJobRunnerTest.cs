using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class MemoryLimitedJobRunnerTest
{
    private readonly IExecutor executor = new PooledExecutor();

    /// <summary>A job that waits to be allowed to start and finish; it finishes on its own thread if async.</summary>
    private sealed class TestJob : MemoryLimitedJob
    {
        private readonly MemoryLimitedJobRunnerTest test;
        private readonly bool async;
        private bool canStart;
        private bool isStarted;
        private bool canFinish;
        private bool isFinished;
        private readonly object completionSemaphore;
        private readonly object gate = new();

        internal TestJob(MemoryLimitedJobRunnerTest test, long size, bool canStart, object semaphore, bool async) : base(size)
        {
            this.test = test;
            this.canStart = canStart;
            completionSemaphore = semaphore;
            this.async = async;
        }

        public override int GetPriority() => NativeThread.NORM_PRIORITY;

        public override bool Start(MemoryLimitedChunk chunk)
        {
            MemoryLimitedJobRunner runner = chunk.GetRunner();
            CheckRunner(runner);
            Wait(() => canStart);
            CheckRunner(runner);
            lock (completionSemaphore)
            {
                isStarted = true;
                Monitor.PulseAll(completionSemaphore);
            }
            if (!async)
            {
                Finish(runner);
                return true;
            }
            new Thread(() =>
            {
                Finish(runner);
                assertEquals(initialAllocation, chunk.Release());
                assertEquals(0L, chunk.Release());
                CheckRunner(runner);
            }).Start();
            return false;
        }

        private void Finish(MemoryLimitedJobRunner runner)
        {
            CheckRunner(runner);
            Wait(() => canFinish);
            CheckRunner(runner);
            lock (completionSemaphore)
            {
                isFinished = true;
                Monitor.PulseAll(completionSemaphore);
            }
            CheckRunner(runner);
        }

        private void Wait(Func<bool> cond)
        {
            lock (gate)
                while (!cond()) Monitor.Wait(gate);
        }

        public bool IsFinished()
        {
            lock (completionSemaphore) return isFinished;
        }

        public bool IsStarted()
        {
            lock (completionSemaphore) return isStarted;
        }

        public void SetCanStart()
        {
            lock (gate)
            {
                if (canStart) throw new InvalidOperationException();
                canStart = true;
                Monitor.PulseAll(gate);
            }
        }

        public void SetCanFinish()
        {
            lock (gate)
            {
                if (canFinish) throw new InvalidOperationException();
                canFinish = true;
                Monitor.PulseAll(gate);
            }
        }
    }

    [Fact]
    public void TestQueueingSmallDelayed()
    {
        Inner(1, 10, 20, false, false);
        Inner(1, 512, 1024, false, false);
    }

    [Fact]
    public void TestQueueingManySmallDelayed()
    {
        Inner(1, 10, 10, false, false);
        Inner(1, 20, 10, false, false);
        Inner(1, 512, 512, false, false);
        Inner(1, 1024, 512, false, false);
        Inner(1, 20, 1, false, false);
    }

    // The Java async tests accidentally use the synchronous job; these use a real async one.
    [Fact]
    public void TestAsyncQueueingSmallDelayed()
    {
        Inner(1, 10, 20, false, true);
        Inner(1, 512, 1024, false, true);
    }

    [Fact]
    public void TestAsyncQueueingManySmallDelayed()
    {
        Inner(1, 10, 10, false, true);
        Inner(1, 20, 10, false, true);
        Inner(1, 512, 512, false, true);
        Inner(1, 1024, 512, false, true);
        Inner(1, 20, 1, false, true);
    }

    private void Inner(int JOB_SIZE, int JOB_COUNT, int JOB_LIMIT, bool startLive, bool async)
    {
        var jobs = new TestJob[JOB_COUNT];
        object completion = new();
        for (int i = 0; i < jobs.Length; i++) jobs[i] = new TestJob(this, JOB_SIZE, startLive, completion, async);
        // If it all fits, run all the jobs at once; otherwise use a small thread limit.
        int maxThreads = JOB_COUNT <= JOB_LIMIT ? JOB_COUNT : 10;
        var runner = new MemoryLimitedJobRunner(JOB_LIMIT, maxThreads, executor, NativeThread.JAVA_PRIORITY_RANGE);
        foreach (var job in jobs) runner.QueueJob(job);
        Thread.Sleep(100);
        assertTrue(jobs.All(j => !j.IsFinished()));
        if (!startLive)
            foreach (var job in jobs) job.SetCanStart();
        if (JOB_COUNT <= JOB_LIMIT) WaitFor(jobs, completion, j => j.IsStarted());
        foreach (var job in jobs) job.SetCanFinish();
        WaitFor(jobs, completion, j => j.IsFinished());
        while (runner.Used() > 0) Thread.Sleep(1);
        assertEquals(0L, runner.Used());
        runner.WaitForShutdown();
        assertEquals(0, runner.GetRunningThreads());
    }

    private static void WaitFor(TestJob[] jobs, object semaphore, Func<TestJob, bool> cond)
    {
        lock (semaphore)
            while (!jobs.All(cond)) Monitor.Wait(semaphore);
    }

    private static void CheckRunner(MemoryLimitedJobRunner runner)
    {
        long used = runner.Used();
        assertTrue(used <= runner.capacity);
        assertTrue(used >= 0);
    }

    [Fact]
    public void TestTooBigAndPriorities()
    {
        var runner = new MemoryLimitedJobRunner(10, 1, executor, 3);
        Assert.Throws<ArgumentException>(() => runner.QueueJob(new FnJob(11, 0, _ => true)));
        // With one thread, a low-priority-number job queued later still runs first.
        var order = new List<int>();
        var blocker = new ManualResetEventSlim();
        var done = new CountdownEvent(3);
        runner.QueueJob(new FnJob(1, 1, _ =>
        {
            blocker.Wait();
            lock (order) order.Add(-1);
            done.Signal();
            return true;
        }));
        runner.QueueJob(new FnJob(1, 2, _ => { lock (order) order.Add(2); done.Signal(); return true; }));
        runner.QueueJob(new FnJob(1, 0, _ => { lock (order) order.Add(0); done.Signal(); return true; }));
        blocker.Set();
        assertTrue(done.Wait(10000));
        assertTrue(new[] { -1, 0, 2 }.SequenceEqual(order));
    }

    private sealed class FnJob(long size, int prio, Func<MemoryLimitedChunk, bool> f) : MemoryLimitedJob(size)
    {
        public override int GetPriority() => prio;

        public override bool Start(MemoryLimitedChunk chunk) => f(chunk);
    }
}
