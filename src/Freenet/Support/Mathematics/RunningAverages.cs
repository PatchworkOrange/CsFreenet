using Freenet.Compat;
using Freenet.Node;

namespace Freenet.Support.Mathematics;

public interface IRunningAverage
{
    IRunningAverage Clone();

    double CurrentValue();

    void Report(double d);

    void Report(long d);

    /// <summary>What the value would be if d were reported (does not change it).</summary>
    double ValueIfReported(double r);

    long CountReports();
}

/// <summary>
/// Exponentially decaying average which starts as a plain mean: the decay factor is
/// 1 / min(reports + 1, maxReports). Values outside [min, max] are ignored.
/// </summary>
public sealed class BootstrappingDecayingRunningAverage : IRunningAverage
{
    private Data data;
    private readonly double min;
    private readonly double max;

    public BootstrappingDecayingRunningAverage(double defaultValue, double min, double max, int maxReports, SimpleFieldSet? fs)
    {
        this.min = min;
        this.max = max;
        long reports = 0;
        double currentValue = defaultValue;
        if (fs != null)
        {
            double d = fs.GetDouble("CurrentValue", currentValue);
            if (!IsInvalid(d))
            {
                reports = System.Math.Max(0, fs.GetLong("Reports", reports));
                currentValue = d;
            }
        }
        data = new Data(this, maxReports, reports, currentValue);
    }

    private BootstrappingDecayingRunningAverage(BootstrappingDecayingRunningAverage other)
    {
        min = other.min;
        max = other.max;
        var o = Volatile.Read(ref other.data);
        data = new Data(this, o.maxReports, o.reports, o.currentValue);
    }

    public double CurrentValue() => Volatile.Read(ref data).currentValue;

    public void Report(double d) => Atomic.UpdateAndGet(ref data, x => x.Updated(d));

    public void Report(long d) => Report((double)d);

    public double ValueIfReported(double d) => Volatile.Read(ref data).Updated(d).currentValue;

    public long CountReports() => Volatile.Read(ref data).reports;

    public BootstrappingDecayingRunningAverage Clone() => new(this);

    IRunningAverage IRunningAverage.Clone() => Clone();

    public void ChangeMaxReports(int maxReports) => Atomic.UpdateAndGet(ref data, x => x.WithMaxReports(maxReports));

    internal void Report(Func<Data, Data> updateFunction) => Atomic.UpdateAndGet(ref data, updateFunction);

    internal double ValueIfReported(Func<Data, Data> updateFunction) => updateFunction(Volatile.Read(ref data)).currentValue;

    public SimpleFieldSet ExportFieldSet(bool shortLived)
    {
        Data d = Volatile.Read(ref data);
        var fs = new SimpleFieldSet(shortLived);
        fs.PutSingle("Type", "BootstrappingDecayingRunningAverage");
        fs.Put("CurrentValue", d.currentValue);
        fs.Put("Reports", d.reports);
        return fs;
    }

    private bool IsInvalid(double d) => d < min || d > max || double.IsInfinity(d) || double.IsNaN(d);

    internal sealed class Data
    {
        private readonly BootstrappingDecayingRunningAverage owner;
        internal readonly long maxReports;
        internal readonly long reports;
        internal readonly double currentValue;

        internal Data(BootstrappingDecayingRunningAverage owner, long maxReports, long reports, double currentValue)
        {
            this.owner = owner;
            this.maxReports = maxReports;
            this.reports = reports;
            this.currentValue = currentValue;
        }

        internal double CurrentValue() => currentValue;

        internal Data Updated(double d)
        {
            if (owner.IsInvalid(d)) return this;
            double decayFactor = 1d / System.Math.Min(reports + 1, maxReports);
            double newValue = d * decayFactor + currentValue * (1 - decayFactor);
            return new Data(owner, maxReports, reports + 1, newValue);
        }

        internal Data WithCurrentValue(double value) =>
            owner.IsInvalid(value) ? this : new Data(owner, maxReports, reports, value);

