using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Keys;
using Freenet.Support.IO;
using Xunit;
using T = Freenet.Client.Async.USKDateHint.Type;

namespace Freenet.Tests.Client.Async;

public class USKDateHintTest
{
    private static USKDateHint H(string s) => new(DateOnly.Parse(s, System.Globalization.CultureInfo.InvariantCulture));

    [Fact] public void GetYear() => Assert.Equal("2023", H("2023-06-01").Get(T.YEAR));
    [Fact] public void GetMonth() => Assert.Equal("2023-5", H("2023-06-01").Get(T.MONTH));
    [Fact] public void GetDay() => Assert.Equal("2023-5-1", H("2023-06-01").Get(T.DAY));

    [Fact]
    public void GetWeek()
    {
        Assert.Equal("2023-WEEK-1", H("2023-01-01").Get(T.WEEK));
        Assert.Equal("2024-WEEK-1", H("2023-12-31").Get(T.WEEK));
        // Extra checks against java.time WeekFields.of(Locale.US)
        Assert.Equal("2022-WEEK-1", H("2022-01-01").Get(T.WEEK)); // Saturday
        Assert.Equal("2022-WEEK-2", H("2022-01-02").Get(T.WEEK));
        Assert.Equal("2022-WEEK-53", H("2022-12-31").Get(T.WEEK)); // Saturday; Jan 1 2023 starts a new week
    }

    [Fact] public void GetData() => Assert.Equal("HINT\n12345\n2023-5-1\n", H("2023-06-01").GetData(12345));
}

public class HealingDecisionSupplierTest
{
    private static HealingDecisionSupplier S(double loc, bool opennet, double r) => new(() => loc, () => opennet, () => r);
    private static readonly double[] All = [1.0, 0.9, 0.8, 0.7, 0.6, 0.5, 0.4, 0.3, 0.2, 0.1, 0.00000001];
    private static readonly double[] Hi5 = [1.0, 0.9, 0.8, 0.7, 0.6];
    private static readonly double[] Lo6 = [0.5, 0.4, 0.3, 0.2, 0.1, 0.00000001];

    [Fact] public void AlwaysForDarknet() { foreach (var r in All) Assert.True(S(0.1, false, r).ShouldHeal(0.5)); }
    [Fact] public void AlwaysAtNodeLocation() { foreach (var r in All) Assert.True(S(0.1, true, r).ShouldHeal(0.1)); }

    [Fact]
    public void Accepts70PercentShortDistance()
    {
        foreach (var r in new[] { 1.0, 0.9, 0.8, 0.7, 0.6, 0.5, 0.4 }) Assert.True(S(0.1, true, r).ShouldHeal(0.11));
        foreach (var r in new[] { 0.3, 0.2, 0.1, 0.00000001 }) Assert.False(S(0.1, true, r).ShouldHeal(0.11));
    }

    [Fact]
    public void Accepts50PercentAtLimit()
    {
        foreach (var r in Hi5) Assert.True(S(0.1, true, r).ShouldHeal(0.1999));
        foreach (var r in Lo6) Assert.False(S(0.1, true, r).ShouldHeal(0.1999));
    }

    [Fact]
    public void Accepts50PercentAtLimitDifferentLocation()
    {
        foreach (var r in Hi5) { Assert.True(S(0.6, true, r).ShouldHeal(0.6999)); Assert.True(S(0.6, true, r).ShouldHeal(0.5001)); }
        foreach (var r in Lo6) { Assert.False(S(0.6, true, r).ShouldHeal(0.1999)); Assert.False(S(0.6, true, r).ShouldHeal(0.5001)); }
    }

    [Fact]
    public void Accepts50PercentAroundZero()
    {
        foreach (var r in Hi5)
        {
            Assert.True(S(0.0001, true, r).ShouldHeal(0.1)); Assert.True(S(0.0001, true, r).ShouldHeal(0.9002));
            Assert.True(S(0.9999, true, r).ShouldHeal(0.0998)); Assert.True(S(0.9999, true, r).ShouldHeal(0.9000));
        }
        foreach (var r in Lo6)
        {
            Assert.False(S(0.0001, true, r).ShouldHeal(0.1)); Assert.False(S(0.0001, true, r).ShouldHeal(0.9002));
            Assert.False(S(0.9999, true, r).ShouldHeal(0.0998)); Assert.False(S(0.9999, true, r).ShouldHeal(0.9000));
        }
    }

    [Fact]
    public void Accepts10PercentLongDistance()
    {
        foreach (var r in new[] { 1.0, 0.91 }) Assert.True(S(0.1, true, r).ShouldHeal(0.21));
        foreach (var r in new[] { 0.9, 0.8, 0.7, 0.6, 0.5, 0.4, 0.3, 0.2, 0.1, 0.00000001 }) Assert.False(S(0.1, true, r).ShouldHeal(0.21));
    }
}

public class CompatibilityAnalyserTest
{
    [Fact]
    public void RoundTripAndMerge()
    {
        var a = new CompatibilityAnalyser();
        var key = new byte[32]; key[3] = 7;
        a.Merge(Freenet.Client.InsertContext.CompatibilityMode.COMPAT_1250, Freenet.Client.InsertContext.CompatibilityMode.COMPAT_1416, key, false, false);
        var ms = new MemoryStream();
        var dos = new DataOutputStream(ms);
        a.WriteTo(dos); dos.Flush();
        var b = new CompatibilityAnalyser(new DataInputStream(new MemoryStream(ms.ToArray())));
        Assert.Equal(a.Min(), b.Min());
        Assert.Equal(a.Max(), b.Max());
        Assert.False(b.DontCompress());
        Assert.Equal(key, b.GetCryptoKey());
    }
}
