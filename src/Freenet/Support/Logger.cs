using System.Reflection;

namespace Freenet.Support;

/// <summary>
/// The global logging facade. Converted from freenet.support.Logger.
/// <para>
/// Java's <c>Class&lt;?&gt;</c> parameters map to <see cref="Type"/>. Detailed thresholds
/// ("freenet.node:MINOR") are matched against the type's full name case-insensitively, so
/// existing freenet.ini logger settings keep working with the C# namespaces.
/// </para>
/// </summary>
public abstract class Logger
{
    /// <summary>Deprecated, retained for API compatibility; always returns -1/null.</summary>
    [Obsolete]
    public static class OSThread
    {
        [Obsolete] public static int GetPID(object o) => -1;
        [Obsolete] public static int GetPPID(object o) => -1;
        [Obsolete] public static string GetFieldFromProcSelfStat(int fieldNumber, object o) => null;
        [Obsolete] public static int GetPIDFromProcSelfStat(object o) => -1;
        [Obsolete] public static int GetPPIDFromProcSelfStat(object o) => -1;
        [Obsolete] public static int LogPID(object o) => -1;
        [Obsolete] public static int LogPPID(object o) => -1;
    }

    [Obsolete] public static readonly int ERROR = (int)LogLevel.ERROR;
    [Obsolete] public static readonly int WARNING = (int)LogLevel.WARNING;
    [Obsolete] public static readonly int NORMAL = (int)LogLevel.NORMAL;
    [Obsolete] public static readonly int MINOR = (int)LogLevel.MINOR;
    [Obsolete] public static readonly int DEBUG = (int)LogLevel.DEBUG;
    [Obsolete] public static readonly int INTERNAL = (int)LogLevel.NONE;

    private static readonly object StaticLock = new();

    /// <summary>Single global logger instance.</summary>
    internal static volatile Logger logger = new VoidLogger();

    /// <summary>Sets up logging to stdout with the given threshold and detailed thresholds.</summary>
    public static FileLoggerHook SetupStdoutLogging(LogLevel level, string detail)
    {
        lock (StaticLock)
        {
            SetupChain();
            logger.SetThreshold(level);
            logger.SetDetailedThresholds(detail);
            FileLoggerHook fh;
            try
            {
                fh = new FileLoggerHook(Console.OpenStandardOutput(), "d (c, t, p): m", "MMM dd, yyyy HH:mm:ss:SSS", level.ToString());
            }
            catch (FileLoggerHook.IntervalParseException e)
            {
                throw new InvalidOperationException("Impossible", e);
            }
            if (detail != null) fh.SetDetailedThresholds(detail);
            ((LoggerHookChain)logger).AddHook(fh);
            fh.Start();
            return fh;
        }
    }

    [Obsolete]
    public static FileLoggerHook SetupStdoutLogging(int level, string detail) =>
        SetupStdoutLogging(LogLevelExtensions.FromOrdinal(level), detail);

    /// <summary>Creates a new, empty LoggerHookChain and makes it the global logger.</summary>
    public static void SetupChain()
    {
        lock (StaticLock) logger = new LoggerHookChain();
    }

    // These methods log messages at various priorities using the global logger.

    public static void Debug(Type c, string s) { lock (StaticLock) logger.Log(c, s, LogLevel.DEBUG); }
    public static void Debug(Type c, string s, Exception t) { lock (StaticLock) logger.Log(c, s, t, LogLevel.DEBUG); }
    public static void Debug(object o, string s) { lock (StaticLock) logger.Log(o, s, LogLevel.DEBUG); }
    public static void Debug(object o, string s, Exception t) { lock (StaticLock) logger.Log(o, s, t, LogLevel.DEBUG); }

    public static void Error(Type c, string s) { lock (StaticLock) logger.Log(c, s, LogLevel.ERROR); }
    public static void Error(Type c, string s, Exception t) { lock (StaticLock) logger.Log(c, s, t, LogLevel.ERROR); }
    public static void Error(object o, string s) { lock (StaticLock) logger.Log(o, s, LogLevel.ERROR); }
    public static void Error(object o, string s, Exception e) { lock (StaticLock) logger.Log(o, s, e, LogLevel.ERROR); }

    public static void Minor(Type c, string s) { lock (StaticLock) logger.Log(c, s, LogLevel.MINOR); }
    public static void Minor(object o, string s) { lock (StaticLock) logger.Log(o, s, LogLevel.MINOR); }
    public static void Minor(object o, string s, Exception t) { lock (StaticLock) logger.Log(o, s, t, LogLevel.MINOR); }
    public static void Minor(Type c, string s, Exception t) { lock (StaticLock) logger.Log(c, s, t, LogLevel.MINOR); }

