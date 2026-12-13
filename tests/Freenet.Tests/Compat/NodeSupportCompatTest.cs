using System.Text;
using Freenet.Support;
using Freenet.Support.Transport.IP;
using Xunit;

namespace Freenet.Compat.Tests;

/// <summary>The java.* stand-ins added for the freenet.node batch, against Java's documented behaviour.</summary>
public class NodeSupportCompatTest
{
    [Fact]
    public void TimeUnitConvertsAndSaturates()
    {
        Assert.Equal(1_000_000_000L, TimeUnit.SECONDS.ToNanos(1));
        Assert.Equal(90_000L, TimeUnit.MINUTES.ToMillis(1) + TimeUnit.SECONDS.ToMillis(30));
        Assert.Equal(1L, TimeUnit.MILLISECONDS.ToSeconds(1999)); // truncates
        Assert.Equal(long.MaxValue, TimeUnit.DAYS.ToNanos(long.MaxValue / 1000));
        Assert.Equal(120L, TimeUnit.SECONDS.Convert(2, TimeUnit.MINUTES));
    }

    [Fact]
    public void MathRoundIsFloorOfPlusHalf()
    {
        Assert.Equal(3L, JavaMath.Round(2.5)); // System.Math.Round gives 2 (banker's rounding)
        Assert.Equal(-2L, JavaMath.Round(-2.5));
        Assert.Equal(0L, JavaMath.Round(double.NaN));
        Assert.Equal(long.MaxValue, JavaMath.Round(1e300));
        Assert.Equal(1, JavaMath.Round(0.5f));
    }

    [Fact]
    public void DeflaterOutputThenInflater()
    {
        byte[] input = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("identity=abc\nlocation=0.5\n", 40)) + "End\n");
        var baos = new ByteArrayOutputStream();
        var dos = new DeflaterOutputStream(baos);
        dos.Write(input, 0, input.Length);
        dos.Close();
        byte[] compressed = baos.ToByteArray();
        Assert.True(compressed.Length < input.Length);
        Assert.Equal(0x78, compressed[0]); // zlib header, as java.util.zip.Deflater writes

        var inf = new Inflater();
        inf.SetInput(compressed, 0, compressed.Length);
        byte[] output = new byte[4096];
        int n = inf.Inflate(output, 0, output.Length);
        Assert.Equal(input, output.AsSpan(0, n).ToArray());

        var iis = new InflaterInputStream(new MemoryStream(compressed));
        var back = new MemoryStream();
        iis.CopyTo(back);
        Assert.Equal(input, back.ToArray());
    }

    [Fact]
    public void InflaterRejectsGarbage()
    {
        var inf = new Inflater();
        inf.SetInput(new byte[] { 1, 2, 3, 4, 5, 6 });
        Assert.Throws<DataFormatException>(() => inf.Inflate(new byte[100]));
    }

    [Fact]
    public void SplitWithLimit()
    {
        Assert.Equal(new[] { "a", "b", "", "" }, "a,b,,".JSplit(",", -1));
        Assert.Equal(new[] { "a", "b" }, "a,b,,".JSplit(",", 0));
        Assert.Equal(new[] { "a", "b,," }, "a,b,,".JSplit(",", 2));
        Assert.Equal(new[] { "abc" }, "abc".JSplit(",", -1));
    }

    [Fact]
    public void ListIteratorInsertsBeforeCursor()
    {
        // PeerMessageQueue.addToNonUrgent walks back from the end and inserts after the first older item
        var l = new JavaLinkedList<int> { 1, 3, 5 };
        var it = l.ListIterator(l.Count);
        while (it.HasPrevious())
        {
            int prev = it.Previous();
            if (4 >= prev) { it.Next(); it.JAdd(4); break; }
        }
        Assert.Equal(new[] { 1, 3, 4, 5 }, l);
        var it2 = l.ListIterator();
        while (it2.HasNext()) if (it2.Next() % 2 == 1) it2.Remove();
        Assert.Equal(new[] { 4 }, l);
    }

    [Fact]
    public void CopyOnWriteListIteratesSnapshot()
    {
        var l = new CopyOnWriteArrayList<string> { "a", "b" };
        foreach (var s in l) l.Add(s + "!"); // no exception: the loop sees the old array
        Assert.Equal(new[] { "a", "b", "a!", "b!" }, l);
        Assert.False(l.AddIfAbsent("a"));
    }

    [Fact]
    public void DateToStringLooksLikeJava()
    {
        var d = new JavaDate(0);
        string s = d.ToString();
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(s, @"^(Thu|Wed) (Jan|Dec) \d\d \d\d:\d\d:\d\d \S+ (1970|1969)$"), s);
        Assert.Equal(0L, d.GetTime());
        Assert.True(new JavaDate(1).After(d));
    }

    [Fact]
    public void LocalDateTimeArithmetic()
    {
        var clock = Clock.Fixed(new DateTime(2024, 2, 28, 23, 30, 0, DateTimeKind.Utc), ZoneOffset.UTC);
        var now = LocalDateTime.Now(clock);
        Assert.Equal("2024-02-28", DateTimeFormatter.ISO_DATE.Format(now));
        Assert.Equal("2024-02-29", DateTimeFormatter.ISO_DATE.Format(now.PlusDays(1)));
        var t = now.PlusDays(1).WithHour(1).WithMinute(2).WithSecond(3);
        Assert.Equal(5_523_000L, now.Until(t, ChronoUnit.MILLIS)); // 23:30:00 -> 01:02:03 next day
    }

    [Fact]
    public void CatchAllCatchOrderIsMeaningful()
    {
        // The node code's catch chains are reordered so specific exception types come before
        // catch (Exception); here a RandomAccessFile on a missing file fails with an IOException.
        string path = Path.Combine(Path.GetTempPath(), "fcs-raf-" + Guid.NewGuid());
        Assert.ThrowsAny<IOException>(() => new RandomAccessFile(path, "r"));
        using (var raf = new RandomAccessFile(path, "rw"))
        {
            raf.WriteLong(0x0102030405060708L);
            Assert.Equal(8L, raf.Length);
            raf.Seek(0);
            Assert.Equal(0x0102030405060708L, raf.ReadLong());
        }
        File.Delete(path);
    }

    [Fact]
    public void ThreadRegistrySeesNativeThreads()
    {
        var started = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var t = new Freenet.Support.IO.NativeThread(new Runnable(() => { started.Set(); release.Wait(); }), "registry test", 5, true);
        t.Start();
        started.Wait();
        try
        {
            Assert.True(ThreadRegistry.Snapshot().Any(v => v.GetName() == "registry test" && v.GetJobId() == v.GetId()));
            Assert.True(JavaThreadGroup.Root.ActiveCount() >= 1);
        }
        finally
        {
            release.Set();
            t.Join();
        }
        Assert.False(ThreadRegistry.Snapshot().Any(v => v.GetName() == "registry test"));
    }
}
