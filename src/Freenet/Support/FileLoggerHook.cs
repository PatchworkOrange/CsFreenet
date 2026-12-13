using System.Globalization;
using System.IO.Compression;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.IO;

namespace Freenet.Support;

/// <summary>
/// Converted from freenet.support.FileLoggerHook: a logger hook that writes to a stream or to
/// rotated, gzipped log files ("freenet-BUILD-yyyy-MM-dd-HH[-mm].log.gz"), with a background
/// writer thread and a bounded in-memory queue.
/// </summary>
public class FileLoggerHook : LoggerHook, IDisposable
{
    /// <summary>Verbosity types.</summary>
    public const int DATE = 1, CLASS = 2, HASHCODE = 3, THREAD = 4, PRIORITY = 5, MESSAGE = 6, UNAME = 7;

    /// <summary>Log rotation intervals (Java used java.util.Calendar field constants).</summary>
    protected enum Interval
    {
        MINUTE,
        HOUR,
        DAY_OF_MONTH,
        WEEK_OF_YEAR,
        MONTH,
        YEAR,
    }

    private volatile bool closed;
    private bool closedFinished;
    protected Interval INTERVAL = Interval.MINUTE;
    protected int INTERVAL_MULTIPLIER = 5;

    private static readonly Encoding ENCODING = Java.Utf8;

    private static volatile bool logMINOR;