    public static void Normal(object o, string s) { lock (StaticLock) logger.Log(o, s, LogLevel.NORMAL); }
    public static void Normal(object o, string s, Exception t) { lock (StaticLock) logger.Log(o, s, t, LogLevel.NORMAL); }
    public static void Normal(Type c, string s) { lock (StaticLock) logger.Log(c, s, LogLevel.NORMAL); }
    public static void Normal(Type c, string s, Exception t) { lock (StaticLock) logger.Log(c, s, t, LogLevel.NORMAL); }

    public static void Warning(Type c, string s) { lock (StaticLock) logger.Log(c, s, LogLevel.WARNING); }
    public static void Warning(Type c, string s, Exception t) { lock (StaticLock) logger.Log(c, s, t, LogLevel.WARNING); }
    public static void Warning(object o, string s) { lock (StaticLock) logger.Log(o, s, LogLevel.WARNING); }
    public static void Warning(object o, string s, Exception e) { lock (StaticLock) logger.Log(o, s, e, LogLevel.WARNING); }

    public static void LogStatic(object o, string s, LogLevel prio) { lock (StaticLock) logger.Log(o, s, prio); }
    public static void LogStatic(object o, string s, Exception e, LogLevel prio) { lock (StaticLock) logger.Log(o, s, e, prio); }
    [Obsolete] public static void LogStatic(object o, string s, int prio) => LogStatic(o, s, LogLevelExtensions.FromOrdinal(prio));

    /// <summary>Log a message.</summary>
    /// <param name="o">The object where this message was generated.</param>
    /// <param name="source">The type where this message was generated.</param>
    /// <param name="message">A clear and verbose message describing the event.</param>
    /// <param name="e">Logs this exception with the message.</param>
    /// <param name="priority">The priority of the mesage.</param>
    public abstract void Log(object o, Type source, string message, Exception e, LogLevel priority);

    [Obsolete] public void Log(object o, Type source, string message, Exception e, int priority) =>
        Log(o, source, message, e, LogLevelExtensions.FromOrdinal(priority));

    public abstract void Log(object source, string message, LogLevel priority);
    [Obsolete] public void Log(object source, string message, int priority) => Log(source, message, LogLevelExtensions.FromOrdinal(priority));

    public abstract void Log(object o, string message, Exception e, LogLevel priority);
    [Obsolete] public void Log(object o, string message, Exception e, int priority) => Log(o, message, e, LogLevelExtensions.FromOrdinal(priority));

    public abstract void Log(Type c, string message, LogLevel priority);
    [Obsolete] public void Log(Type c, string message, int priority) => Log(c, message, LogLevelExtensions.FromOrdinal(priority));

    public abstract void Log(Type c, string message, Exception e, LogLevel priority);
    [Obsolete] public void Log(Type c, string message, Exception e, int priority) => Log(c, message, e, LogLevelExtensions.FromOrdinal(priority));

    /// <summary>Would a message of this priority from this type be logged?</summary>
    public abstract bool InstanceShouldLog(LogLevel priority, Type c);
    [Obsolete] public bool InstanceShouldLog(int priority, Type c) => InstanceShouldLog(LogLevelExtensions.FromOrdinal(priority), c);

    public static bool ShouldLog(LogLevel priority, Type c) => logger.InstanceShouldLog(priority, c);
    [Obsolete] public static bool ShouldLog(int priority, Type c) => ShouldLog(LogLevelExtensions.FromOrdinal(priority), c);

    public static bool ShouldLog(LogLevel priority, object o) =>
        o is Type t ? ShouldLog(priority, t) : ShouldLog(priority, o.GetType());
    [Obsolete] public static bool ShouldLog(int priority, object o) => ShouldLog(LogLevelExtensions.FromOrdinal(priority), o);

    public abstract bool InstanceShouldLog(LogLevel prio, object o);
    [Obsolete] public bool InstanceShouldLog(int prio, object o) => InstanceShouldLog(LogLevelExtensions.FromOrdinal(prio), o);

    /// <summary>Changes the priority threshold.</summary>
    public abstract void SetThreshold(LogLevel thresh);
    [Obsolete] public void SetThreshold(int thresh) => SetThreshold(LogLevelExtensions.FromOrdinal(thresh));

    /// <summary>Changes the priority threshold from its symbolic name ("NORMAL", "MINOR", ...).</summary>
    public abstract void SetThreshold(string symbolicThreshold);

    /// <summary>The current threshold.</summary>
    public abstract LogLevel GetThresholdNew();
    [Obsolete] public int GetThreshold() => (int)GetThresholdNew();

    public abstract void SetDetailedThresholds(string details);

    /// <summary>
    /// Register a LogThresholdCallback; it is invoked immediately and then every time
    /// the threshold changes.
    /// </summary>
    public static void RegisterLogThresholdCallback(LogThresholdCallback ltc) => logger.InstanceRegisterLogThresholdCallback(ltc);

