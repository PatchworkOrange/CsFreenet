using Freenet.Compat;
using Freenet.Support;

namespace Freenet.Node;

/// <summary>Central spot for stuff related to the versioning of the codebase. Converted from freenet.node.Version.</summary>
public static class Version
{
    /// <summary>FReenet Reference Daemon.</summary>
    public const string nodeName = "Fred";

    /// <summary>The current tree version. FIXME: This is part of the node compatibility computations.</summary>
    public const string nodeVersion = "0.7";

    /// <summary>The version for publicity purposes i.e. the version of the node that has been released.</summary>
    public const string publicVersion = "0.7.5";

    /// <summary>The protocol version supported.</summary>
    public const string protocolVersion = "1.0";

    /// <summary>The build number of the current revision.</summary>
    private const int buildNumberValue = 1507;

    /// <summary>Oldest build of fred we will talk to *after* the transition date.</summary>
    private const int lastGoodBuildValue = 1475;

    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static Version()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(Version));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(Version));
        }));
    }

    public static int BuildNumber() => buildNumberValue;

    public static string PublicVersion() => publicVersion;

    /// <summary>Analogous to <see cref="BuildNumber"/> but for the last-good transition.</summary>
    [Obsolete]
    public static long TransitionTime() => 0;

    public static int LastGoodBuild() => lastGoodBuildValue;

    /// <summary>The highest reported build of fred.</summary>
    private static int highestSeenBuild = buildNumberValue;

    /// <summary>The current stable tree version.</summary>
    public const string stableNodeVersion = "0.7";

    /// <summary>The stable protocol version supported.</summary>
    public const string stableProtocolVersion = "STABLE-0.7";

    /// <summary>Oldest stable build of Fred we will talk to.</summary>
    public const int lastGoodStableBuild = 1;

    /// <summary>Revision number of Version.java as read from CVS (replaced at build time).</summary>
    public const string cvsRevision = "@custom@";

    public static string CvsRevision() => cvsRevision;

    /// <returns>The node's version designators as an array.</returns>
    public static string[] GetVersion() => [nodeName, nodeVersion, protocolVersion, buildNumberValue.ToString()];

    public static string[] GetLastGoodVersion() => [nodeName, nodeVersion, protocolVersion, LastGoodBuild().ToString()];

    /// <returns>The version string, e.g. "Fred,0.7,1.0,1507".</returns>
    public static string GetVersionString() => Fields.CommaList(GetVersion());

    /// <returns>The last good version string.</returns>
    public static string GetLastGoodVersionString() => Fields.CommaList(GetLastGoodVersion());

    private static bool GoodProtocol(string prot) => prot == protocolVersion;

    /// <returns>True if requests should be accepted from nodes brandishing this version string.</returns>
    public static bool CheckGoodVersion(string version)
    {
        if (version == null)
        {
            Logger.Error(typeof(Version), "version == null!", new Exception("error"));
            return false;
        }
        string[] v = Fields.CommaList(version);
        if (v.Length < 3 || !GoodProtocol(v[2])) return false;
        if (SameVersion(v))
        {
            try
            {
                int build = Java.ParseInt(v[3]);
                int req = LastGoodBuild();
                if (build < req)
                {
                    if (logDEBUG) Logger.Debug(typeof(Version), "Not accepting unstable from version: " + version + "(lastGoodBuild=" + req + ')');
                    return false;
                }
            }
            catch (FormatException e)
            {
                if (logMINOR) Logger.Minor(typeof(Version), "Not accepting (" + e + ") from " + version);
                return false;
            }
        }
        if (StableVersion(v))
        {
            try
            {
                int build = Java.ParseInt(v[3]);
                if (build < lastGoodStableBuild)
                {
                    if (logDEBUG) Logger.Debug(typeof(Version), "Not accepting stable from version" + version + "(lastGoodStableBuild=" + lastGoodStableBuild + ')');
                    return false;
                }
            }
            catch (FormatException e)
            {
                Logger.Minor(typeof(Version), "Not accepting (" + e + ") from " + version);
                return false;
            }
        }
        if (logDEBUG) Logger.Minor(typeof(Version), "Accepting: " + version);
        return true;
    }

    /// <returns>True if requests should be accepted from nodes brandishing this version string, given an arbitrary lastGoodVersion.</returns>
    public static bool CheckArbitraryGoodVersion(string version, string lastGoodVersion)
    {
        if (version == null)
        {
            Logger.Error(typeof(Version), "version == null!", new Exception("error"));
            return false;
        }
        if (lastGoodVersion == null)
        {
            Logger.Error(typeof(Version), "lastGoodVersion == null!", new Exception("error"));
            return false;
        }
        string[] v = Fields.CommaList(version);
        string[] lgv = Fields.CommaList(lastGoodVersion);
        if (v == null || v.Length < 3 || !GoodProtocol(v[2])) return false;
        if (lgv == null || lgv.Length < 3 || !GoodProtocol(lgv[2])) return false;
        if (SameArbitraryVersion(v, lgv))
        {
            try
            {
                int build = Java.ParseInt(v[3]);
                int minBuild = Java.ParseInt(lgv[3]);
                if (build < minBuild)
                {
                    if (logDEBUG) Logger.Debug(typeof(Version), "Not accepting unstable from version: " + version + "(lastGoodVersion=" + lastGoodVersion + ')');
                    return false;
                }
            }
            catch (FormatException e)
            {
                if (logMINOR) Logger.Minor(typeof(Version), "Not accepting (" + e + ") from " + version + " and/or " + lastGoodVersion);
                return false;
            }
        }
        if (StableVersion(v))
        {
            try
            {
                int build = Java.ParseInt(v[3]);
                if (build < lastGoodStableBuild)
                {
                    if (logDEBUG) Logger.Debug(typeof(Version), "Not accepting stable from version" + version + "(lastGoodStableBuild=" + lastGoodStableBuild + ')');
                    return false;
                }
            }
            catch (FormatException e)
            {
                Logger.Minor(typeof(Version), "Not accepting (" + e + ") from " + version);
                return false;
            }
        }
        if (logDEBUG) Logger.Minor(typeof(Version), "Accepting: " + version);
        return true;
    }

    /// <returns>String explaining why a version string is rejected, or null if it is acceptable.</returns>
    public static string ExplainBadVersion(string version)
    {
        string[] v = Fields.CommaList(version);
        if (v.Length < 3 || !GoodProtocol(v[2])) return "Required protocol version is " + protocolVersion;
        if (SameVersion(v))
        {
            try
            {
                int build = Java.ParseInt(v[3]);
                int req = LastGoodBuild();
                if (build < req) return "Build older than last good build " + req;
            }
            catch (FormatException)
            {
                return "Build number not numeric.";
            }
        }
        if (StableVersion(v))
        {
            try
            {
                int build = Java.ParseInt(v[3]);
                if (build < lastGoodStableBuild) return "Build older than last good stable build " + lastGoodStableBuild;
            }
            catch (FormatException)
            {
                return "Build number not numeric.";
            }
        }
        return null;
    }

    /// <returns>The build number (not the version string) of an arbitrary version string.</returns>
    public static int GetArbitraryBuildNumber(string version)
    {
        if (version == null)
        {
            Logger.Error(typeof(Version), "version == null!", new Exception("error"));
            throw new VersionParseException("version == null");
        }
        string[] v = Fields.CommaList(version);
        if (v.Length < 3 || !GoodProtocol(v[2])) throw new VersionParseException("not long enough or bad protocol: " + version);
        try
        {
            return Java.ParseInt(v[3]);
        }
        catch (FormatException e)
        {
            throw new VersionParseException("Got NumberFormatException on " + v[3] + " : " + e + " for " + version, e);
        }
        catch (IndexOutOfRangeException e)
        {
            // Java would throw ArrayIndexOutOfBoundsException here; keep it an exception of the same nature.
            throw new IndexOutOfRangeException(e.Message, e);
        }
    }

    public static int GetArbitraryBuildNumber(string version, int defaultValue)
    {
        try
        {
            return GetArbitraryBuildNumber(version);
        }
        catch (VersionParseException)
        {
            return defaultValue;
        }
    }

    /// <summary>Update static variable highestSeenBuild anytime we encounter a new node with a higher version than we've seen before.</summary>
    public static void SeenVersion(string version)
    {
        string[] v = Fields.CommaList(version);
        if (v == null || v.Length < 3) return; // bad, but that will be discovered elsewhere
        if (SameVersion(v))
        {
            int buildNo;
            try
            {
                buildNo = Java.ParseInt(v[3]);
            }
            catch (FormatException)
            {
                return;
            }
            if (buildNo > highestSeenBuild)
            {
                if (logMINOR) Logger.Minor(typeof(Version), "New highest seen build: " + buildNo);
                highestSeenBuild = buildNo;
            }
        }
    }

    public static int GetHighestSeenBuild() => highestSeenBuild;

    /// <returns>True if the string describes the same node version as ours. Note that the build number may be different, and is ignored.</returns>
    public static bool SameVersion(string[] v) => v[0] == nodeName && v[1] == nodeVersion && v.Length >= 4;

    /// <returns>True if the string describes the same node version as the other version string.</returns>
    public static bool SameArbitraryVersion(string[] v, string[] lgv) =>
        v[0] == lgv[0] && v[1] == lgv[1] && v.Length >= 4 && lgv.Length >= 4;

    /// <returns>True if the string describes a stable node version.</returns>
    private static bool StableVersion(string[] v) => v[0] == nodeName && v[1] == stableNodeVersion && v.Length >= 4;
}

