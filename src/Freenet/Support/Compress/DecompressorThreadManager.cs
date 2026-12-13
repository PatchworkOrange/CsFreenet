using Freenet.Compat;
using Freenet.Support.IO;

namespace Freenet.Support.Compress;

/// <summary>
/// Strings together a chain of decompressor threads over pipes: each decompressor reads the
/// previous one's output. Stores any error raised along the way.
/// </summary>
public class DecompressorThreadManager
{
    internal readonly Queue<DecompressorThread> threads;
    internal PipedInputStream input;
    internal PipedOutputStream output = new();
    internal readonly long maxLen;
    private readonly object sync = new();
    private bool finished;
    private Exception? error;

    private static volatile bool logMINOR;

    static DecompressorThreadManager()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(DecompressorThreadManager))));
    }

    /// <param name="inputStream">The stream to decompress.</param>
    /// <param name="decompressors">The decompressors, in the order they were applied when compressing;
    /// they are applied last-first. The list is emptied.</param>
    /// <param name="maxLen">The maximum number of bytes to extract.</param>
    public DecompressorThreadManager(PipedInputStream? inputStream, IEnumerable<ICompressor> decompressorList, long maxLen)
    {
        // Like fred, the caller's list is emptied (when it can be modified).
        var decompressors = decompressorList as System.Collections.IList;
        if (decompressors == null || decompressors.IsReadOnly || decompressors.IsFixedSize)
            decompressors = new List<ICompressor>(decompressorList);
        threads = new Queue<DecompressorThread>(decompressors.Count);
        this.maxLen = maxLen;
        if (inputStream == null)
        {
            var e = new IOException("Input stream may not be null");
            OnFailure(e);
            throw e;
        }
        input = inputStream;
        while (decompressors.Count > 0)
        {
            ICompressor compressor = (ICompressor)decompressors[decompressors.Count - 1]!;
            decompressors.RemoveAt(decompressors.Count - 1);
            if (logMINOR) Logger.Minor(this, "Decompressing with " + compressor);
            threads.Enqueue(new DecompressorThread(compressor, this, input, output, maxLen));
            input = new PipedInputStream(output);
            output = new PipedOutputStream();
        }
    }

    /// <summary>Starts a thread per decompressor; returns the stream of decompressed data.</summary>
    public PipedInputStream Execute()
    {
        lock (sync)
        {
            if (error != null) throw error;
            if (threads.Count == 0)
            {
                OnFinishLocked();
                return input;
            }
            try
            {
                int count = 0;
                while (threads.Count > 0)
                {
                    if (error != null) throw error;
                    DecompressorThread threadRunnable = threads.Dequeue();
                    if (threads.Count == 0) threadRunnable.SetLast();
                    var t = new Thread(threadRunnable.Run) { Name = "DecompressorThread" + count, IsBackground = true };
                    t.Start();
                    if (logMINOR) Logger.Minor(this, "Started decompressor thread " + t.Name);
                    count++;
                }
                output.Dispose();
            }
            catch (Exception t)
            {
                OnFailureLocked(t);
                throw;
            }
            finally
            {
                Closer.Close(output);
            }
            return input;
        }
    }

    /// <summary>A decompressor thread hit an unrecoverable error.</summary>
    public void OnFailure(Exception t)
    {
        lock (sync) OnFailureLocked(t);
    }

    private void OnFailureLocked(Exception t)
    {
        error = t;
        OnFinishLocked();
    }

    /// <summary>Decompression has finished: wake anyone waiting.</summary>
    public void OnFinish()
    {
        lock (sync) OnFinishLocked();
    }

    private void OnFinishLocked()
    {
        finished = true;
        Monitor.PulseAll(sync);
    }

    /// <summary>Blocks until all the threads have finished; rethrows any error.</summary>
    public void WaitFinished()
    {
        lock (sync)
        {
            long start = Environment.TickCount64;
            while (!finished)
            {
                // FIXME remove the timeout here (kept from the Java code).
                Monitor.Wait(sync, TimeSpan.FromMinutes(20));
                long time = Environment.TickCount64 - start;
                if (time > (long)TimeSpan.FromMinutes(20).TotalMilliseconds)
                    Logger.Error(this, "Still waiting for decompressor chain after " + TimeUtil.FormatTime(time));
            }
            if (error != null) throw error;
        }
    }

    public Exception? GetError()
    {
        lock (sync) return error;
    }

    /// <summary>Runs one decompressor from one pipe to the next.</summary>
    internal sealed class DecompressorThread
    {
        internal readonly ICompressor compressor;
        private Stream? input;
        private Stream? output;
        internal readonly long maxLen;
        internal readonly DecompressorThreadManager manager;
        internal bool isLast;

        public DecompressorThread(ICompressor compressor, DecompressorThreadManager manager, Stream input, PipedOutputStream output, long maxLen)
        {
            this.compressor = compressor;
            this.input = new BufferedStream(input);
            this.output = new BufferedStream(output);
            this.maxLen = maxLen;
            this.manager = manager;
        }

        public void Run()
        {
            if (logMINOR) Logger.Minor(this, "Decompressing...");
            try
            {
                if (manager.GetError() == null)
                {
                    compressor.Decompress(input!, output!, maxLen, maxLen * 4);
                    input!.Dispose();
                    output!.Dispose();
                    input = null;
                    output = null;
                    if (isLast) manager.OnFinish();
                }
                if (logMINOR) Logger.Minor(this, "Finished decompressing...");
            }
            catch (Exception e)
            {
                manager.OnFailure(e);
            }
            finally
            {
                Closer.Close(input);
                Closer.Close(output);
            }
        }

        public void SetLast() => isLast = true;
    }
}
