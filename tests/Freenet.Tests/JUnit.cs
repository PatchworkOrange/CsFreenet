using System.Collections;
using Xunit;
using Xunit.Sdk;

namespace Freenet.Tests;

/// <summary>
/// JUnit 4 assertion names on top of xUnit, so converted tests keep the original
/// (expected, actual) argument order and optional leading message exactly as in Java.
/// </summary>
public static class JUnit
{
    public static void assertEquals(object expected, object actual)
    {
        if (expected is Array ea && actual is Array aa) { Assert.Equal(ea.Cast<object>(), aa.Cast<object>()); return; }
        if (IsNumeric(expected) && IsNumeric(actual) && !(expected is double or float) && !(actual is double or float))
        {
            Assert.Equal(Convert.ToInt64(expected), Convert.ToInt64(actual));
            return;
        }
        Assert.Equal(expected, actual);
    }

    public static void assertEquals(string message, object expected, object actual)
    {
        try { assertEquals(expected, actual); }
        catch (XunitException e) { throw new XunitException(message + "\n" + e.Message); }
    }

    public static void assertEquals(double expected, double actual, double delta)
    {
        if (double.IsNaN(expected) && double.IsNaN(actual)) return;
        if (System.Math.Abs(expected - actual) > delta) throw new XunitException($"expected:<{expected}> but was:<{actual}>");
    }

    public static void assertEquals(string message, double expected, double actual, double delta)
    {
        if (double.IsNaN(expected) && double.IsNaN(actual)) return;
        if (System.Math.Abs(expected - actual) > delta) throw new XunitException($"{message} expected:<{expected}> but was:<{actual}>");
    }

    public static void assertArrayEquals(Array expected, Array actual) =>
        Assert.Equal(expected.Cast<object>(), actual.Cast<object>());

    public static void assertArrayEquals(string message, Array expected, Array actual)
    {
        try { assertArrayEquals(expected, actual); }
        catch (XunitException e) { throw new XunitException(message + "\n" + e.Message); }
    }

    public static void assertTrue(bool condition) => Assert.True(condition);
    public static void assertTrue(string message, bool condition) => Assert.True(condition, message);
    public static void assertFalse(bool condition) => Assert.False(condition);
    public static void assertFalse(string message, bool condition) => Assert.False(condition, message);
    public static void assertNull(object o) => Assert.Null(o);
    public static void assertNull(string message, object o) { if (o != null) throw new XunitException(message); }
    public static void assertNotNull(object o) => Assert.NotNull(o);
    public static void assertNotNull(string message, object o) { if (o == null) throw new XunitException(message); }
    public static void assertSame(object expected, object actual) => Assert.Same(expected, actual);
    public static void assertNotSame(object expected, object actual) => Assert.NotSame(expected, actual);
    public static void fail() => throw new XunitException("fail()");
    public static void fail(string message) => throw new XunitException(message);

    /// <summary>JUnit 4.11 assertNotEquals.</summary>
    public static void assertNotEquals(object? unexpected, object? actual) =>
        Assert.True(!Equals(unexpected, actual), "Values should be different. Actual: " + actual);

    /// <summary>JUnit 4.13 assertThrows.</summary>
    public static T assertThrows<T>(Action action) where T : Exception => Assert.ThrowsAny<T>(action);

    private static bool IsNumeric(object o) =>
        o is sbyte or byte or short or ushort or int or uint or long or ulong or char or float or double;
}

/// <summary>java.util.Arrays helpers used by converted tests.</summary>
public static class JavaDouble
{
    public static int Compare(double a, double b) => a.CompareTo(b);
}

/// <summary>Minimal Hamcrest matchers used by converted tests.</summary>
public static class Hamcrest
{
    public sealed class Matcher
    {
        internal readonly Func<object, bool> test;
        internal readonly string description;
        internal Matcher(Func<object, bool> test, string description) { this.test = test; this.description = description; }
    }

    public static Matcher equalTo(object expected) => new(a =>
        expected is Array ea && a is Array aa ? ea.Cast<object>().SequenceEqual(aa.Cast<object>()) : Equals(expected, a), "equalTo " + expected);