/// <summary>Converted from freenet.node.VersionParseException.</summary>
public class VersionParseException : Exception
{
    public VersionParseException(string msg) : base(msg) { }
    public VersionParseException(string msg, Exception cause) : base(msg, cause) { }
}

/// <summary>Converted from freenet.node.FSParseException.</summary>
public class FSParseException : Exception
{
    public FSParseException(Exception e) : base(e?.ToString(), e) { }
    public FSParseException(string msg) : base(msg) { }
    public FSParseException(string msg, FormatException e) : base(msg + " : " + e, e) { }
}

/// <summary>
/// Converted from freenet.node.SemiOrderedShutdownHook. Runs "early" jobs, waits for them,
/// then runs "late" jobs, on process exit (ProcessExit / Ctrl+C) instead of a JVM shutdown hook.
/// Jobs are unstarted threads, exactly as in Java.
/// </summary>
public sealed class SemiOrderedShutdownHook
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(100);
    private readonly List<Thread> earlyJobs = new();
    private readonly List<Thread> lateJobs = new();
    private int ran;

    public static readonly SemiOrderedShutdownHook singleton = new();

    static SemiOrderedShutdownHook()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => singleton.Run();
        Console.CancelKeyPress += (_, _) => singleton.Run();
    }

    public static SemiOrderedShutdownHook Get() => singleton;

    private SemiOrderedShutdownHook() { }

    public void AddEarlyJob(Thread r)
    {
        lock (this) earlyJobs.Add(r);
    }

    public void AddLateJob(Thread r)
    {
        lock (this) lateJobs.Add(r);
    }

    /// <summary>Java subclasses of Thread (NativeThread / JavaThread): run on shutdown like the others.</summary>
    public void AddEarlyJob(Freenet.Support.IO.NativeThread t) => AddEarlyJob(t.GetThread());

    public void AddLateJob(Freenet.Support.IO.NativeThread t) => AddLateJob(t.GetThread());

    public void AddEarlyJob(Freenet.Compat.JavaThread t) => AddEarlyJob(t.UnderlyingThread);

    public void AddLateJob(Freenet.Compat.JavaThread t) => AddLateJob(t.UnderlyingThread);

    /// <summary>Convenience overload: wraps an action in an unstarted background thread.</summary>
    public void AddEarlyJob(Action a, string name = null) => AddEarlyJob(new Thread(() => a()) { IsBackground = true, Name = name });

    /// <summary>Convenience overload: wraps an action in an unstarted background thread.</summary>
    public void AddLateJob(Action a, string name = null) => AddLateJob(new Thread(() => a()) { IsBackground = true, Name = name });

    public void Run()
    {
        if (Interlocked.Exchange(ref ran, 1) != 0) return;
        Console.Error.WriteLine("Shutting down...");
        // First run early jobs, all at once, and wait for them to all complete.
        Thread[] early;
        lock (this) early = earlyJobs.ToArray();
        foreach (var r in early) TryStart(r);
        foreach (var r in early) TryJoin(r);
        // Then run late jobs, all at once, and wait for them to all complete (JVM will exit when we return).
        Thread[] late;
        lock (this) late = lateJobs.ToArray();
        foreach (var r in late) TryStart(r);
        foreach (var r in late) TryJoin(r);
    }

    private static void TryStart(Thread t)
    {
        try { t.Start(); } catch (ThreadStateException) { }
    }

    private static void TryJoin(Thread t)
    {
        try { t.Join(Timeout); } catch (ThreadStateException) { } catch (ThreadInterruptedException) { }
    }
}