    static FileLoggerHook()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(FileLoggerHook))));
    }

    /// <summary>Name of the local host (called uname in Unix-like operating systems).</summary>
    private static string uname = "unknown";

    internal static void GetUName()
    {
        lock (typeof(FileLoggerHook))
        {
            if (uname != "unknown") return;
            Console.WriteLine("Getting uname for logging");
            try
            {
                string host = System.Net.Dns.GetHostName();
                if (!string.IsNullOrEmpty(host)) uname = host.Split('.')[0];
            }
            catch (Exception)
            {
                // Ignored.
            }
        }
    }

    private JavaDateFormat df;
    private int[] fmt;
    private string[] str;

    /// <summary>Stream to write data to (compressed if rotate is on).</summary>
    protected Stream logStream;

    /// <summary>Other stream to write data to (may be null).</summary>
    protected Stream altLogStream;

    protected readonly bool logOverwrite;

    /// <summary>Base filename for rotating logs.</summary>
    protected string baseFilename;

    protected string latestFile;
    protected string previousFile;

    /// <summary>Flag to indicate if std. out should be redirected to log.</summary>
    protected bool redirectStdOut;

    /// <summary>Flag to indicate if std. err should be redirected to log.</summary>
    protected bool redirectStdErr;

    protected readonly int MAX_LIST_SIZE;
    protected long MAX_LIST_BYTES = 10 * (1 << 20);
    protected long LIST_WRITE_THRESHOLD;

    /// <summary>Something wierd happens when the disk gets full, also we don't want to block. So run the actual write on another thread.</summary>
    protected readonly Queue<byte[]> list;
    protected long listBytes;

    internal long maxOldLogfilesDiskUsage;
    protected readonly LinkedList<OldLogFile> logFiles = new();
    private long oldLogFilesDiskSpaceUsage;

    protected sealed class OldLogFile
    {
        public OldLogFile(string currentFilename, long startTime, long endTime, long length)
        {
            filename = currentFilename;
            start = startTime;
            end = endTime;
            size = length;
        }

        internal readonly string filename;
        internal readonly long start; // inclusive
        internal readonly long end; // exclusive
        internal readonly long size;
    }

    public void SetMaxListBytes(long len)
    {
        lock (list)
        {
            MAX_LIST_BYTES = len;
            LIST_WRITE_THRESHOLD = MAX_LIST_BYTES / 4;
        }
    }

    /// <summary>Set the rotation interval, e.g. "HOUR", "5MINUTES", "2DAYS".</summary>
    public void SetInterval(string intervalName)
    {
        var sb = new StringBuilder(intervalName.Length);
        foreach (char c in intervalName)
        {
            if (!char.IsDigit(c)) break;
            sb.Append(c);
        }
        if (sb.Length > 0)
        {
            string prefix = sb.ToString();
            intervalName = intervalName.Substring(prefix.Length);
            INTERVAL_MULTIPLIER = Java.ParseInt(prefix);
        }
        else
        {
            INTERVAL_MULTIPLIER = 1;
        }
        if (intervalName.EndsWith('S')) intervalName = intervalName.Substring(0, intervalName.Length - 1);
        INTERVAL = intervalName.ToUpperInvariant() switch
        {
            "MINUTE" => Interval.MINUTE,
            "HOUR" => Interval.HOUR,
            "DAY" => Interval.DAY_OF_MONTH,
            "WEEK" => Interval.WEEK_OF_YEAR,
            "MONTH" => Interval.MONTH,
            "YEAR" => Interval.YEAR,
            _ => throw new IntervalParseException("invalid interval " + intervalName),
        };
        Console.WriteLine("Set interval to " + INTERVAL + " and multiplier to " + INTERVAL_MULTIPLIER);
    }

    public class IntervalParseException : Exception
    {
        public IntervalParseException(string @string) : base(@string) { }
    }

    /// <summary>The extra parameter int digit is to be used for creating a logfile name when a log exists already with the same date.</summary>
    protected string GetHourLogName(DateTime c, int digit, bool compressed)
    {
        var buf = new StringBuilder(50);
        buf.Append(baseFilename).Append('-');
        buf.Append(Freenet.Node.Version.BuildNumber());
        buf.Append('-');
        buf.Append(c.Year.ToString(CultureInfo.InvariantCulture)).Append('-');
        Pad2Digits(buf, c.Month);
        buf.Append('-');
        Pad2Digits(buf, c.Day);
        buf.Append('-');
        Pad2Digits(buf, c.Hour);
        if (INTERVAL == Interval.MINUTE)
        {
            buf.Append('-');
            Pad2Digits(buf, c.Minute);
        }
        if (digit > 0)
        {
            buf.Append('-');
            buf.Append(digit);
        }
        buf.Append(".log");
        if (compressed) buf.Append(".gz");
        return buf.ToString();
    }

    private static StringBuilder Pad2Digits(StringBuilder buf, int x)
    {
        string s = x.ToString(CultureInfo.InvariantCulture);
        if (s.Length == 1) buf.Append('0');
        buf.Append(s);
        return buf;
    }

    // Unless we are writing flat out, everything will hit disk within this period.
    private long flushTime = 1000; // Default is 1 second. Will be set by setMaxBacklogNotBusy().

    /// <summary>Truncate a local time to the start of the current rotation period.</summary>
    private DateTime PeriodStart(DateTime now)
    {
        var gc = INTERVAL switch
        {
            Interval.YEAR => new DateTime(now.Year, 1, 1, 0, 0, 0, DateTimeKind.Local),
            Interval.MONTH => new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Local),
            Interval.WEEK_OF_YEAR => now.Date.AddDays(-(int)now.DayOfWeek),
            Interval.DAY_OF_MONTH => now.Date,
            Interval.HOUR => new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Local),
            _ => new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Local),
        };
        if (INTERVAL_MULTIPLIER > 1)
        {
            int m = INTERVAL_MULTIPLIER;
            gc = INTERVAL switch
            {
                Interval.MINUTE => gc.AddMinutes(-(gc.Minute % m)),
                Interval.HOUR => gc.AddHours(-(gc.Hour % m)),
                Interval.DAY_OF_MONTH => gc.AddDays(-((gc.Day - 1) % m)),
                Interval.MONTH => gc.AddMonths(-((gc.Month - 1) % m)),
                Interval.YEAR => gc.AddYears(-(gc.Year % m)),
                _ => gc,
            };
        }
        return gc;
    }

    private DateTime AddInterval(DateTime gc) => INTERVAL switch
    {
        Interval.YEAR => gc.AddYears(INTERVAL_MULTIPLIER),
        Interval.MONTH => gc.AddMonths(INTERVAL_MULTIPLIER),
        Interval.WEEK_OF_YEAR => gc.AddDays(7 * INTERVAL_MULTIPLIER),
        Interval.DAY_OF_MONTH => gc.AddDays(INTERVAL_MULTIPLIER),
        Interval.HOUR => gc.AddHours(INTERVAL_MULTIPLIER),
        _ => gc.AddMinutes(INTERVAL_MULTIPLIER),
    };

    private static long ToMillis(DateTime local) => new DateTimeOffset(local).ToUnixTimeMilliseconds();

    private void WriterThreadRun()
    {
        string currentFilename = null;
        long lastTime = -1;
        long nextHour = -1;
        DateTime gc = default;
        if (baseFilename != null)
        {
            latestFile = baseFilename + "-latest.log";
            previousFile = baseFilename + "-previous.log";
            gc = PeriodStart(DateTime.Now);
            FindOldLogFiles(gc);
            currentFilename = GetHourLogName(gc, -1, true);
            lock (logFiles)
            {
                if (logFiles.Count > 0 && logFiles.Last!.Value.filename == currentFilename) logFiles.RemoveLast();
            }
            logStream = OpenNewLogFile(currentFilename, true);
            if (latestFile != null) altLogStream = OpenNewLogFile(latestFile, false);
            Console.Error.WriteLine("Created log files");
            long startTime = ToMillis(gc);
            if (logMINOR) Logger.Minor(this, "Start time: " + gc + " -> " + startTime);
            lastTime = startTime;
            gc = AddInterval(gc);
            nextHour = ToMillis(gc);
        }
        long timeWaitingForSync = -1;
        long flush;
        lock (this) flush = flushTime;
        while (true)
        {
            try
            {
                long thisTime = Java.CurrentTimeMillis();
                if (baseFilename != null)
                {
                    if (thisTime > nextHour || switchedBaseFilename)
                    {
                        currentFilename = RotateLog(currentFilename, lastTime, nextHour, gc);
                        gc = AddInterval(gc);
                        lastTime = nextHour;
                        nextHour = ToMillis(gc);
                        if (switchedBaseFilename)
                        {
                            lock (typeof(FileLoggerHook)) switchedBaseFilename = false;
                        }
                    }
                }
                bool died = false;
                bool timeoutFlush = false;
                byte[] o;
                lock (list)
                {
                    flush = flushTime;
                    long maxWait = timeWaitingForSync == -1 ? long.MaxValue : timeWaitingForSync + flush;
                    o = list.Count > 0 ? list.Dequeue() : null;
                    while (o == null)
                    {
                        if (closed)
                        {
                            died = true;
                            break;
                        }
                        try
                        {
                            if (thisTime < maxWait)
                            {
                                // Wait no more than 500ms since the CloserThread might be waiting for closedFinished.
                                Monitor.Wait(list, TimeSpan.FromMilliseconds(System.Math.Min(500L, maxWait - thisTime)));
                                thisTime = Java.CurrentTimeMillis();
                                if (listBytes < LIST_WRITE_THRESHOLD)
                                {
                                    // Don't write at all until the lower bytes threshold is exceeded, or the time threshold is.
                                    if (listBytes != 0 && maxWait == long.MaxValue) maxWait = thisTime + flush;
                                    if (closed) o = list.Count > 0 ? list.Dequeue() : null; // If closing, write stuff ASAP.
                                    else if (maxWait != long.MaxValue) continue;
                                }
                                else
                                {
                                    // Do NOT use list.poll(timeout) because it uses a separate lock.
                                    o = list.Count > 0 ? list.Dequeue() : null;
                                }
                            }
                        }
                        catch (ThreadInterruptedException)
                        {
                            // Ignored.
                        }
                        if (o == null)
                        {
                            if (timeWaitingForSync == -1)
                            {
                                timeWaitingForSync = thisTime;
                                maxWait = thisTime + flush;
                            }
                            if (thisTime >= maxWait)
                            {
                                timeoutFlush = true;
                                timeWaitingForSync = -1; // We have stuff to write, we are no longer waiting.
                                break;
                            }
                        }
                        else break;
                    }
                    if (o != null) listBytes -= o.Length + LINE_OVERHEAD;
                }
                if (timeoutFlush || died)
                {
                    // Flush to disk
                    MyWrite(logStream, null);
                    if (altLogStream != null) MyWrite(altLogStream, null);
                }
                if (died)
                {
                    try { logStream.Dispose(); }
                    catch (IOException e) { Console.Error.WriteLine("Failed to close log stream: " + e); }
                    if (altLogStream != null)
                    {
                        try { altLogStream.Dispose(); }
                        catch (IOException e) { Console.Error.WriteLine("Failed to close compressed log stream: " + e); }
                    }
                    lock (list)
                    {
                        closedFinished = true;
                        Monitor.PulseAll(list);
                    }
                    return;
                }
                if (o == null) continue;
                MyWrite(logStream, o);
                if (altLogStream != null) MyWrite(altLogStream, o);
            }
            catch (OutOfMemoryException e)
            {
                Console.Error.WriteLine(e.GetType());
                Console.Error.WriteLine(e.Message);
                Console.Error.WriteLine(e.StackTrace);
            }
            catch (Exception t)
            {
                Console.Error.WriteLine("FileLoggerHook log writer caught " + t);
                Console.Error.WriteLine(t.StackTrace);
            }
        }
    }

    private string RotateLog(string currentFilename, long lastTime, long nextHour, DateTime gc)
    {
        // Switch logs
        try
        {
            logStream.Flush();
            altLogStream?.Flush();
        }
        catch (IOException e)
        {
            Console.Error.WriteLine("Flushing on change caught " + e);
        }
        try
        {
            logStream.Dispose();
        }
        catch (IOException e)
        {
            Console.Error.WriteLine("Closing on change caught " + e);
        }
        long length = File.Exists(currentFilename) ? new FileInfo(currentFilename).Length : 0;
        var olf = new OldLogFile(currentFilename, lastTime, nextHour, length);
        lock (logFiles) logFiles.AddLast(olf);
        oldLogFilesDiskSpaceUsage += length;
        TrimOldLogFiles();
        // Rotate primary log stream
        currentFilename = GetHourLogName(gc, -1, true);
        logStream = OpenNewLogFile(currentFilename, true);
        if (latestFile != null)
        {
            try { altLogStream.Dispose(); }
            catch (IOException e) { Console.Error.WriteLine("Closing alt on change caught " + e); }
            if (previousFile != null && File.Exists(latestFile)) FileUtil.MoveTo(latestFile, previousFile);
            try { File.Delete(latestFile); } catch (Exception) { }
            altLogStream = OpenNewLogFile(latestFile, false);
        }
        return currentFilename;
    }

    private const int maxSleepTime = 60 * 1000;

    protected void MyWrite(Stream os, byte[] b)
    {
        long sleepTime = 1000;
        while (true)
        {
            bool thrown = false;
            try
            {
                if (b != null) os.Write(b, 0, b.Length);
                else os.Flush();
            }
            catch (IOException e)
            {
                Console.Error.WriteLine("Exception writing to log: " + e + ", sleeping " + sleepTime);
                thrown = true;
            }
            if (thrown)
            {
                try { Thread.Sleep((int)sleepTime); }
                catch (ThreadInterruptedException) { }
                sleepTime += sleepTime;
                if (sleepTime > maxSleepTime) sleepTime = maxSleepTime;
            }
            else return;
        }
    }

    protected Stream OpenNewLogFile(string filename, bool compress)
    {
        long sleepTime = 1000;
        while (true)
        {
            try
            {
                Stream o = new FileStream(filename, logOverwrite ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.Read);
                if (compress)
                {
                    o = new BufferedStream(o, 512 * 1024); // to file
                    o = new GZipStream(o, CompressionLevel.Optimal);
                    o = new BufferedStream(o, 65536); // to gzipper
                }
                else
                {
                    o = new BufferedStream(o, 512 * 1024);
                }
                o.Write(BOM, 0, BOM.Length);
                return o;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("Could not create FOS " + filename + ": " + e);
                Console.Error.WriteLine("Sleeping " + sleepTime / 1000 + " seconds");
                try { Thread.Sleep((int)sleepTime); }
                catch (ThreadInterruptedException) { }
                sleepTime += sleepTime;
            }
        }
    }

    private static readonly byte[] BOM = ENCODING.GetBytes("﻿");

    protected int runningCompressors;
    protected object runningCompressorsSync = new();

    /// <summary>Create a Logger to append to the given file. If the file does not exist it will be created.</summary>
    public FileLoggerHook(string filename, string fmt, string dfmt, string logRotateInterval, LogLevel threshold, bool assumeWorking,
        bool logOverwrite, long maxOldLogfilesDiskUsage, int maxListSize)
        : this(false, filename, fmt, dfmt, logRotateInterval, threshold, assumeWorking, logOverwrite, maxOldLogfilesDiskUsage, maxListSize) { }

    private readonly object trimOldLogFilesLock = new();

    public void TrimOldLogFiles()
    {
        lock (trimOldLogFilesLock)
        {
            while (oldLogFilesDiskSpaceUsage > maxOldLogfilesDiskUsage)
            {
                OldLogFile olf;
                lock (logFiles)
                {
                    if (logFiles.Count == 0)
                    {
                        Console.Error.WriteLine("ERROR: INCONSISTENT LOGGER TOTALS: Log file list is empty but still used " + oldLogFilesDiskSpaceUsage + " bytes!");
                    }
                    olf = logFiles.First!.Value;
                    logFiles.RemoveFirst();
                }
                try { File.Delete(olf.filename); } catch (Exception) { }
                oldLogFilesDiskSpaceUsage -= olf.size;
                if (logMINOR)
                    Logger.Minor(this, "Deleting " + olf.filename + " - saving " + olf.size + " bytes, disk usage now: " + oldLogFilesDiskSpaceUsage + " of " + maxOldLogfilesDiskUsage);
            }
        }
    }

    /// <summary>Initialize oldLogFiles.</summary>
    public void FindOldLogFiles(DateTime gc)
    {
        string currentFilename = GetHourLogName(gc, -1, true);
        Console.WriteLine("Finding old log files. New log file is " + currentFilename);
        int slashIndex = baseFilename.LastIndexOf(Path.DirectorySeparatorChar);
        string dir;
        string prefix;
        if (slashIndex == -1)
        {
            dir = Directory.GetCurrentDirectory();
            prefix = baseFilename.ToLowerInvariant();
        }
        else
        {
            dir = baseFilename.Substring(0, slashIndex);
            prefix = baseFilename.Substring(slashIndex + 1).ToLowerInvariant();
        }
        string[] files;
        try { files = Directory.GetFileSystemEntries(dir); }
        catch (Exception) { return; }
        Array.Sort(files, StringComparer.Ordinal);
        long lastStartTime = -1;
        string oldFile = null;
        if (File.Exists(latestFile)) FileUtil.MoveTo(latestFile, previousFile);

        foreach (string f in files)
        {
            string name = Path.GetFileName(f);
            if (name.ToLowerInvariant().StartsWith(prefix, StringComparison.Ordinal))
            {
                if (name == Path.GetFileName(previousFile) || name == Path.GetFileName(latestFile)) continue;
                if (!name.EndsWith(".log.gz", StringComparison.Ordinal))
                {
                    if (logMINOR) Logger.Minor(this, "Does not end in .log.gz: " + name);
                    try { File.Delete(f); } catch (Exception) { }
                    continue;
                }
                name = name.Substring(0, name.Length - ".log.gz".Length);
                name = name.Substring(prefix.Length);
                if (name.Length == 0 || name[0] != '-')
                {
                    if (logMINOR) Logger.Minor(this, "Deleting unrecognized: " + name + " (" + f + ')');
                    try { File.Delete(f); } catch (Exception) { }
                    continue;
                }
                name = name.Substring(1);
                string[] tokens = name.JavaSplit('-');
                var nums = new int[tokens.Length];
                bool bad = false;
                for (int j = 0; j < tokens.Length; j++)
                {
                    try
                    {
                        nums[j] = Java.ParseInt(tokens[j]);
                    }
                    catch (FormatException)
                    {
                        Logger.Normal(this, "Could not parse: " + tokens[j] + " into number from " + name);
                        // Broken file name.
                        try { File.Delete(f); } catch (Exception) { }
                        bad = true;
                    }
                }
                if (bad) continue;
                int year = nums.Length > 1 ? nums[1] : gc.Year;
                int month = nums.Length > 2 ? nums[2] : gc.Month;
                int day = nums.Length > 3 ? nums[3] : gc.Day;
                int hour = nums.Length > 4 ? nums[4] : gc.Hour;
                int minute = nums.Length > 5 ? nums[5] : gc.Minute;
                long startTime;
                try
                {
                    startTime = ToMillis(new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Local).AddMonths(month - 1).AddDays(day - 1).AddHours(hour).AddMinutes(minute));
                }
                catch (ArgumentOutOfRangeException)
                {
                    continue;
                }
                if (oldFile != null)
                {
                    long l = File.Exists(oldFile) ? new FileInfo(oldFile).Length : 0; // Java File.length(): 0 if missing
                    var olf = new OldLogFile(oldFile, lastStartTime, startTime, l);
                    lock (logFiles) logFiles.AddLast(olf);
                    lock (trimOldLogFilesLock) oldLogFilesDiskSpaceUsage += l;
                }
                lastStartTime = startTime;
                oldFile = f;
            }
            else
            {
                // Nothing to do with us
                Logger.Normal(this, "Unknown file: " + name + " in the log directory");
            }
        }
        if (currentFilename != null && File.Exists(currentFilename))
        {
            Console.WriteLine("Old log file exists for this time period: " + currentFilename);
            for (int a = 1; ; a++)
            {
                string numericSameDateFilename = GetHourLogName(gc, a, true);
                if (!File.Exists(numericSameDateFilename))
                {
                    Console.WriteLine("Renaming to: " + numericSameDateFilename);
                    FileUtil.MoveTo(currentFilename, numericSameDateFilename);
                    break;
                }
            }
        }
        if (oldFile != null)
        {
            long l = File.Exists(oldFile) ? new FileInfo(oldFile).Length : 0; // Java File.length(): 0 if missing
            var olf = new OldLogFile(oldFile, lastStartTime, Java.CurrentTimeMillis(), l);
            lock (logFiles) logFiles.AddLast(olf);
            lock (trimOldLogFilesLock) oldLogFilesDiskSpaceUsage += l;
        }
        TrimOldLogFiles();
    }

    public FileLoggerHook(string filename, string fmt, string dfmt, string threshold, string logRotateInterval, bool assumeWorking,
        bool logOverwrite, long maxOldLogFilesDiskUsage, int maxListSize)
        : this(filename, fmt, dfmt, logRotateInterval, ParseLevel(threshold), assumeWorking, logOverwrite, maxOldLogFilesDiskUsage, maxListSize) { }

    private static LogLevel ParseLevel(string threshold) => LogLevelExtensions.ValueOf(threshold.ToUpperInvariant());

    private void CheckStdStreams()
    {
        // Java checks System.out/err.checkError(); .NET console streams don't expose that, so detect redirected-and-broken streams by writing.
        try { Console.Out.Write(" \b"); Console.Out.Flush(); }
        catch (Exception) { redirectStdOut = true; }
        try { Console.Error.Write(" \b"); Console.Error.Flush(); }
        catch (Exception) { redirectStdErr = true; }
    }

    public FileLoggerHook(Stream os, string fmt, string dfmt, LogLevel threshold) : this(os, fmt, dfmt, threshold, true)
    {
        logStream = os;
    }

    public FileLoggerHook(Stream os, string fmt, string dfmt, string threshold) : this(os, fmt, dfmt, ParseLevel(threshold), true)
    {
        logStream = os;
    }

    /// <summary>Create a Logger to send log output to the given stream.</summary>
    public FileLoggerHook(Stream stream, string fmt, string dfmt, LogLevel threshold, bool overwrite)
        : this(fmt, dfmt, threshold, "HOUR", overwrite, -1, 10000)
    {
        logStream = stream;
    }

    public void Start()
    {
        if (redirectStdOut)
        {
            Console.SetOut(new StreamWriter(new OutputStreamLogger(LogLevel.NORMAL, "Stdout: ", "utf-8"), ENCODING) { AutoFlush = true });
            if (redirectStdErr)
                Console.SetError(new StreamWriter(new OutputStreamLogger(LogLevel.ERROR, "Stderr: ", "utf-8"), ENCODING) { AutoFlush = true });
        }
        var wt = new Thread(WriterThreadRun) { IsBackground = true, Name = "Log File Writer Thread" };
        var ct = new Thread(CloserThreadRun) { IsBackground = true, Name = "Log File Closer Thread" };
        SemiOrderedShutdownHook.Get().AddLateJob(ct);
        wt.Start();
    }

    public FileLoggerHook(bool rotate, string baseFilename, string fmt, string dfmt, string logRotateInterval, LogLevel threshold,
        bool assumeWorking, bool logOverwrite, long maxOldLogfilesDiskUsage, int maxListSize)
        : this(fmt, dfmt, threshold, logRotateInterval, logOverwrite, maxOldLogfilesDiskUsage, maxListSize)
    {
        if (!assumeWorking) CheckStdStreams();
        if (rotate)
        {
            this.baseFilename = baseFilename;
        }
        else
        {
            logStream = new BufferedStream(new FileStream(baseFilename, logOverwrite ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.Read), 65536);
        }
    }

    public FileLoggerHook(bool rotate, string baseFilename, string fmt, string dfmt, string threshold, string logRotateInterval,
        bool assumeWorking, bool logOverwrite, long maxOldLogFilesDiskUsage, int maxListSize)
        : this(rotate, baseFilename, fmt, dfmt, logRotateInterval, ParseLevel(threshold), assumeWorking, logOverwrite, maxOldLogFilesDiskUsage, maxListSize) { }

    private FileLoggerHook(string fmt, string dfmt, LogLevel threshold, string logRotateInterval, bool overwrite, long maxOldLogfilesDiskUsage, int maxListSize)
        : base(threshold)
    {
        this.maxOldLogfilesDiskUsage = maxOldLogfilesDiskUsage;
        logOverwrite = overwrite;
        SetInterval(logRotateInterval);
        MAX_LIST_SIZE = maxListSize;
        list = new Queue<byte[]>(System.Math.Min(MAX_LIST_SIZE, 1024));
        SetDateFormat(dfmt);
        SetLogFormat(fmt);
    }

    private void SetLogFormat(string fmt)
    {
        if (string.IsNullOrEmpty(fmt)) fmt = "d:c:h:t:p:m";
        var fmtVec = new List<int>();
        var strVec = new List<string>();
        var sb = new StringBuilder();
        bool comment = false;
        foreach (char fi in fmt)
        {
            int type = NumberOf(fi);
            if (type == UNAME) GetUName();
            if (!comment && type != 0)
            {
                if (sb.Length > 0)
                {
                    strVec.Add(sb.ToString());
                    fmtVec.Add(0);
                    sb = new StringBuilder();
                }
                fmtVec.Add(type);
            }
            else if (fi == '\\')
            {
                comment = true;
            }
            else
            {
                comment = false;
                sb.Append(fi);
            }
        }
        if (sb.Length > 0)
        {
            strVec.Add(sb.ToString());
            fmtVec.Add(0);
        }
        this.fmt = fmtVec.ToArray();
        str = strVec.ToArray();
    }

    private void SetDateFormat(string dfmt)
    {
        if (!string.IsNullOrEmpty(dfmt))
        {
            try
            {
                df = new JavaDateFormat(dfmt);
            }
            catch (Exception)
            {
                df = JavaDateFormat.DefaultDateTimeInstance();
            }
        }
        else
        {
            df = JavaDateFormat.DefaultDateTimeInstance();
        }
        df.TimeZone = TimeZoneInfo.Utc;
    }

    public override void Log(object o, Type c, string msg, Exception e, LogLevel priority)
    {
        if (!InstanceShouldLog(priority, c)) return;
        if (closed) return;
        var sb = new StringBuilder(e == null ? 512 : 1024);
        int sctr = 0;
        foreach (int f in fmt)
        {
            switch (f)
            {
                case 0:
                    sb.Append(str[sctr++]);
                    break;
                case DATE:
                    long now = Java.CurrentTimeMillis();
                    lock (this) sb.Append(df.Format(now));
                    break;
                case CLASS:
                    sb.Append(c == null ? "<none>" : c.FullName);
                    break;
                case HASHCODE:
                    sb.Append(o == null ? "<none>" : Java.IntToHexString(o.GetHashCode()));
                    break;
                case THREAD:
                    sb.Append(Thread.CurrentThread.Name ?? ("Thread-" + Environment.CurrentManagedThreadId));
                    break;
                case PRIORITY:
                    sb.Append(priority.ToString());
                    break;
                case MESSAGE:
                    sb.Append(msg);
                    break;
                case UNAME:
                    sb.Append(uname);
                    break;
            }
        }
        sb.Append('\n');

        // Write stacktrace if available
        for (int j = 0; j < 20 && e != null; j++)
        {
            sb.Append(e.GetType().FullName);
            if (e.Message != null) sb.Append(": ").Append(e.Message);
            string trace = e.StackTrace;
            if (trace == null) sb.Append("(no stack trace)\n");
            else
            {
                sb.Append('\n');
                foreach (string line in trace.Split('\n'))
                {
                    string t = line.TrimEnd('\r').Trim();
                    if (t.Length == 0) continue;
                    sb.Append('\t').Append(t).Append('\n');
                }
            }
            Exception cause = e.InnerException;
            if (cause != e) e = cause;
            else break;
        }

        LogString(ENCODING.GetBytes(sb.ToString()));
    }

    /// <summary>Memory allocation overhead (estimated through experimentation with bsh).</summary>
    private const int LINE_OVERHEAD = 60;

    public void LogString(byte[] b)
    {
        lock (list)
        {
            int sz = list.Count;
            if (sz >= MAX_LIST_SIZE)
            {
                // Chop two entries.
                if (list.Count > 0) listBytes -= list.Dequeue().Length + LINE_OVERHEAD;
                if (list.Count > 0) listBytes -= list.Dequeue().Length + LINE_OVERHEAD;
                string err = "GRRR: ERROR: Logging too fast, chopped " + 2 + " entries, " + listBytes + " bytes in memory\n";
                byte[] buf = ENCODING.GetBytes(err);
                if (list.Count < MAX_LIST_SIZE)
                {
                    list.Enqueue(buf);
                    listBytes += buf.Length + LINE_OVERHEAD;
                }
                if (list.Count < MAX_LIST_SIZE)
                {
                    list.Enqueue(b);
                    listBytes += b.Length + LINE_OVERHEAD;
                }
            }
            else
            {
                list.Enqueue(b);
                listBytes += b.Length + LINE_OVERHEAD;
            }
            int x = 0;
            if (listBytes > MAX_LIST_BYTES)
            {
                while (list.Count > MAX_LIST_SIZE * 0.9F || listBytes > MAX_LIST_BYTES * 0.9F)
                {
                    byte[] ss = list.Dequeue();
                    listBytes -= ss.Length + LINE_OVERHEAD;
                    x++;
                }
                string err = "GRRR: ERROR: Logging too fast, chopped " + x + " entries, " + listBytes + " bytes in memory\n";
                byte[] buf = ENCODING.GetBytes(err);
                if (list.Count >= MAX_LIST_SIZE)
                {
                    if (list.Count > 0) listBytes -= list.Dequeue().Length + LINE_OVERHEAD;
                }
                if (list.Count < MAX_LIST_SIZE)
                {
                    list.Enqueue(buf);
                    listBytes += buf.Length + LINE_OVERHEAD;
                }
            }
            if (sz == 0) Monitor.PulseAll(list);
        }
    }

    public long ListBytes()
    {
        lock (list) return listBytes;
    }

    public static int NumberOf(char c) => c switch
    {
        'd' => DATE,
        'c' => CLASS,
        'h' => HASHCODE,
        't' => THREAD,
        'p' => PRIORITY,
        'm' => MESSAGE,
        'u' => UNAME,
        _ => 0,
    };

    public void Close() => closed = true;

    public void Dispose()
    {
        Close();
        GC.SuppressFinalize(this);
    }

    private void CloserThreadRun()
    {
        lock (list)
        {
            closed = true;
            long deadline = Java.CurrentTimeMillis() + 10_000;
            while (!closedFinished)
            {
                int wait = (int)(deadline - Java.CurrentTimeMillis());
                if (wait <= 0) return;
                try { Monitor.Wait(list, wait); }
                catch (ThreadInterruptedException) { }
            }
            Console.WriteLine("Completed writing logs to disk.");
        }
    }

    /// <summary>Print a human- and script- readable list of available log files.</summary>
    public void ListAvailableLogs(TextWriter writer)
    {
        OldLogFile[] oldLogFiles;
        lock (logFiles) oldLogFiles = logFiles.ToArray();
        var tempDF = JavaDateFormat.ShortDateTimeInstance();
        tempDF.TimeZone = TimeZoneInfo.Utc;
        foreach (var olf in oldLogFiles)
        {
            writer.Write(Path.GetFileName(olf.filename) + " : " + tempDF.Format(olf.start) + " to " + tempDF.Format(olf.end) + " - " + olf.size + " bytes\n");
        }
    }

    public void SendLogByContainedDate(long time, Stream os)
    {
        OldLogFile toReturn = null;
        lock (logFiles)
        {
            foreach (var olf in logFiles)
            {
                if (logMINOR) Logger.Minor(this, "Checking " + time + " against " + olf.filename + " : start=" + olf.start + ", end=" + olf.end);
                if (time >= olf.start && time < olf.end)
                {
                    toReturn = olf;
                    if (logMINOR) Logger.Minor(this, "Found " + olf);
                    break;
                }
            }
            if (toReturn == null) return; // couldn't find it
        }
        using var fis = new FileStream(toReturn.filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var dis = new DataInputStream(fis, leaveOpen: true);
        long written = 0;
        long size = toReturn.size;
        var buf = new byte[4096];
        while (written < size)
        {
            int toRead = (int)System.Math.Min(buf.Length, size - written);
            try
            {
                dis.ReadFully(buf, 0, toRead);
            }
            catch (IOException)
            {
                Logger.Error(this, "Could not read bytes " + written + " to " + (written + toRead) + " from file " + toReturn.filename +
                                   " which is supposed to be " + size + " bytes (" + new FileInfo(toReturn.filename).Length + ')');
                return;
            }
            os.Write(buf, 0, toRead);
            written += toRead;
        }
    }

    /// <summary>Set the maximum size of old (gzipped) log files to keep. Will start to prune old files immediately, but this will likely not be completed by the time the function returns as it is run off-thread.</summary>
    public void SetMaxOldLogsSize(long val)
    {
        lock (trimOldLogFilesLock) maxOldLogfilesDiskUsage = val;
        var t = new Thread(TrimOldLogFiles) { IsBackground = true, Name = "Shrink logs" };
        t.Start();
    }

    private volatile bool switchedBaseFilename;

    public void SwitchBaseFilename(string filename)
    {
        lock (this)
        {
            baseFilename = filename;
            switchedBaseFilename = true;
        }
    }

    public void WaitForSwitch()
    {
        long now = Java.CurrentTimeMillis();
        lock (this)
        {
            if (!switchedBaseFilename) return;
            long startTime = now;
            long endTime = startTime + 10000;
            while ((now = Java.CurrentTimeMillis()) < endTime && !switchedBaseFilename)
            {
                try { Monitor.Wait(this, (int)System.Math.Max(1, endTime - now)); }
                catch (ThreadInterruptedException) { }
            }
        }
    }

    public void DeleteAllOldLogFiles()
    {
        lock (trimOldLogFilesLock)
        {
            while (true)
            {
                OldLogFile olf;
                lock (logFiles)
                {
                    if (logFiles.Count == 0) return;
                    olf = logFiles.First!.Value;
                    logFiles.RemoveFirst();
                }
                try { File.Delete(olf.filename); } catch (Exception) { }
                oldLogFilesDiskSpaceUsage -= olf.size;
                if (logMINOR)
                    Logger.Minor(this, "Deleting " + olf.filename + " - saving " + olf.size + " bytes, disk usage now: " + oldLogFilesDiskSpaceUsage + " of " + maxOldLogfilesDiskUsage);
            }
        }
    }

    /// <summary>This is used by the lost-lock deadlock detector so MUST NOT TAKE A LOCK ever!</summary>
    public bool HasRedirectedStdOutErrNoLock() => redirectStdOut || redirectStdErr;

    public void SetMaxBacklogNotBusy(long val)
    {
        lock (this) flushTime = val;
    }
}
