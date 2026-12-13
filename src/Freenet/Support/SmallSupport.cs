using System.Diagnostics;
using System.Runtime.InteropServices;
using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;

namespace Freenet.Support;

[Serializable]
public class BandwidthStatsContainer
{
    public long creationTime;
    public long totalBytesOut;
    public long totalBytesIn;

    public override bool Equals(object? o) =>
        o != null && o.GetType() == typeof(BandwidthStatsContainer) && o is BandwidthStatsContainer b &&
        b.creationTime == creationTime && b.totalBytesIn == totalBytesIn && b.totalBytesOut == totalBytesOut;

    public override int GetHashCode()
    {
        int hash = 3;
        hash = 41 * hash + (int)(creationTime ^ (creationTime >>> 32));
        hash = 41 * hash + (int)(totalBytesOut ^ (totalBytesOut >>> 32));
        hash = 41 * hash + (int)(totalBytesIn ^ (totalBytesIn >>> 32));
        return hash;
    }

    public void AddFrom(BandwidthStatsContainer latestBW)
    {
        totalBytesIn += latestBW.totalBytesIn;
        totalBytesOut += latestBW.totalBytesOut;
    }
}

[Serializable]
public class UptimeContainer
{
    public long creationTime;
    public long totalUptime;

    public override bool Equals(object? o) =>
        o != null && o.GetType() == typeof(UptimeContainer) && o is UptimeContainer b &&
        b.creationTime == creationTime && b.totalUptime == totalUptime;

    public override int GetHashCode()
    {
        int hash = 7;
        hash = 29 * hash + (int)(creationTime ^ (creationTime >>> 32));
        hash = 29 * hash + (int)(totalUptime ^ (totalUptime >>> 32));
        return hash;
    }

    public void AddFrom(UptimeContainer latestUptime)
    {
        creationTime = latestUptime.creationTime;
        totalUptime += latestUptime.totalUptime;
    }
}

/// <summary>Tracks a boolean and when it was last true.</summary>
public class BooleanLastTrueTracker
{
    private bool isTrue;
    private long timeLastTrue;

    public BooleanLastTrueTracker() : this(-1) { }

    public BooleanLastTrueTracker(long lastTrue)
    {
        isTrue = false;
        timeLastTrue = lastTrue;
    }

    public bool IsTrue()
    {
        lock (this) return isTrue;
    }

    /// <summary>Sets the value; returns the previous value.</summary>
    public bool Set(bool value, long now)
    {
        lock (this)
        {
            if (value == isTrue) return value;
            if (!isTrue) timeLastTrue = now;
            isTrue = value;
            return !value;
        }
    }

    public long GetTimeLastTrue(long now)
    {
        lock (this) return isTrue ? now : timeLastTrue;
    }
}

[Obsolete("Use DateTime.UtcNow.")]
public static class CurrentTimeUTC
{
    public static DateTime Get() => DateTime.UtcNow;

    public static long GetInMillis() => Java.CurrentTimeMillis();

    public static int GetYear() => DateTime.UtcNow.Year;

    /// <summary>Zero-based month, like java.util.Calendar.</summary>
    public static int GetMonth() => DateTime.UtcNow.Month - 1;

    public static int GetDayOfMonth() => DateTime.UtcNow.Day;
}

public class ExceptionWrapper
{
    private Exception? e;

    public Exception? Get()
    {
        lock (this) return e;
    }

    public void Set(Exception? e)
    {
        lock (this) this.e = e;
    }
}

/// <summary>A histogram whose bars are running averages of values reported for keys in [0, max).</summary>
public class Histogram2
{
    private readonly double MAX;
    private readonly IRunningAverage[] bars;

    public Histogram2(int numBars, double maxValue)
    {
        MAX = maxValue;
        bars = new IRunningAverage[numBars];
        for (int i = 0; i < numBars; i++) bars[i] = new TrivialRunningAverage();
    }