        internal Data WithMaxReports(long newMaxReports) => new(owner, newMaxReports, reports, currentValue);
    }
}

/// <summary>
/// A decaying average of locations in the circular keyspace: averages across the 1.0/0.0 wrap
/// and normalizes the result.
/// </summary>
public sealed class DecayingKeyspaceAverage : IRunningAverage
{
    private readonly BootstrappingDecayingRunningAverage avg;

    public DecayingKeyspaceAverage(double defaultValue, int maxReports, SimpleFieldSet? fs)
    {
        avg = new BootstrappingDecayingRunningAverage(defaultValue, -0.5, 1.5, maxReports, fs);
    }

    public DecayingKeyspaceAverage(DecayingKeyspaceAverage other)
    {
        avg = other.avg.Clone();
    }

    public DecayingKeyspaceAverage Clone() => new(this);

    IRunningAverage IRunningAverage.Clone() => Clone();

    public double CurrentValue() => avg.CurrentValue();

    public void Report(double d) => avg.Report(LocationUpdateFunction(d));

    public double ValueIfReported(double d) => avg.ValueIfReported(LocationUpdateFunction(d));

    public long CountReports() => avg.CountReports();

    public void Report(long d) => throw new ArgumentException("KeyspaceAverage does not like longs");

    public void ChangeMaxReports(int maxReports) => avg.ChangeMaxReports(maxReports);

    public SimpleFieldSet ExportFieldSet(bool shortLived) => avg.ExportFieldSet(shortLived);

    private static Func<BootstrappingDecayingRunningAverage.Data, BootstrappingDecayingRunningAverage.Data> LocationUpdateFunction(double d)
    {
        if (!Location.IsValid(d)) throw new ArgumentException("Not a valid normalized key: " + Java.DoubleToString(d));
        // To wrap around 1.0/0.0, average over (or under) it and normalize the result: with
        // currentValue 0.9 and d 0.2, the change is +0.3, so 1.2 is reported, giving ~0.2.
        return data =>
        {
            double currentValue = data.CurrentValue();
            double change = Location.Change(currentValue, d);
            var updated = data.Updated(currentValue + change);
            return updated.WithCurrentValue(Location.Normalize(updated.CurrentValue()));
        };
    }
}

/// <summary>Tracks the median and mean of all reports. Uses memory per report: debugging only.</summary>
[Obsolete("May use excessive RAM and CPU; debugging only.")]
public sealed class MedianMeanRunningAverage : IRunningAverage
{
    private readonly List<double> reports = new();
    private readonly TrivialRunningAverage mean;

    public MedianMeanRunningAverage()
    {
        mean = new TrivialRunningAverage();
    }

    public MedianMeanRunningAverage(MedianMeanRunningAverage other)
    {
        lock (other.reports)
        {
            mean = new TrivialRunningAverage(other.mean);
            reports.AddRange(other.reports);
        }
    }

    public MedianMeanRunningAverage Clone() => new(this);

    IRunningAverage IRunningAverage.Clone() => Clone();

    public long CountReports()
    {
        lock (reports) return reports.Count;
    }

    public double CurrentValue()
    {
        lock (reports)
        {
            int middle = reports.Count / 2;
            reports.Sort(JavaDoubleCompare);
            return reports[middle]; // throws when empty, as in Java
        }
    }

    // Java's Double.compareTo: -0.0 < 0.0, NaN greatest.
    private static int JavaDoubleCompare(double a, double b)
    {
        if (a < b) return -1;
        if (a > b) return 1;
        long ab = BitConverter.DoubleToInt64Bits(double.IsNaN(a) ? double.NaN : a);
        long bb = BitConverter.DoubleToInt64Bits(double.IsNaN(b) ? double.NaN : b);
        return ab == bb ? 0 : ab < bb ? -1 : 1;
    }

    public void Report(double d)
    {
        lock (reports)
        {
            mean.Report(d);
            reports.Add(d);
        }
    }

