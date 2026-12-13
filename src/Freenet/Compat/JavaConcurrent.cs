using System.Collections.Concurrent;

namespace Freenet.Compat;

/// <summary>java.util.concurrent.atomic.AtomicLong.</summary>
public class AtomicLong
{
    private long value;

    public AtomicLong() { }

    public AtomicLong(long initial) => value = initial;

    public long Get() => Interlocked.Read(ref value);

    public void Set(long v) => Interlocked.Exchange(ref value, v);

    public long GetAndSet(long v) => Interlocked.Exchange(ref value, v);

    public long IncrementAndGet() => Interlocked.Increment(ref value);

    public long DecrementAndGet() => Interlocked.Decrement(ref value);

    public long GetAndIncrement() => Interlocked.Increment(ref value) - 1;

    public long GetAndDecrement() => Interlocked.Decrement(ref value) + 1;

    public long AddAndGet(long d) => Interlocked.Add(ref value, d);

    public long GetAndAdd(long d) => Interlocked.Add(ref value, d) - d;

    public bool CompareAndSet(long expect, long update) => Interlocked.CompareExchange(ref value, update, expect) == expect;

    public long LongValue() => Get();

    public override string ToString() => Get().ToString();
}

/// <summary>java.util.concurrent.atomic.AtomicInteger.</summary>
public class AtomicInteger
{
    private int value;

    public AtomicInteger() { }

    public AtomicInteger(int initial) => value = initial;

    public int Get() => Volatile.Read(ref value);

    public void Set(int v) => Interlocked.Exchange(ref value, v);

    public int GetAndSet(int v) => Interlocked.Exchange(ref value, v);

    public int IncrementAndGet() => Interlocked.Increment(ref value);

    public int DecrementAndGet() => Interlocked.Decrement(ref value);

    public int GetAndIncrement() => Interlocked.Increment(ref value) - 1;

    public int GetAndDecrement() => Interlocked.Decrement(ref value) + 1;

    public int AddAndGet(int d) => Interlocked.Add(ref value, d);

    public int GetAndAdd(int d) => Interlocked.Add(ref value, d) - d;

    public bool CompareAndSet(int expect, int update) => Interlocked.CompareExchange(ref value, update, expect) == expect;

    public int IntValue() => Get();

    public override string ToString() => Get().ToString();
}

/// <summary>java.util.concurrent.atomic.AtomicBoolean.</summary>
public class AtomicBoolean
{
    private int value;

    public AtomicBoolean() { }

    public AtomicBoolean(bool initial) => value = initial ? 1 : 0;

    public bool Get() => Volatile.Read(ref value) != 0;

    public void Set(bool v) => Interlocked.Exchange(ref value, v ? 1 : 0);

    public bool GetAndSet(bool v) => Interlocked.Exchange(ref value, v ? 1 : 0) != 0;

    public bool CompareAndSet(bool expect, bool update) =>
        Interlocked.CompareExchange(ref value, update ? 1 : 0, expect ? 1 : 0) == (expect ? 1 : 0);

    public override string ToString() => Get() ? "true" : "false";
}

/// <summary>java.util.concurrent.atomic.AtomicReference.</summary>
public class AtomicReference<T> where T : class?
{
    private T value;

    public AtomicReference() => value = default!;

    public AtomicReference(T initial) => value = initial;

    public T Get() => Volatile.Read(ref value);

    public void Set(T v) => Volatile.Write(ref value, v);

    public T GetAndSet(T v) => Interlocked.Exchange(ref value, v);

    public bool CompareAndSet(T expect, T update) => ReferenceEquals(Interlocked.CompareExchange(ref value, update, expect), expect);

    public T UpdateAndGet(Func<T, T> f) => Atomic.UpdateAndGet(ref value, f!)!;

    public override string? ToString() => Get()?.ToString();
}

/// <summary>java.util.concurrent.atomic.AtomicIntegerArray.</summary>
public class AtomicIntegerArray
{
    private readonly int[] a;

