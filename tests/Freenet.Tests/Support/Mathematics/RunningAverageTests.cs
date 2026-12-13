using Freenet.Node;
using Freenet.Support.Mathematics;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Mathematics.Tests;

public class BootstrappingDecayingRunningAverageTest
{
    [Fact]
    public void DecaysOverSubsequentReports()
    {
        var average = new BootstrappingDecayingRunningAverage(0, 0, 1, 2, null);
        average.Report(1);
        assertEquals(1.0, average.CurrentValue());
        average.Report(0);
        assertEquals(0.5, average.CurrentValue());
        average.Report(0);
        assertEquals(0.25, average.CurrentValue());
        average.Report(0);
        assertEquals(0.125, average.CurrentValue());
    }

    [Fact]
    public void NewInstanceHasDefaultValue() => assertEquals(1.0, new BootstrappingDecayingRunningAverage(1, 0, 1, 2, null).CurrentValue());

    [Fact]
    public void CountsNumberOfValidReports()
    {
        var average = new BootstrappingDecayingRunningAverage(0, 0, 1, 2, null);
        assertEquals(0L, average.CountReports());
        average.Report(0);
        assertEquals(1L, average.CountReports());
        average.Report(-1000);
        average.Report(1000);
        average.Report(double.NegativeInfinity);
        average.Report(double.PositiveInfinity);
        average.Report(double.NaN);
        assertEquals(1L, average.CountReports());
        assertEquals(0.0, average.CurrentValue());
    }

    [Fact]
    public void WritesStateToSimpleFieldSet()
    {
        var average = new BootstrappingDecayingRunningAverage(0, 0, 1, 2, null);
        average.Report(0.5);
        var kv = average.ExportFieldSet(true).DirectKeyValues();
        assertEquals("BootstrappingDecayingRunningAverage", kv["Type"]);
        assertEquals("1", kv["Reports"]);
        assertEquals("0.5", kv["CurrentValue"]);
    }

    [Fact]
    public void CanBeRestoredFromSimpleFieldSet()
    {
        var sfs = new SimpleFieldSet(true);
        sfs.PutSingle("Type", "BootstrappingDecayingRunningAverage");
        sfs.PutSingle("Reports", "1");
        sfs.PutSingle("CurrentValue", "0.5");
        var average = new BootstrappingDecayingRunningAverage(0, 0, 1, 2, sfs);
        assertEquals(0.5, average.CurrentValue());
        assertEquals(1L, average.CountReports());
        average.Report(0);
        assertEquals(0.25, average.CurrentValue());
        assertEquals(2L, average.CountReports());
    }

    [Fact]
    public void CloneCreatesIndependentInstance()
    {
        var first = new BootstrappingDecayingRunningAverage(0, 0, 1, 2, null);
        var second = first.Clone();
        second.Report(0);
        second.Report(1);
        assertEquals(0.0, first.CurrentValue());
        assertEquals(0L, first.CountReports());
        assertEquals(0.5, second.CurrentValue());
        assertEquals(2L, second.CountReports());
    }

    [Fact]
    public void ConcurrentReportsAreAllCounted()
    {
        var average = new BootstrappingDecayingRunningAverage(0, 0, 1, 1000000, null);
        Parallel.For(0, 8, _ =>
        {
            for (int i = 0; i < 10000; i++) average.Report(0.5);
        });
        assertEquals(80000L, average.CountReports());
        assertEquals(0.5, average.CurrentValue(), 1e-9);
    }
}

public class DecayingKeyspaceAverageTest
{
    private readonly DecayingKeyspaceAverage average = new(0.5, 2, null);

    [Fact]
    public void WrapsAround()
    {
        average.Report(0.5);
        assertEquals(0.5, average.CurrentValue());
        average.Report(1.0);
        assertEquals(0.75, average.CurrentValue());
        average.Report(0.25);
        assertEquals(0.0, average.CurrentValue());
        average.Report(0.25);
        assertEquals(0.125, average.CurrentValue());
        average.Report(0.875);
        assertEquals(0.0, average.CurrentValue());
        average.Report(0.75);
        assertEquals(0.875, average.CurrentValue());
    }