    public void Report(long d) => Report((double)d);

    public double ValueIfReported(double r) => throw new NotSupportedException();

    public override string ToString()
    {
        lock (reports) return "Median " + Java.DoubleToString(CurrentValue()) + " mean " + Java.DoubleToString(MeanValue());
    }

    public double MeanValue() => mean.CurrentValue();
}

/// <summary>Linear mean of the last N reports.</summary>
public sealed class SimpleRunningAverage : IRunningAverage
{
    private readonly double[] refs;
    private readonly double initValue;
    private double sum;
    private long totalReports;

    public SimpleRunningAverage(int length, double initValue)
    {
        refs = new double[length];
        this.initValue = initValue;
    }

    public SimpleRunningAverage(SimpleRunningAverage other)
    {
        lock (other.refs)
        {
            refs = (double[])other.refs.Clone();
            initValue = other.initValue;
            sum = other.sum;
            totalReports = other.totalReports;
        }
    }

    public double CurrentValue()
    {
        lock (refs)
        {
            if (totalReports == 0) return initValue;
            return sum / System.Math.Min(refs.Length, totalReports);
        }
    }

    public double ValueIfReported(double r)
    {
        lock (refs)
        {
            int index = (int)(totalReports % refs.Length);
            // As in Java: this divides by the current count (0 before any report).
            return (sum - refs[index] + r) / System.Math.Min(refs.Length, totalReports);
        }
    }

    public void Report(double d)
    {
        lock (refs)
        {
            int index = (int)(totalReports % refs.Length);
            sum = sum - refs[index] + d;
            refs[index] = d;
            totalReports++;
        }
    }

    public override string ToString()
    {
        lock (refs) return Atomic.ObjectToString(this) + ", total=" + Java.DoubleToString(sum) + ", average=" + Java.DoubleToString(CurrentValue());
    }

    public void Report(long d) => Report((double)d);

    public long CountReports()
    {
        lock (refs) return totalReports;
    }

    public SimpleRunningAverage Clone() => new(this);

    IRunningAverage IRunningAverage.Clone() => Clone();

    public void Clear()
    {
        lock (refs)
        {
            sum = 0;
            totalReports = 0;
            Array.Fill(refs, 0.0);
        }
    }
}

/// <summary>Plain mean of all reports.</summary>
public sealed class TrivialRunningAverage : IRunningAverage
{
    private Data data;

    public TrivialRunningAverage(TrivialRunningAverage other)
    {
        data = Volatile.Read(ref other.data);
    }

    public TrivialRunningAverage()
    {
        data = new Data(0, 0);
    }

    public long CountReports() => Volatile.Read(ref data).reports;

    public double TotalValue() => Volatile.Read(ref data).total;

    public double CurrentValue() => Volatile.Read(ref data).GetRunningAverage();

    public void Report(double d) => Atomic.UpdateAndGet(ref data, x => x.Updated(d));

    public void Report(long d) => Report((double)d);

    public double ValueIfReported(double r) => Volatile.Read(ref data).Updated(r).GetRunningAverage();

    public TrivialRunningAverage Clone() => new(this);

    IRunningAverage IRunningAverage.Clone() => Clone();

    private sealed class Data(long reports, double total)
    {
        internal readonly long reports = reports;
        internal readonly double total = total;

        internal Data Updated(double d) => new(reports + 1, d + total);

        internal double GetRunningAverage() => total / reports;
    }
}

/// <summary>
/// Time-decaying running average: decay factor = 0.5 ^ (interval / halflife), so reporting 0
/// exactly one half-life after the last report halves the value.
/// </summary>
public sealed class TimeDecayingRunningAverage : IRunningAverage
{
    private Data data;
    private readonly TimeTracker timeTracker;
    /// <summary>Monotonic nanosecond clock (normally System.nanoTime).</summary>
    private readonly Func<long> monotonicTimeSourceNanos;
    /// <summary>1ns before creation: marks "never updated" for a restored average.</summary>
    private readonly long notInitializedSentinel;
    /// <summary>Wall-clock creation time, for the uptime.</summary>
    private readonly long createdTimeMillis;
    private readonly double halfLifeNanos;
    private readonly double min;
    private readonly double max;

