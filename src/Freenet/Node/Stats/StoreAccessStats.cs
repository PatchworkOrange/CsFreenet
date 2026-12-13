namespace Freenet.Node.Stats;

public class StatsNotAvailableException : Exception
{
    public StatsNotAvailableException() { }
    public StatsNotAvailableException(string s) : base(s) { }
    public StatsNotAvailableException(string s, Exception e) : base(s, e) { }
    public StatsNotAvailableException(Exception e) : base(e.ToString(), e) { }
}

/// <summary>Hit, miss, false-positive and write counts for a store.</summary>
public abstract class StoreAccessStats
{
    public abstract long Hits();

    public abstract long Misses();

    public abstract long FalsePos();

    public abstract long Writes();

    public long ReadRequests() => Hits() + Misses();

    public long SuccessfulReads() => ReadRequests() > 0 ? Hits() : 0;

    /// <summary>Percentage of reads that hit; throws StatsNotAvailableException if there were none.</summary>
    public double SuccessRate()
    {
        if (ReadRequests() > 0) return 100.0 * Hits() / ReadRequests();
        throw new StatsNotAvailableException();
    }

    public double AccessRate(long nodeUptimeSeconds) => 1.0 * ReadRequests() / nodeUptimeSeconds;

    public double WriteRate(long nodeUptimeSeconds) => 1.0 * Writes() / nodeUptimeSeconds;

    /// <summary>From lambdas (Java's anonymous subclasses).</summary>
    public static StoreAccessStats From(Func<long> hits, Func<long> misses, Func<long> falsePos, Func<long> writes) =>
        new Lambda(hits, misses, falsePos, writes);

    private sealed class Lambda(Func<long> hits, Func<long> misses, Func<long> falsePos, Func<long> writes) : StoreAccessStats
    {
        public override long Hits() => hits();
        public override long Misses() => misses();
        public override long FalsePos() => falsePos();
        public override long Writes() => writes();
    }
}