    public abstract void InstanceRegisterLogThresholdCallback(LogThresholdCallback ltc);

    public static void UnregisterLogThresholdCallback(LogThresholdCallback ltc) => logger.InstanceUnregisterLogThresholdCallback(ltc);

    public abstract void InstanceUnregisterLogThresholdCallback(LogThresholdCallback ltc);

    /// <summary>
    /// Registers a type whose static <c>logMINOR</c> and/or <c>logDEBUG</c> boolean fields
    /// should be kept up to date with the current thresholds (set via reflection).
    /// </summary>
    public static void RegisterClass(Type clazz)
    {
        var weak = new WeakReference<Type>(clazz);
        LogThresholdCallback ltc = null;
        ltc = new LogThresholdCallback(() =>
        {
            if (!weak.TryGetTarget(out var type))
            {
                UnregisterLogThresholdCallback(ltc);
                return;
            }
            bool done = false;
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            try
            {
                var f = type.GetField("logMINOR", flags);
                if (f != null && f.FieldType == typeof(bool))
                {
                    f.SetValue(null, ShouldLog(LogLevel.MINOR, type));
                    done = true;
                }
            }
            catch (Exception) { }
            try
            {
                var f = type.GetField("logDEBUG", flags);
                if (f != null && f.FieldType == typeof(bool))
                {
                    f.SetValue(null, ShouldLog(LogLevel.DEBUG, type));
                    done = true;
                }
            }
            catch (Exception) { }
            if (!done) Error(ltc, "No log level field for " + type);
        });
        RegisterLogThresholdCallback(ltc);
    }

    /// <summary>Add a logger hook to the global logger hook chain.</summary>
    public static void GlobalAddHook(LoggerHook logger2)
    {
        lock (StaticLock)
        {
            if (logger is VoidLogger) SetupChain();
            ((LoggerHookChain)logger).AddHook(logger2);
        }
    }

    public static void GlobalSetThreshold(LogLevel i)
    {
        lock (StaticLock) logger.SetThreshold(i);
    }

    [Obsolete] public static void GlobalSetThreshold(int i) => GlobalSetThreshold(LogLevelExtensions.FromOrdinal(i));

    public static LogLevel GlobalGetThresholdNew()
    {
        lock (StaticLock) return logger.GetThresholdNew();
    }

    [Obsolete] public static int GlobalGetThreshold() => (int)GlobalGetThresholdNew();

    public static void GlobalRemoveHook(LoggerHook hook)
    {
        lock (StaticLock)
        {
            if (logger is LoggerHookChain chain) chain.RemoveHook(hook);
            else Console.Error.WriteLine("Cannot remove hook: " + hook + " global logger is " + logger);
        }
    }

    public static void DestroyChainIfEmpty()
    {
        lock (StaticLock)
        {
            if (logger is VoidLogger) return;
            if (logger is LoggerHookChain chain && chain.GetHooks().Length == 0) logger = new VoidLogger();
        }
    }

    public static LoggerHookChain GetChain()
    {
        lock (StaticLock)
        {
            if (logger is LoggerHookChain chain) return chain;
            Logger oldLogger = logger;
            if (oldLogger is not VoidLogger && oldLogger is not LoggerHook)
                throw new InvalidOperationException("The old logger is not a VoidLogger and is not a LoggerHook either!");
            SetupChain();
            if (oldLogger is not VoidLogger) ((LoggerHookChain)logger).AddHook((LoggerHook)oldLogger);
            return (LoggerHookChain)logger;
        }
    }
}

/// <summary>Log levels, in increasing order of severity. Ordinals match the Java enum.</summary>
public enum LogLevel
{
    /// <summary>For enabling ALL logging. Do not use as log level for actual log messages.</summary>
    MINIMAL,
    DEBUG,
    MINOR,
    NORMAL,
    WARNING,
    ERROR,
    /// <summary>For disabling logging completely. Do not use as log level for actual log messages.</summary>
    NONE,
}

public static class LogLevelExtensions
{
    public static bool MatchesThreshold(this LogLevel level, LogLevel threshold) => level >= threshold;

    [Obsolete]
    public static LogLevel FromOrdinal(int ordinal)
    {
        if (ordinal < 0 || ordinal > (int)LogLevel.NONE) throw new InvalidOperationException("Invalid ordinal: " + ordinal);
        return (LogLevel)ordinal;
    }

    /// <summary>LogLevel.valueOf(String): exact (case-sensitive) name match, as in Java.</summary>
    public static LogLevel ValueOf(string name)
    {
        if (name != null && Enum.TryParse<LogLevel>(name, ignoreCase: false, out var l) && Enum.IsDefined(l) &&
            !char.IsDigit(name[0]) && name[0] != '-')
            return l;
        throw new ArgumentException("No enum constant LogLevel." + name);
    }
}
