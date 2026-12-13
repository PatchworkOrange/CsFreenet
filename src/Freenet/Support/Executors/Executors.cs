using System.Runtime.InteropServices;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.IO;

namespace Freenet.Support;

/// <summary>Runs jobs on other threads. Converted from freenet.support.Executor.</summary>
public interface IExecutor
{
    void Execute(IRunnable job);

    void Execute(IRunnable job, string jobName);

    /// <param name="fromTicker">True if called from the ticker thread (which must never be blocked).</param>
    void Execute(IRunnable job, string jobName, bool fromTicker);

    /// <summary>Number of idle threads, by priority (index = priority - 1).</summary>
    int[] WaitingThreads();

    /// <summary>Number of busy threads, by priority (index = priority - 1).</summary>
    int[] RunningThreads();

    int GetWaitingThreadsCount();
}

/// <summary>Converted from freenet.support.ExecutorIdleCallback.</summary>
public interface IExecutorIdleCallback
{
    void OnIdle();
}

/// <summary>Schedules jobs to run later. Converted from freenet.support.Ticker.</summary>
public interface ITicker
{
    void QueueTimedJob(IRunnable job, long offset);

    /// <param name="runOnTickerAnyway">Queue on the ticker even if offset is 0 (instead of executing directly).</param>
    /// <param name="noDupes">Don't queue if the same job is already queued at or before this time.</param>
    void QueueTimedJob(IRunnable job, string name, long offset, bool runOnTickerAnyway, bool noDupes);

    IExecutor GetExecutor();

    void RemoveQueuedJob(IRunnable job);

    void QueueTimedJobAbsolute(IRunnable runner, string name, long time, bool runOnTickerAnyway, bool noDupes);
}

/// <summary>Receives the duration of each database job (implemented by NodeStats).</summary>
public interface IDatabaseJobStats
{
    void ReportDatabaseJob(string job, long durationMillis);
}

/// <summary>Formats byte counts ("1.23 MiB"). Converted from freenet.support.SizeUtil.</summary>
public static class SizeUtil
{
    public static readonly string[] suffixes = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB", "ZiB", "YiB"];

    public static string FormatSize(long bytes) => FormatSize(bytes, false);

    public static string FormatSizeWithoutSpace(long bytes)
    {
        string[] result = _formatSize(bytes);
        return result[0] + result[1];
    }

    public static string FormatSize(long bytes, bool useNonBreakingSpace)
    {
        string[] result = _formatSize(bytes);
        return result[0] + (useNonBreakingSpace ? " " : " ") + result[1];
    }

    public static string[] _formatSize(long bytes)
    {
        long s = 1;
        int i;
        bool negative = bytes < 0;
        if (negative) bytes *= -1;
        for (i = 0; i < suffixes.Length; i++)
        {
            if (s > long.MaxValue / 1024) break;
            if (s * 1024 > bytes) break;
            s *= 1024;
        }
        if (s == 1) // Bytes? Then we don't need real numbers with a comma
            return [(negative ? "-" : "") + bytes, suffixes[0]];
        double mantissa = (double)bytes / s;
        string o = Java.DoubleToString(mantissa);
        if (o.IndexOf('.') == 3) o = o[..3];
        else if (o.IndexOf('.') > -1 && o.IndexOf('E') == -1 && o.Length > 4) o = o[..4];
        if (negative) o = "-" + o;
        if (i < suffixes.Length) // handle the case where the mantissa is Infinity
            return [o, suffixes[i]];
        return [o, ""];
    }
}