    public AtomicIntegerArray(int length) => a = new int[length];

    /// <summary>length() (a property: the translator maps .length() to .Length).</summary>
    public int Length => a.Length;

    public int Get(int i) => Volatile.Read(ref a[i]);

    public void Set(int i, int v) => Interlocked.Exchange(ref a[i], v);

    public int IncrementAndGet(int i) => Interlocked.Increment(ref a[i]);

    public int DecrementAndGet(int i) => Interlocked.Decrement(ref a[i]);

    public int GetAndIncrement(int i) => Interlocked.Increment(ref a[i]) - 1;

    public int AddAndGet(int i, int d) => Interlocked.Add(ref a[i], d);

    public int GetAndSet(int i, int v) => Interlocked.Exchange(ref a[i], v);

    public override string ToString() => "[" + string.Join(", ", a.Select((_, i) => Get(i))) + "]";
}

/// <summary>java.util.concurrent.ArrayBlockingQueue (the methods fred uses).</summary>
public class ArrayBlockingQueue<T>
{
    private readonly BlockingCollection<T> q;

    public ArrayBlockingQueue(int capacity) => q = new BlockingCollection<T>(new ConcurrentQueue<T>(), capacity);

    /// <summary>Adds without waiting; false when full.</summary>
    public bool Offer(T x) => q.TryAdd(x);

    public void Put(T x) => q.Add(x);

    /// <summary>Waits for an element.</summary>
    public T Take() => q.Take();

    public T? Poll() => q.TryTake(out var x) ? x : default;

    public T? Poll(long timeoutMs) => q.TryTake(out var x, TimeSpan.FromMilliseconds(timeoutMs)) ? x : default;

    public int Size() => q.Count;

    public bool IsEmpty() => q.Count == 0;
}

/// <summary>java.text.DecimalFormat for the simple patterns fred uses in statistics ("0.00", "#.0000", "##0.000%").</summary>
public class DecimalFormat
{
    private readonly string pattern;

    public DecimalFormat(string pattern) => this.pattern = pattern;

    /// <summary>Only the US/English symbols ('.' and no grouping) are supported, as fred uses.</summary>
    public DecimalFormat(string pattern, DecimalFormatSymbols symbols) => this.pattern = pattern;

    public string Format(double d)
    {
        bool pct = pattern.EndsWith('%');
        string p = pct ? pattern[..^1] : pattern;
        if (pct) d *= 100;
        int dot = p.IndexOf('.');
        int minFrac = dot < 0 ? 0 : p[(dot + 1)..].Count(c => c == '0');
        int maxFrac = dot < 0 ? 0 : p.Length - dot - 1;
        int minInt = (dot < 0 ? p : p[..dot]).Count(c => c == '0');
        // Java's DecimalFormat rounds HALF_EVEN
        double r = Math.Round(d, maxFrac, MidpointRounding.ToEven);
        string s = r.ToString("F" + maxFrac, System.Globalization.CultureInfo.InvariantCulture);
        if (maxFrac > minFrac && s.Contains('.'))
        {
            s = s.TrimEnd('0');
            int keep = s.Length - s.IndexOf('.') - 1;
            if (keep < minFrac) s += new string('0', minFrac - keep);
            if (s.EndsWith('.')) s = s[..^1];
        }
        string intPart = s.Contains('.') ? s[..s.IndexOf('.')] : s;
        bool neg = intPart.StartsWith('-');
        string digits = neg ? intPart[1..] : intPart;
        if (minInt == 0 && digits == "0" && s.Contains('.')) digits = "";
        else if (digits.Length < minInt) digits = new string('0', minInt - digits.Length) + digits;
        string frac = s.Contains('.') ? s[s.IndexOf('.')..] : "";
        return (neg ? "-" : "") + digits + frac + (pct ? "%" : "");
    }

    public string Format(long l) => Format((double)l);
}