    public void Report(double key, double value)
    {
        if (key < 0.0 || key >= MAX) return;
        int n = (int)(bars.Length * key / MAX);
        bars[n].Report(value);
    }

    public int[] GetPercentageArray(int localMax)
    {
        int[] retval = new int[bars.Length];
        for (int i = 0; i < retval.Length; i++) retval[i] = Java.DoubleToIntCast(bars[i].CurrentValue() * localMax / MAX);
        return retval;
    }
}

public class IllegalValueException : Exception
{
    public IllegalValueException(string message) : base(message) { }
}

public interface IIntNumberedItem
{
    int GetNumber();
}

/// <summary>
/// An exception used for control flow, which in Java skips capturing a stack trace. .NET only
/// captures the trace when thrown, so this is an ordinary exception.
/// </summary>
public class LightweightException : Exception
{
    public LightweightException() { }

    public LightweightException(string message) : base(message) { }

    public LightweightException(Exception cause) : base(cause.ToString(), cause) { }

    public LightweightException(string message, Exception cause) : base(message, cause) { }

    protected virtual bool ShouldFillInStackTrace() => false;
}

public static class PredicateUtil
{
    public static Predicate<T> Not<T>(Predicate<T> target) => x => !target(x);
}

/// <summary>A list whose RemoveRange is public (ArrayList.removeRange is protected in Java).</summary>
public class RemoveRangeArrayList<T> : List<T>
{
    public RemoveRangeArrayList(int capacity) : base(capacity) { }
}

/// <summary>A read-only bucket over part of a byte array (shared, not copied).</summary>
public class SimpleReadOnlyArrayBucket : IRandomAccessBucket
{
    internal readonly byte[] buf;
    internal readonly int offset;
    internal readonly int length;

    public SimpleReadOnlyArrayBucket(byte[] buf, int offset, int length)
    {
        this.buf = buf;
        this.offset = offset;
        this.length = length;
    }

    public SimpleReadOnlyArrayBucket(byte[] buf) : this(buf, 0, buf.Length) { }

    public Stream GetOutputStream() => throw new IOException("Read only");

    public Stream GetOutputStreamUnbuffered() => throw new IOException("Read only");

    public Stream GetInputStreamUnbuffered() => new MemoryStream(buf, offset, length, false);

    public Stream GetInputStream() => GetInputStreamUnbuffered();

    public string GetName() => "SimpleReadOnlyArrayBucket: len=" + length + ' ' + Atomic.ObjectToString(this);

    public long Size() => length;

    public bool IsReadOnly() => true;

    public void SetReadOnly() { }

    public void Free() { }

    /// <summary>A copy for small buffers (under 256KB); null otherwise.</summary>
    public IRandomAccessBucket CreateShadow() =>
        buf.Length < 256 * 1024 ? new SimpleReadOnlyArrayBucket(buf.AsSpan(offset, length).ToArray()) : null!;

    IBucket IBucket.CreateShadow() => CreateShadow();

    public void OnResume(ClientContext context) => throw new NotSupportedException();

    public void StoreTo(DataOutputStream dos) => throw new NotSupportedException();

    public ILockableRandomAccessBuffer ToRandomAccessBuffer()
    {
        var raf = new ByteArrayRandomAccessBuffer(buf, offset, length, true);
        raf.SetReadOnly();
        return raf;
    }
}

/// <summary>Lowers the whole process's scheduling priority, so the node runs in the background.</summary>
public static class ProcessPriority
{
    private static volatile bool background;

    [DllImport("libc", EntryPoint = "setpriority", SetLastError = true)]
    private static extern int setpriority(int which, int who, int prio);

    private const int PRIO_DARWIN_THREAD = 3;
    private const int PRIO_DARWIN_BG = 0x1000;