    public TimeDecayingRunningAverage(double defaultValue, long halfLife, double min, double max, ITimeSkewDetectorCallback? callback)
        : this(defaultValue, halfLife, min, max, null, callback) { }

    public TimeDecayingRunningAverage(double defaultValue, long halfLife, double min, double max, SimpleFieldSet? fs, ITimeSkewDetectorCallback? callback)
        : this(defaultValue, halfLife, min, max, fs, callback, Java.CurrentTimeMillis, Java.NanoTime) { }

    internal TimeDecayingRunningAverage(double defaultValue, long halfLife, double min, double max, SimpleFieldSet? fs,
        ITimeSkewDetectorCallback? callback, Func<long> wallClockTimeSourceMillis, Func<long> monotonicTimeSourceNanos)
    {
        halfLifeNanos = System.Math.Max(1, halfLife) * 1e6;
        this.min = min;
        this.max = max;
        long createdTime = wallClockTimeSourceMillis();
        long reports = 0;
        bool started = false;
        double currentValue = defaultValue;
        if (fs != null)
        {
            started = fs.GetBoolean("Started", false);
            if (started)
            {
                double d = fs.GetDouble("CurrentValue", currentValue);
                if (!IsInvalid(d))
                {
                    reports = System.Math.Max(0, fs.GetLong("TotalReports", 0));
                    createdTime -= System.Math.Max(0, fs.GetLong("Uptime", 0));
                    currentValue = d;
                }
            }
        }
        timeTracker = new TimeTracker(callback, wallClockTimeSourceMillis);
        this.monotonicTimeSourceNanos = monotonicTimeSourceNanos;
        notInitializedSentinel = monotonicTimeSourceNanos() - 1;
        createdTimeMillis = createdTime;
        data = new Data(this, reports, notInitializedSentinel, started, currentValue);
    }

    public TimeDecayingRunningAverage(TimeDecayingRunningAverage other)
    {
        timeTracker = new TimeTracker(other.timeTracker);
        monotonicTimeSourceNanos = other.monotonicTimeSourceNanos;
        notInitializedSentinel = other.notInitializedSentinel;
        createdTimeMillis = other.createdTimeMillis;
        halfLifeNanos = other.halfLifeNanos;
        max = other.max;
        min = other.min;
        var o = Volatile.Read(ref other.data);
        data = new Data(this, o.reports, o.lastUpdatedNanos, o.started, o.currentValue, clamp: false);
    }

    public double CurrentValue() => Volatile.Read(ref data).currentValue;

    public void Report(double d)
    {
        Atomic.UpdateAndGet(ref data, x => x.Updated(d));
        timeTracker.Report();
    }

    public void Report(long d) => Report((double)d);

    public double ValueIfReported(double r) => Volatile.Read(ref data).Updated(r).currentValue;

    public long CountReports() => Volatile.Read(ref data).reports;

    public long LastReportTime() => timeTracker.lastReportMillis;

    public SimpleFieldSet ExportFieldSet(bool shortLived)
    {
        Data d = Volatile.Read(ref data);
        long now = timeTracker.wallClockTimeSourceMillis();
        var fs = new SimpleFieldSet(shortLived);
        fs.PutSingle("Type", "TimeDecayingRunningAverage");
        fs.Put("CurrentValue", d.currentValue);
        fs.Put("Started", d.started);
        fs.Put("TotalReports", d.reports);
        fs.Put("Uptime", now - createdTimeMillis);
        return fs;
    }

    public TimeDecayingRunningAverage Clone() => new(this);

    IRunningAverage IRunningAverage.Clone() => Clone();

