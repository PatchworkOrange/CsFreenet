using System.Text;
using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;

namespace Freenet.Client.Events;

/// <summary>An event about a client request (progress, compression, MIME type, ...).</summary>
public interface IClientEvent
{
    string GetDescription();

    /// <summary>A unique code for the event type.</summary>
    int GetCode();
}

public interface IClientEventListener
{
    void Receive(IClientEvent ce, ClientContext? context);
}

public interface IClientEventProducer
{
    void ProduceEvent(IClientEvent ce, ClientContext? context);

    void AddEventListener(IClientEventListener cel);

    bool RemoveEventListener(IClientEventListener cel);
}

/// <summary>Sends events to a list of listeners.</summary>
public class SimpleEventProducer : IClientEventProducer
{
    private readonly List<IClientEventListener> listeners = [];

    public SimpleEventProducer() { }

    public SimpleEventProducer(IClientEventListener[] cela)
    {
        foreach (IClientEventListener l in cela) AddEventListener(l);
    }

    public void AddEventListener(IClientEventListener cel)
    {
        if (cel == null) throw new ArgumentException("Adding a null listener!");
        lock (this) listeners.Add(cel);
    }

    public bool RemoveEventListener(IClientEventListener cel)
    {
        lock (this)
        {
            bool b = listeners.Remove(cel);
            listeners.TrimExcess();
            return b;
        }
    }

    public void ProduceEvent(IClientEvent ce, ClientContext? context)
    {
        foreach (IClientEventListener cel in GetEventListeners())
        {
            try
            {
                cel.Receive(ce, context);
            }
            catch (Exception ue)
            {
                Console.Error.WriteLine("---Unexpected Exception------------------");
                Console.Error.WriteLine(ue);
                Console.Error.WriteLine("-----------------------------------------");
            }
        }
    }

    public IClientEventListener[] GetEventListeners()
    {
        lock (this) return listeners.ToArray();
    }

    public void AddEventListeners(IClientEventListener[] cela)
    {
        lock (this)
            foreach (IClientEventListener l in cela) AddEventListener(l);
    }
}

/// <summary>Writes event descriptions to a writer.</summary>
public class EventDumper : IClientEventListener
{
    internal readonly TextWriter w;
    internal readonly bool removeWithProducer;

    public EventDumper(TextWriter writer, bool removeWithProducer)
    {
        w = writer;
        this.removeWithProducer = removeWithProducer;
    }

    public void Receive(IClientEvent ce, ClientContext? context)
    {
        try
        {
            w.Write(ce.GetDescription() + "\n");
        }
        catch (IOException)
        {
            // Ignore
        }
    }
}

/// <summary>Logs event descriptions.</summary>
public class EventLogger : IClientEventListener
{
    internal readonly LogLevel logPrio;
    internal readonly bool removeWithProducer;

    public EventLogger(LogLevel prio, bool removeWithProducer)
    {
        logPrio = prio;
        this.removeWithProducer = removeWithProducer;
    }

    public void Receive(IClientEvent ce, ClientContext? context) => Logger.LogStatic(ce, ce.GetDescription(), logPrio);
}

public class EnterFiniteCooldownEvent : IClientEvent
{
    public readonly long wakeupTime;
    internal const int CODE = 0x10;

    public EnterFiniteCooldownEvent(long wakeupTime)
    {
        this.wakeupTime = wakeupTime;
    }

    public string GetDescription() => "Wake up in " + TimeUtil.FormatTime(wakeupTime - Java.CurrentTimeMillis(), 2, true);

    public int GetCode() => CODE;
}

public class ExpectedFileSizeEvent : IClientEvent
{
    public readonly long expectedSize;
    internal const int CODE = 0x0C;

    public ExpectedFileSizeEvent(long size)
    {
        expectedSize = size;
    }

    public int GetCode() => CODE;

    public string GetDescription() => "Expected file size: " + expectedSize;
}

public class ExpectedHashesEvent : IClientEvent
{
    public readonly HashResult[] hashes;
    public const int CODE = 0x0E;

    public ExpectedHashesEvent(HashResult[] h)
    {
        hashes = h;
    }

    public int GetCode() => CODE;

    public string GetDescription() => "Expected hashes";
}

public class ExpectedMIMEEvent : IClientEvent
{
    internal const int CODE = 0x0B;
    public readonly string expectedMIMEType;

    public ExpectedMIMEEvent(string type)
    {
        expectedMIMEType = type;
    }

    public int GetCode() => CODE;

    public string GetDescription() => "Expected MIME type: " + expectedMIMEType;
}

public class FinishedCompressionEvent : IClientEvent
{
    internal const int code = 0x09;
    public readonly int codec;
    public readonly long originalSize;
    public readonly long compressedSize;

    public FinishedCompressionEvent(int codec, long origSize, long compressedSize)
    {
        this.codec = codec;
        originalSize = origSize;
        this.compressedSize = compressedSize;
    }