    public static Matcher @is(object expected) => expected as Matcher ?? equalTo(expected);
    public static Matcher not(Matcher m) => new(a => !m.test(a), "not " + m.description);

    public static void assertThat(string reason, object actual, Matcher matcher)
    {
        if (!matcher.test(actual)) throw new Xunit.Sdk.XunitException($"{reason}\nExpected: {matcher.description} but was: {actual}");
    }

    public static void assertThat(object actual, Matcher matcher)
    {
        if (!matcher.test(actual)) throw new Xunit.Sdk.XunitException($"Expected: {matcher.description} but was: {actual}");
    }
}

/// <summary>org.spaceroots.mantissa.random.ScalarSampleStatistics (mean and sample standard deviation).</summary>
public sealed class ScalarSampleStatistics
{
    private long n;
    private double mean, m2;

    public void Add(double x)
    {
        n++;
        double d = x - mean;
        mean += d / n;
        m2 += d * (x - mean);
    }

    public long Size() => n;
    public double GetMean() => mean;
    public double GetStandardDeviation() => n > 1 ? System.Math.Sqrt(m2 / (n - 1)) : 0;
}

/// <summary>Maps JUnit's @Test(expected = X.class) Java exception types to .NET equivalents.</summary>
public static class JavaExceptions
{
    private static readonly Dictionary<string, Type[]> Map = new()
    {
        ["NullPointerException"] = [typeof(NullReferenceException), typeof(ArgumentNullException)],
        ["IllegalArgumentException"] = [typeof(ArgumentException)],
        ["NumberFormatException"] = [typeof(FormatException)],
        ["IllegalStateException"] = [typeof(InvalidOperationException)],
        ["IndexOutOfBoundsException"] = [typeof(IndexOutOfRangeException), typeof(ArgumentOutOfRangeException), typeof(ArgumentException)],
        ["ArrayIndexOutOfBoundsException"] = [typeof(IndexOutOfRangeException), typeof(ArgumentOutOfRangeException), typeof(ArgumentException)],
        ["StringIndexOutOfBoundsException"] = [typeof(ArgumentOutOfRangeException)],
        ["NegativeArraySizeException"] = [typeof(OverflowException), typeof(ArgumentOutOfRangeException)],
        ["UnsupportedOperationException"] = [typeof(NotSupportedException)],
        ["ArithmeticException"] = [typeof(ArithmeticException)],
        ["IOException"] = [typeof(IOException)],
        ["EOFException"] = [typeof(EndOfStreamException), typeof(Freenet.Compat.EOFException)],
        ["InvalidKeyException"] = [typeof(System.Security.Cryptography.CryptographicException)],
        ["InvalidAlgorithmParameterException"] = [typeof(System.Security.Cryptography.CryptographicException)],
        ["GeneralSecurityException"] = [typeof(System.Security.Cryptography.CryptographicException)],
        // The translator may already have renamed the Java type to its .NET counterpart.
        ["NullReferenceException"] = [typeof(NullReferenceException), typeof(ArgumentNullException)],
        ["ArgumentException"] = [typeof(ArgumentException)],
        ["FormatException"] = [typeof(FormatException)],
        ["InvalidOperationException"] = [typeof(InvalidOperationException)],
        ["IndexOutOfRangeException"] = [typeof(IndexOutOfRangeException), typeof(ArgumentOutOfRangeException), typeof(ArgumentException)],
    };

    /// <summary>Runs the action and asserts that it throws the .NET equivalent of the named Java exception.</summary>
    public static void Expect(string javaName, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            if (e is System.Reflection.TargetInvocationException tie && tie.InnerException != null) e = tie.InnerException;
            Type[] accepted = Map.TryGetValue(javaName, out var t) ? t : [];
            if (accepted.Any(a => a.IsInstanceOfType(e)) || e.GetType().Name == javaName ||
                e.GetType().Name == "I" + javaName) return;
            throw new Xunit.Sdk.XunitException($"Expected {javaName} but got {e.GetType().Name}: {e.Message}");
        }
        throw new Xunit.Sdk.XunitException($"Expected {javaName} but nothing was thrown");
    }
}