    public static bool EnterBackgroundMode()
    {
        if (background) return true;
        try
        {
            if (OperatingSystem.IsMacOS())
                return HandleReturn(setpriority(PRIO_DARWIN_THREAD, 0, PRIO_DARWIN_BG));
            // Windows: BELOW_NORMAL_PRIORITY_CLASS. Linux: .NET maps BelowNormal to nice 10, as
            // the Java code's setpriority(PRIO_PROCESS, 0, 10).
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
            Console.WriteLine(OperatingSystem.IsWindows() ? "SetPriorityClass() succeeded!" : "setpriority() succeeded!");
            return background = true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or PlatformNotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            Console.Error.WriteLine("Lowering the process priority failed: " + e.Message);
            return false;
        }
    }

    private static bool HandleReturn(int ret)
    {
        if (ret == 0)
        {
            Console.WriteLine("setpriority() succeeded!");
            return background = true;
        }
        Console.Error.WriteLine("setpriority() failed :" + ret);
        return false;
    }
}

/// <summary>A token bucket rate limiter. Deprecated in Java.</summary>
[Obsolete("Deprecated in Java.")]
public class TokenBucket
{
    private static volatile bool logMINOR;

    static TokenBucket()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(TokenBucket))));
    }

    protected long current;
    protected long max;
    protected long timeLastTick;
    protected long nanosPerTick;

    public TokenBucket(long max, long nanosPerTick, long initialValue)
    {
        this.max = max;
        current = initialValue;
        if (current > max)
        {
            Logger.Error(this, "initial value (" + current + ") > max (" + max + ") in " + this, new Exception("error"));
            current = max;
        }
        this.nanosPerTick = nanosPerTick;
        timeLastTick = Java.CurrentTimeMillis() * 1_000_000;
        if (nanosPerTick <= 0) throw new ArgumentException("nanosPerTick <= 0");
        if (max <= 0) throw new ArgumentException("max <= 0");
    }

    /// <summary>Takes the tokens if available now.</summary>
    public bool InstantGrab(long tokens)
    {
        if (tokens < 0) throw new ArgumentException("Can't grab negative tokens: " + tokens);
        lock (this)
        {
            AddTokens();
            if (current < tokens) return false;
            current -= tokens;
            return true;
        }
    }

    /// <summary>Takes as many of the tokens as are available now.</summary>
    public long PartialInstantGrab(long tokens)
    {
        if (tokens < 0) throw new ArgumentException("Can't grab negative tokens: " + tokens);
        lock (this)
        {
            AddTokens();
            if (current >= tokens)
            {
                current -= tokens;
                return tokens;
            }
            tokens = current;
            current = 0;
            return tokens;
        }
    }

    /// <summary>Takes the tokens even if that makes the balance negative.</summary>
    public void ForceGrab(long tokens)
    {
        if (tokens < 0) throw new ArgumentException("Can't grab negative tokens: " + tokens);
        lock (this)
        {
            if (logMINOR) Logger.Minor(this, "forceGrab(" + tokens + ")");
            AddTokens();
            current -= tokens;
            if (logMINOR) Logger.Minor(this, "Removed tokens, balance now " + current);
        }
    }

    public long Count()
    {
        lock (this) return current;
    }

    public long GetCount()
    {
        lock (this)
        {
            AddTokens();
            return current;
        }
    }

    protected virtual long Offset() => 0;

    /// <summary>Takes the tokens, waiting as long as needed.</summary>
    public void BlockingGrab(long tokens)
    {
        if (tokens < 0) throw new ArgumentException("Can't grab negative tokens: " + tokens);
        lock (this)
        {
            if (tokens < max)
            {
                InnerBlockingGrab(tokens);
            }
            else
            {
                for (int i = 0; i < tokens; i = (int)(i + max)) InnerBlockingGrab(System.Math.Min(tokens, max));
            }
        }
    }

    public void InnerBlockingGrab(long tokens)
    {
        if (tokens < 0) throw new ArgumentException("Can't grab negative tokens: " + tokens);
        lock (this)
        {
            AddTokens();
            current -= tokens;
            if (current >= 0) return;
            long minDelayNS = nanosPerTick * -current;
            long minDelayMS = (minDelayNS + 1_000_000 - 1) / 1_000_000;
            long wakeAt = Java.CurrentTimeMillis() + minDelayMS;
            if (logMINOR) Logger.Minor(this, "Waking in " + minDelayMS + " millis");
            while (true)
            {
                int delay = (int)System.Math.Min(int.MaxValue, wakeAt - Java.CurrentTimeMillis());
                if (delay <= 0) break;
                Monitor.Wait(this, delay);
            }
        }
    }

    /// <summary>Gives back unused tokens.</summary>
    public void Recycle(long tokens)
    {
        if (tokens < 0) throw new ArgumentException("Can't recycle negative tokens: " + tokens);
        lock (this)
        {
            current += tokens;
            if (current > max) current = max;
        }
    }

    public void ChangeNanosPerTick(long nanosPerTick)
    {
        if (nanosPerTick <= 0) throw new ArgumentException("nanosPerTick <= 0");
        lock (this)
        {
            AddTokens();
            // (Java compares after assigning, so never notifies; this compares first.)
            bool faster = nanosPerTick < this.nanosPerTick;
            this.nanosPerTick = nanosPerTick;
            if (faster) Monitor.PulseAll(this);
        }
    }

    public void ChangeBucketSize(long newMax)
    {
        if (newMax <= 0) throw new ArgumentException("newMax <= 0");
        lock (this)
        {
            max = newMax;
            AddTokens();
        }
    }

    public void ChangeNanosAndBucketSize(long nanosPerTick, long newMax)
    {
        if (nanosPerTick <= 0) throw new ArgumentException("nanosPerTick <= 0");
        if (newMax <= 0) throw new ArgumentException("newMax <= 0");
        lock (this)
        {
            AddTokensNoClip();
            if (nanosPerTick < this.nanosPerTick) Monitor.PulseAll(this);
            this.nanosPerTick = nanosPerTick;
            max = newMax;
            if (current > max) current = max;
        }
    }

    public void AddTokens()
    {
        lock (this)
        {
            AddTokensNoClip();
            if (current > max) current = max;
        }
    }

    public void AddTokensNoClip()
    {
        lock (this)
        {
            long add = TokensToAdd();
            current += add;
            timeLastTick += add * nanosPerTick;
        }
    }

    internal long TokensToAdd()
    {
        lock (this)
        {
            long nowNS = Java.CurrentTimeMillis() * 1_000_000;
            if (timeLastTick > nowNS)
            {
                string msg = "CLOCK SKEW DETECTED! CLOCK WENT BACKWARDS BY AT LEAST " + TimeUtil.FormatTime((timeLastTick - nowNS) / 1_000_000, 2, true);
                Console.Error.WriteLine(msg);
                Console.Error.WriteLine("FREENET WILL BREAK SEVERELY IF THIS KEEPS HAPPENING!");
                Logger.Error(this, msg);
                timeLastTick = nowNS;
                return 0;
            }
            long nextTick = timeLastTick + nanosPerTick;
            if (nextTick > nowNS) return 0;
            if (nextTick + nanosPerTick > nowNS) return 1;
            return (nowNS - nextTick) / nanosPerTick;
        }
    }

    public long GetNanosPerTick()
    {
        lock (this) return nanosPerTick;
    }
}

/// <summary>The operation would block (packet filter control flow).</summary>
public class WouldBlockException : Freenet.IO.Comm.IncomingPacketFilterException
{
    private static volatile bool logDEBUG;

    static WouldBlockException()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(WouldBlockException))));
    }

    public WouldBlockException(string message) : base(message) { }

    public WouldBlockException() { }

    protected override bool ShouldFillInStackTrace() => logDEBUG;
}
