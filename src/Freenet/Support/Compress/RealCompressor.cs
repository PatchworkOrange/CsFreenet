using System.Collections.Concurrent;
using Freenet.Client;
using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support.IO;
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;

namespace Freenet.Support.Compress;

/// <summary>
/// Runs insert compression jobs on a small pool of low-priority threads (one per core, bounded by
/// memory, as in fred). Converted from freenet.support.compress.RealCompressor; the Java
/// ExecutorService is a fixed set of NativeThreads reading a queue.
/// </summary>
public class RealCompressor
{
    private readonly BlockingCollection<ICompressJob> queue = new();
    private volatile bool shutdown;
    private ClientContext? context;
    private readonly object startLock = new();
    private bool started;
    private readonly int threads;

    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RealCompressor));

    public RealCompressor()
    {
        threads = GetMaxRunningCompressionThreads();
    }

    public void SetClientContext(ClientContext context) => this.context = context;

    private void EnsureStarted()
    {
        lock (startLock)
        {
            if (started) return;
            started = true;
            for (int i = 0; i < threads; i++)
            {
                var t = new NativeThread(new Runnable(Worker), "Compressor thread", NativeThread.MIN_PRIORITY, true);
                t.SetDaemon(true);
                t.Start();
            }
        }
    }

    private void Worker()
    {
        foreach (var j in queue.GetConsumingEnumerable())
        {
            try
            {
                try
                {
                    j.TryCompress(context!);
                }
                catch (InsertException e)
                {
                    j.OnFailure(e, null, context!);
                }
                catch (Exception t)
                {
                    Logger.Error(this, "Caught in OffThreadCompressor: " + t, t);
                    Console.Error.WriteLine("Caught in OffThreadCompressor: " + t);
                    j.OnFailure(new InsertException(InsertExceptionMode.INTERNAL_ERROR, t, null), null, context!);
                }
            }
            catch (Exception t)
            {
                Logger.Error(this, "Caught " + t + " in " + this, t);
            }
        }
    }

    public void EnqueueNewJob(ICompressJob j)
    {
        if (logMINOR) Logger.Minor(this, "Enqueueing compression job: " + j);
        if (shutdown) return;
        EnsureStarted();
        try
        {
            queue.Add(j);
            if (logMINOR) Logger.Minor(this, "Compression job: " + j + "has been enqueued.");
        }
        catch (InvalidOperationException e)
        {
            Logger.Error(this, "RejectedExectutionException for " + j, e);
        }
    }

    private static int GetMaxRunningCompressionThreads()
    {
        int maxRunningThreads;
        if (OperatingSystem.IsMacOS() || !NativeThread.UsingNativeCode())
        {
            // OS/X niceness is really weak; elsewhere we need native thread priorities to be working.
            maxRunningThreads = 1;
        }
        else
        {
            int max = Environment.ProcessorCount;
            long maxMemory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (maxMemory < 128L * 1024 * 1024) max = 1;
            else max = (int)Math.Min(max, Math.Min(int.MaxValue, maxMemory / (128L * 1024 * 1024)));
            maxRunningThreads = max;
        }
        Logger.Minor(typeof(RealCompressor), "Maximum Compressor threads: " + maxRunningThreads);
        return maxRunningThreads;
    }

    public void Shutdown()
    {
        shutdown = true;
        queue.CompleteAdding();
    }
}