    public override string ToString()
    {
        Data d = Volatile.Read(ref data);
        long now = timeTracker.wallClockTimeSourceMillis();
        return Atomic.ObjectToString(this) +
               ": currentValue=" + Java.DoubleToString(d.currentValue) + ", " +
               ", halfLife=" + (long)(halfLifeNanos / 1e6) + "ms" +
               ", lastReportTime=" + (now - LastReportTime()) + "ms ago" +
               ", createdTime=" + (now - createdTimeMillis) + "ms ago" +
               ", reports=" + d.reports +
               ", started=" + (d.started ? "true" : "false") +
               ", min=" + Java.DoubleToString(min) +
               ", max=" + Java.DoubleToString(max);
    }

    private bool IsInvalid(double d) => d < min || d > max || double.IsInfinity(d) || double.IsNaN(d);

    private sealed class Data
    {
        private readonly TimeDecayingRunningAverage owner;
        internal readonly long reports;
        internal readonly long lastUpdatedNanos;
        internal readonly bool started;
        internal readonly double currentValue;

        internal Data(TimeDecayingRunningAverage owner, long reports, long lastUpdatedNanos, bool started, double currentValue, bool clamp = true)
        {
            this.owner = owner;
            this.reports = reports;
            this.lastUpdatedNanos = lastUpdatedNanos;
            this.started = started;
            // Java's Math.max/min: NaN-propagating, same as System.Math for doubles.
            this.currentValue = clamp ? System.Math.Max(owner.min, System.Math.Min(owner.max, currentValue)) : currentValue;
        }

        internal Data Updated(double d)
        {
            if (owner.IsInvalid(d)) return this;
            long now = owner.monotonicTimeSourceNanos();
            // A fresh average jumps straight to the first reported value.
            if (!started) return new Data(owner, reports + 1, now, true, d);
            // For a restored average, the first data point is ignored.
            if (lastUpdatedNanos == owner.notInitializedSentinel) return new Data(owner, reports + 1, now, true, currentValue);
            double timeSinceLastUpdated = now - lastUpdatedNanos;
            // Close to 1.0 for a short interval, close to 0.0 for a long one.
            double changeFactor = System.Math.Pow(0.5, timeSinceLastUpdated / owner.halfLifeNanos);
            double newValue = currentValue * changeFactor + (1.0 - changeFactor) * d;
            return new Data(owner, reports + 1, now, true, newValue);
        }
    }

    private sealed class TimeTracker
    {
        private readonly ITimeSkewDetectorCallback? timeSkewDetectorCallback;
        /// <summary>Wall-clock milliseconds since the epoch (may jump with time sync).</summary>
        internal readonly Func<long> wallClockTimeSourceMillis;
        internal long lastReportMillis = -1;

        internal TimeTracker(ITimeSkewDetectorCallback? callback, Func<long> wallClockTimeSourceMillis)
        {
            timeSkewDetectorCallback = callback;
            this.wallClockTimeSourceMillis = wallClockTimeSourceMillis;
        }

        internal TimeTracker(TimeTracker other)
        {
            timeSkewDetectorCallback = other.timeSkewDetectorCallback;
            wallClockTimeSourceMillis = other.wallClockTimeSourceMillis;
            lastReportMillis = Volatile.Read(ref other.lastReportMillis);
        }

        internal void Report()
        {
            if (timeSkewDetectorCallback == null)
            {
                Volatile.Write(ref lastReportMillis, wallClockTimeSourceMillis());
                return;
            }
            long lastReportTime = Volatile.Read(ref lastReportMillis);
            long now = wallClockTimeSourceMillis();
            Volatile.Write(ref lastReportMillis, now);
            if (now < lastReportTime)
            {
                Logger.Error(this, "Clock went back in time: " + now + " was " + lastReportTime + " (back " + (lastReportTime - now) + "ms)");
                timeSkewDetectorCallback.SetTimeSkewDetectedUserAlert();
            }
        }
    }
}
