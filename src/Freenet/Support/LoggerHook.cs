using System.Text;

namespace Freenet.Support;

/// <summary>Converted from freenet.support.LoggerHook.</summary>
public abstract class LoggerHook : Logger
{
    protected volatile LogLevel threshold;

    public sealed class DetailedThreshold
    {
        internal readonly string section;
        internal readonly LogLevel dThreshold;

        public DetailedThreshold(string section, LogLevel thresh)
        {
            this.section = section;
            dThreshold = thresh;
        }
    }

    protected LoggerHook(LogLevel thresh)
    {
        threshold = thresh;
    }

    internal LoggerHook(string thresh)
    {
        threshold = ParseThreshold(thresh.ToUpperInvariant());
    }

    public volatile DetailedThreshold[] detailedThresholds = [];

    private readonly List<LogThresholdCallback> thresholdsCallbacks = new();
    private volatile LogThresholdCallback[] thresholdsCallbacksSnapshot = []; // copy-on-write

    public abstract override void Log(object o, Type source, string message, Exception e, LogLevel priority);

    public override void Log(object source, string message, LogLevel priority)
    {
        if (!InstanceShouldLog(priority, source)) return;
        Log(source, source?.GetType(), message, null, priority);
    }

    public override void Log(object o, string message, Exception e, LogLevel priority)
    {
        if (!InstanceShouldLog(priority, o)) return;
        Log(o, o?.GetType(), message, e, priority);
    }

    public override void Log(Type c, string message, LogLevel priority)
    {
        if (!InstanceShouldLog(priority, c)) return;
        Log(null, c, message, null, priority);
    }

    public override void Log(Type c, string message, Exception e, LogLevel priority)
    {
        if (!InstanceShouldLog(priority, c)) return;
        Log(null, c, message, e, priority);
    }

    public bool AcceptPriority(LogLevel prio) => prio.MatchesThreshold(threshold);

    public override void SetThreshold(LogLevel thresh)
    {
        threshold = thresh;
        NotifyLogThresholdCallbacks();
    }

    public override LogLevel GetThresholdNew() => threshold;

    private static LogLevel ParseThreshold(string threshold)
    {
        if (threshold == null) throw new InvalidThresholdException(threshold);
        try
        {
            return LogLevelExtensions.ValueOf(threshold.ToUpperInvariant());
        }
        catch (ArgumentException)
        {
            throw new InvalidThresholdException(threshold);
        }
    }

    public override void SetThreshold(string symbolicThreshold) => SetThreshold(ParseThreshold(symbolicThreshold));

    public override void SetDetailedThresholds(string details)
    {
        if (details == null) return;
        var stuff = new List<DetailedThreshold>();
        foreach (string token in details.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int x = token.IndexOf(':');
            if (x < 0) continue;
            if (x == token.Length - 1) continue;
            string section = token.Substring(0, x);
            string value = token.Substring(x + 1);
            stuff.Add(new DetailedThreshold(section, ParseThreshold(value.ToUpperInvariant())));
        }
        lock (this) detailedThresholds = stuff.ToArray();
        NotifyLogThresholdCallbacks();
    }

    public string GetDetailedThresholds()
    {
        DetailedThreshold[] thresh;
        lock (this) thresh = detailedThresholds;
        if (thresh.Length == 0) return "";
        var sb = new StringBuilder();
        foreach (var t in thresh)
        {
            sb.Append(t.section).Append(':').Append(t.dThreshold).Append(',');
        }
        sb.Length--;
        return sb.ToString();
    }

    public class InvalidThresholdException : Exception
    {
        internal InvalidThresholdException(string msg) : base(msg) { }
    }

    public override bool InstanceShouldLog(LogLevel priority, Type c)
    {
        DetailedThreshold[] thresholds;
        LogLevel thresh;
        lock (this)
        {
            thresholds = detailedThresholds;
            thresh = threshold;
        }
        if (c != null && thresholds.Length > 0)
        {
            string cname = c.FullName ?? c.Name;
            foreach (var dt in thresholds)
            {
                // Case-insensitive so "freenet.node" matches namespace "Freenet.Node".
                if (cname.StartsWith(dt.section, StringComparison.OrdinalIgnoreCase)) thresh = dt.dThreshold;
            }
        }
        return priority.MatchesThreshold(thresh);
    }

    public sealed override bool InstanceShouldLog(LogLevel prio, object o) =>
        InstanceShouldLog(prio, o is Type t ? t : o?.GetType());

    public sealed override void InstanceRegisterLogThresholdCallback(LogThresholdCallback ltc)
    {
        lock (thresholdsCallbacks)
        {
            thresholdsCallbacks.Add(ltc);
            thresholdsCallbacksSnapshot = thresholdsCallbacks.ToArray();
        }
        ltc.ShouldUpdate();
    }