    [Fact]
    public void RejectsInvalidInput()
    {
        Assert.Throws<ArgumentException>(() => average.Report(1.1));
        Assert.Throws<ArgumentException>(() => average.Report(-0.1));
        Assert.Throws<ArgumentException>(() => average.Report(double.NaN));
        Assert.Throws<ArgumentException>(() => average.Report(double.PositiveInfinity));
        Assert.Throws<ArgumentException>(() => average.Report(double.NegativeInfinity));
    }
}

public class SimpleRunningAverageTest
{
    private readonly SimpleRunningAverage average = new(4, 100.0);

    [Fact]
    public void ReturnsInitialValue() => assertEquals(100.0, average.CurrentValue());

    [Fact]
    public void ReturnsLinearMeanOfLastReports()
    {
        average.Report(10);
        assertEquals(10.0, average.CurrentValue());
        average.Report(40);
        assertEquals(25.0, average.CurrentValue());
        average.Report(40);
        assertEquals(30.0, average.CurrentValue());
        average.Report(110);
        assertEquals(50.0, average.CurrentValue());
        average.Report(40);
        assertEquals(57.5, average.CurrentValue());
        average.Report(10);
        assertEquals(50.0, average.CurrentValue());
    }

    [Fact]
    public void Clear()
    {
        for (int i = 0; i < 4; i++) average.Report(12345);
        assertEquals(12345.0, average.CurrentValue());
        assertEquals(4L, average.CountReports());
        average.Clear();
        assertEquals(100.0, average.CurrentValue());
        assertEquals(0L, average.CountReports());
    }
}

public class TrivialAndMedianRunningAverageTest
{
    [Fact]
    public void TrivialIsMean()
    {
        var a = new TrivialRunningAverage();
        assertTrue(double.IsNaN(a.CurrentValue()));
        a.Report(1);
        a.Report(2.0);
        a.Report(6L);
        assertEquals(3.0, a.CurrentValue());
        assertEquals(9.0, a.TotalValue());
        assertEquals(3.25, a.ValueIfReported(4));
        assertEquals(3L, a.CountReports());
        var b = a.Clone();
        b.Report(100);
        assertEquals(3L, a.CountReports());
    }

#pragma warning disable CS0618
    [Fact]
    public void MedianMean()
    {
        var m = new MedianMeanRunningAverage();
        foreach (double d in new[] { 5.0, 1, 9, 3, 7 }) m.Report(d);
        assertEquals(5.0, m.CurrentValue());
        assertEquals(5.0, m.MeanValue());
        assertEquals("Median 5.0 mean 5.0", m.ToString());
        Assert.Throws<NotSupportedException>(() => m.ValueIfReported(1));
    }
#pragma warning restore CS0618
}

public class TimeDecayingRunningAverageTest
{
    private sealed class Clock
    {
        private long wallClockMillis = Compat.Java.CurrentTimeMillis();
        private long monotonicMillis = new Random().NextInt64() / 2_000_000;

        public void Tick(long millis)
        {
            wallClockMillis += millis;
            monotonicMillis += millis;
        }

        public void Drift(long millis) => wallClockMillis += millis;

        public long GetWallClockMillis() => wallClockMillis;

        public long GetMonotonicNanos() => monotonicMillis * 1_000_000;
    }

    private sealed class CountingCallback : ITimeSkewDetectorCallback
    {
        public int calls;

        public void SetTimeSkewDetectedUserAlert() => calls++;
    }

    private readonly Clock clock = new();

    private TimeDecayingRunningAverage Make(SimpleFieldSet? sfs = null, ITimeSkewDetectorCallback? cb = null) =>
        new(0, 1000, 0, 1, sfs, cb, clock.GetWallClockMillis, clock.GetMonotonicNanos);

    [Fact]
    public void DecaysOverTime()
    {
        var average = Make();
        average.Report(0);
        assertEquals(0.0, average.CurrentValue());
        clock.Tick(1000);
        average.Report(1);
        assertEquals(0.5, average.CurrentValue());
        clock.Tick(2000);
        average.Report(1);
        assertEquals(0.875, average.CurrentValue());
    }

    [Fact]
    public void NewInstanceJumpsToFirstReported()
    {
        var average = Make();
        assertEquals(0.0, average.CurrentValue());
        average.Report(1);
        assertEquals(1.0, average.CurrentValue());
    }