    public string GetDescription() => "Compressed data: codec=" + codec + ", origSize=" + originalSize + ", compressedSize=" + compressedSize;

    public int GetCode() => code;
}

public class SendingToNetworkEvent : IClientEvent
{
    internal const int CODE = 0x0A;

    public int GetCode() => CODE;

    public string GetDescription() => "Sending to network";
}

public class StartedCompressionEvent : IClientEvent
{
    public readonly COMPRESSOR_TYPE codec;
    internal const int code = 0x08;

    public StartedCompressionEvent(COMPRESSOR_TYPE codec)
    {
        this.codec = codec;
    }

    public string GetDescription() => "Started compression attempt with " + codec.name;

    public int GetCode() => code;
}

public class SplitfileCompatibilityModeEvent : IClientEvent
{
    public readonly CompatibilityMode minCompatibilityMode;
    public readonly CompatibilityMode maxCompatibilityMode;
    public readonly byte[]? splitfileCryptoKey;
    public readonly bool dontCompress;
    public readonly bool bottomLayer;
    public const int CODE = 0x0D;

    public SplitfileCompatibilityModeEvent(CompatibilityMode min, CompatibilityMode max, byte[]? splitfileCryptoKey, bool dontCompress, bool bottomLayer)
    {
        minCompatibilityMode = min;
        maxCompatibilityMode = max;
        this.splitfileCryptoKey = splitfileCryptoKey;
        this.dontCompress = dontCompress;
        this.bottomLayer = bottomLayer;
    }

    public int GetCode() => CODE;

    public string GetDescription() => "CompatibilityMode between " + minCompatibilityMode + " and " + maxCompatibilityMode;
}

/// <summary>Progress of a splitfile fetch or insert.</summary>
public class SplitfileProgressEvent : IClientEvent
{
    private static volatile bool logMINOR;

    static SplitfileProgressEvent()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SplitfileProgressEvent))));
    }

    public const int CODE = 0x07;
    public readonly int totalBlocks;
    public readonly int succeedBlocks;
    public readonly DateTime? latestSuccess;
    public readonly int failedBlocks;
    public readonly int fatallyFailedBlocks;
    public readonly DateTime? latestFailure;
    public readonly int minSuccessFetchBlocks;
    public int minSuccessfulBlocks;
    public readonly bool finalizedTotal;

    public SplitfileProgressEvent(int totalBlocks, int succeedBlocks, DateTime? latestSuccess, int failedBlocks, int fatallyFailedBlocks, DateTime? latestFailure,
        int minSuccessfulBlocks, int minSuccessFetchBlocks, bool finalizedTotal)
    {
        this.totalBlocks = totalBlocks;
        this.succeedBlocks = succeedBlocks;
        this.latestSuccess = latestSuccess;
        this.failedBlocks = failedBlocks;
        this.fatallyFailedBlocks = fatallyFailedBlocks;
        this.latestFailure = latestFailure;
        this.minSuccessfulBlocks = minSuccessfulBlocks;
        this.finalizedTotal = finalizedTotal;
        this.minSuccessFetchBlocks = minSuccessFetchBlocks;
        if (logMINOR)
            Logger.Minor(this, "Created SplitfileProgressEvent: total=" + totalBlocks + " succeed=" + succeedBlocks + " failed=" + failedBlocks + " fatally=" + fatallyFailedBlocks +
                " min success=" + minSuccessfulBlocks + " finalized=" + finalizedTotal);
    }

    protected SplitfileProgressEvent()
    {
        latestSuccess = DateTime.UtcNow;
    }

    public string GetDescription()
    {
        var sb = new StringBuilder();
        sb.Append("Completed ");
        if (minSuccessfulBlocks == 0 && succeedBlocks == 0) minSuccessfulBlocks = 1;
        if (minSuccessfulBlocks == 0)
        {
            Logger.Error(this, "minSuccessfulBlocks=0, succeedBlocks=" + succeedBlocks + ", totalBlocks=" + totalBlocks + ", failedBlocks=" + failedBlocks +
                ", fatallyFailedBlocks=" + fatallyFailedBlocks + ", finalizedTotal=" + finalizedTotal);
        }
        else
        {
            sb.Append(100 * succeedBlocks / minSuccessfulBlocks);
            sb.Append('%');
        }
        sb.Append(' ').Append(succeedBlocks).Append('/').Append(minSuccessfulBlocks);
        sb.Append(" (failed ").Append(failedBlocks);
        sb.Append(", fatally ").Append(fatallyFailedBlocks);
        sb.Append(", total ").Append(totalBlocks);
        sb.Append(", minSuccessFetch ").Append(minSuccessFetchBlocks);
        sb.Append(") ");
        sb.Append(finalizedTotal ? " (finalized total)" : "");
        return sb.ToString();
    }

    public int GetCode() => CODE;
}