    public sealed override void InstanceUnregisterLogThresholdCallback(LogThresholdCallback ltc)
    {
        lock (thresholdsCallbacks)
        {
            thresholdsCallbacks.Remove(ltc);
            thresholdsCallbacksSnapshot = thresholdsCallbacks.ToArray();
        }
    }

    private void NotifyLogThresholdCallbacks()
    {
        foreach (var ltc in thresholdsCallbacksSnapshot) ltc.ShouldUpdate();
    }
}

/// <summary>Converted from freenet.support.LoggerHookChain: forwards to every hook in the chain.</summary>
public class LoggerHookChain : LoggerHook
{
    private volatile LoggerHook[] hooks;

    public LoggerHookChain() : this(LogLevel.NORMAL) { }

    public LoggerHookChain(LogLevel threshold) : base(threshold)
    {
        hooks = [];
    }

    public LoggerHookChain(string threshold) : base(threshold)
    {
        hooks = [];
    }

    public override void Log(object o, Type c, string msg, Exception e, LogLevel priority)
    {
        LoggerHook[] h;
        lock (this) h = hooks;
        foreach (var hook in h) hook.Log(o, c, msg, e, priority);
    }

    public void AddHook(LoggerHook lh)
    {
        lock (this)
        {
            var newHooks = new LoggerHook[hooks.Length + 1];
            Array.Copy(hooks, newHooks, hooks.Length);
            newHooks[hooks.Length] = lh;
            hooks = newHooks;
        }
    }

    public void RemoveHook(LoggerHook lh)
    {
        lock (this)
        {
            int hooksLength = hooks.Length;
            if (hooksLength == 0) return;
            var newHooks = new LoggerHook[hooksLength - 1];
            int x = 0;
            for (int i = 0; i < hooksLength; i++)
            {
                if (hooks[i] == lh) continue;
                if (x == newHooks.Length) return; // nothing matched
                newHooks[x++] = hooks[i];
            }
            hooks = x == newHooks.Length ? newHooks : newHooks[..x];
        }
    }

    public LoggerHook[] GetHooks()
    {
        lock (this) return hooks;
    }
}

/// <summary>Converted from freenet.support.VoidLogger: discards everything.</summary>
public class VoidLogger : Logger
{
    public override void Log(object o, Type source, string message, Exception e, LogLevel priority) { }
    public override void Log(object source, string message, LogLevel priority) { }
    public override void Log(object o, string message, Exception e, LogLevel priority) { }
    public override void Log(Type c, string message, LogLevel priority) { }
    public override void Log(Type c, string message, Exception e, LogLevel priority) { }
    public long MinFlags() => 0;
    public long NotFlags() => 0;
    public long AnyFlags() => 0;
    public override bool InstanceShouldLog(LogLevel priority, Type c) => false;
    public override bool InstanceShouldLog(LogLevel prio, object o) => false;
    public override void SetThreshold(LogLevel thresh) { }
    public override LogLevel GetThresholdNew() => LogLevel.NONE;
    public override void SetThreshold(string symbolicThreshold) { }
    public override void SetDetailedThresholds(string details) { }
    public sealed override void InstanceRegisterLogThresholdCallback(LogThresholdCallback ltc) { }
    public sealed override void InstanceUnregisterLogThresholdCallback(LogThresholdCallback ltc) { }
}

/// <summary>
/// Converted from freenet.support.LogThresholdCallback. Java code subclasses it anonymously;
/// in C# pass a delegate to the constructor or override <see cref="ShouldUpdate"/>.
/// </summary>
public class LogThresholdCallback
{
    private readonly Action action;

    public LogThresholdCallback() { }

    public LogThresholdCallback(Action action)
    {
        this.action = action;
    }

    public virtual void ShouldUpdate() => action?.Invoke();
}

/// <summary>Converted from freenet.support.OutputStreamLogger: a stream that logs each write.</summary>
public class OutputStreamLogger : Stream
{
    internal readonly LogLevel prio;
    internal readonly string prefix;
    internal readonly System.Text.Encoding charset;

    public OutputStreamLogger(LogLevel prio, string prefix, string charset)
    {
        this.prio = prio;
        this.prefix = prefix;
        this.charset = System.Text.Encoding.GetEncoding(charset);
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override void WriteByte(byte b) => Logger.LogStatic(this, prefix + (char)b, prio);

    public override void Write(byte[] buf, int offset, int length) =>
        Logger.LogStatic(this, prefix + charset.GetString(buf, offset, length), prio);
}