    [Fact]
    public void IsNotAffectedByClockDrift()
    {
        var average = Make();
        average.Report(0);
        clock.Drift(-12345);
        clock.Tick(1000);
        average.Report(1);
        assertEquals(0.5, average.CurrentValue());
    }

    [Fact]
    public void ReportsNegativeClockDrift()
    {
        var callback = new CountingCallback();
        var average = Make(null, callback);
        clock.Drift(12345);
        average.Report(0);
        assertEquals(0, callback.calls);
        clock.Drift(-12345);
        average.Report(0);
        assertEquals(1, callback.calls);
    }

    [Fact]
    public void CountsNumberOfValidReports()
    {
        var average = Make();
        assertEquals(0L, average.CountReports());
        average.Report(0);
        assertEquals(1L, average.CountReports());
        average.Report(-1000);
        average.Report(1000);
        average.Report(double.NegativeInfinity);
        average.Report(double.PositiveInfinity);
        average.Report(double.NaN);
        assertEquals(1L, average.CountReports());
    }

    [Fact]
    public void WritesStateToSimpleFieldSet()
    {
        var average = Make();
        clock.Tick(1000);
        average.Report(0.5);
        var kv = average.ExportFieldSet(true).DirectKeyValues();
        assertEquals("TimeDecayingRunningAverage", kv["Type"]);
        assertEquals("true", kv["Started"]);
        assertEquals("1000", kv["Uptime"]);
        assertEquals("1", kv["TotalReports"]);
        assertEquals("0.5", kv["CurrentValue"]);
    }

    [Fact]
    public void IgnoresFirstValueWhenRestoredInStartedState()
    {
        var sfs = new SimpleFieldSet(true);
        sfs.PutSingle("Type", "TimeDecayingRunningAverage");
        sfs.PutSingle("Started", "true");
        sfs.PutSingle("Uptime", "1000");
        sfs.PutSingle("TotalReports", "1");
        sfs.PutSingle("CurrentValue", "0.5");
        var average = Make(sfs);
        assertEquals(0.5, average.CurrentValue());
        assertEquals(1L, average.CountReports());
        assertTrue(average.ToString().Contains("createdTime=1000ms ago"));
        clock.Tick(1000);
        average.Report(0);
        assertEquals(0.5, average.CurrentValue());
        assertEquals(2L, average.CountReports());
        assertTrue(average.ToString().Contains("createdTime=2000ms ago"));
        clock.Tick(1000);
        average.Report(0);
        assertEquals(0.25, average.CurrentValue());
        assertEquals(3L, average.CountReports());
        assertTrue(average.ToString().Contains("createdTime=3000ms ago"));
    }

    [Fact]
    public void CloneCreatesIndependentInstance()
    {
        var first = Make();
        var second = first.Clone();
        second.Report(0);
        clock.Tick(1000);
        second.Report(1);
        assertEquals(0.0, first.CurrentValue());
        assertEquals(0L, first.CountReports());
        assertEquals(0.5, second.CurrentValue());
        assertEquals(2L, second.CountReports());
    }
}

public class LocationTest
{
    [Fact]
    public void Basics()
    {
        assertEquals(0.25, Location.GetLocation("0.25"));
        assertEquals(Location.LOCATION_INVALID, Location.GetLocation("1.5"));
        assertEquals(Location.LOCATION_INVALID, Location.GetLocation("abc"));
        assertEquals(Location.LOCATION_INVALID, Location.GetLocation(null));
        assertEquals(0.2, Location.Distance(0.9, 0.1), 1e-12);
        assertEquals(0.5, Location.Change(0.0, 0.5));
        assertEquals(0.5, Location.Change(0.5, 0.0));
        assertEquals(-0.2, Location.Change(0.1, 0.9), 1e-12);
        assertEquals(0.3, Location.Normalize(1.3), 1e-12);
        assertEquals(0.7, Location.Normalize(-0.3), 1e-12);
        assertTrue(Location.Equals(0.0, 1.0));
        assertTrue(Location.Equals(-1, 5));
        assertFalse(Location.Equals(0.1, 0.2));
        assertEquals(1.5, Location.DistanceAllowInvalid(-1, 0.5));
        Assert.Throws<ArgumentException>(() => Location.Distance(-1, 0.5));
    }
}
