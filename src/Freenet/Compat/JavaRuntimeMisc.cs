using System.Collections;
using System.Diagnostics;

namespace Freenet.Compat;

/// <summary>java.util.concurrent.TimeUnit.</summary>
public sealed class TimeUnit
{
    private readonly long nanos;
    private readonly string name;

    private TimeUnit(long nanos, string name)
    {
        this.nanos = nanos;
        this.name = name;
    }

    public static readonly TimeUnit NANOSECONDS = new(1, nameof(NANOSECONDS));
    public static readonly TimeUnit MICROSECONDS = new(1_000, nameof(MICROSECONDS));
    public static readonly TimeUnit MILLISECONDS = new(1_000_000, nameof(MILLISECONDS));
    public static readonly TimeUnit SECONDS = new(1_000_000_000, nameof(SECONDS));
    public static readonly TimeUnit MINUTES = new(60_000_000_000, nameof(MINUTES));
    public static readonly TimeUnit HOURS = new(3_600_000_000_000, nameof(HOURS));
    public static readonly TimeUnit DAYS = new(86_400_000_000_000, nameof(DAYS));

    /// <summary>Converts d of this unit into unit u, saturating like Java.</summary>
    private long To(long d, long uNanos)
    {
        if (nanos == uNanos) return d;
        if (nanos > uNanos)
        {
            long r = nanos / uNanos;
            if (d > long.MaxValue / r) return long.MaxValue;
            if (d < long.MinValue / r) return long.MinValue;
            return d * r;
        }
        return d / (uNanos / nanos);
    }

    public long ToNanos(long d) => To(d, 1);
    public long ToMicros(long d) => To(d, 1_000);
    public long ToMillis(long d) => To(d, 1_000_000);
    public long ToSeconds(long d) => To(d, 1_000_000_000);
    public long ToMinutes(long d) => To(d, 60_000_000_000);
    public long ToHours(long d) => To(d, 3_600_000_000_000);
    public long ToDays(long d) => To(d, 86_400_000_000_000);

    public long Convert(long d, TimeUnit from) => from.To(d, nanos);

    public override string ToString() => name;
}

/// <summary>java.lang.Runtime: memory figures come from the GC.</summary>
public sealed class JavaRuntime
{
    private static readonly JavaRuntime instance = new();

    public static JavaRuntime GetRuntime() => instance;

    public int AvailableProcessors() => Environment.ProcessorCount;

    /// <summary>The most the managed heap may grow to (Java -Xmx).</summary>
    public long MaxMemory()
    {
        long total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return total > 0 ? total : long.MaxValue;
    }

    public long TotalMemory() => GC.GetGCMemoryInfo().HeapSizeBytes + GC.GetGCMemoryInfo().FragmentedBytes;

    public long FreeMemory() => Math.Max(0, TotalMemory() - GC.GetTotalMemory(false));

    public void Gc() => GC.Collect();

    public void Exit(int status) => Environment.Exit(status);

    public void Halt(int status) => Environment.Exit(status);
}

/// <summary>org.tanukisoftware.wrapper.WrapperManager: there is no Java service wrapper here.</summary>
public static class WrapperManager
{
    public static bool IsControlledByNativeWrapper() => false;

    public static void SignalStarting(int waitHintMillis) { }

    public static void SignalStopping(int waitHintMillis) { }

    public static bool HasWrapperStarted() => false;

    private static volatile bool exiting;

    static WrapperManager() => AppDomain.CurrentDomain.ProcessExit += (_, _) => exiting = true;

    /// <summary>True once the process has started shutting down.</summary>
    public static bool HasShutdownHookBeenTriggered() => exiting;

    public static void Restart() => throw new NotSupportedException("No service wrapper: restart the process externally.");

    public static void Stop(int exitCode) => Environment.Exit(exitCode);

    public static int GetJavaPID() => Environment.ProcessId;

    public static int GetWrapperPID() => 0;

    /// <summary>The wrapper's configuration properties; there is no wrapper, so none are set.</summary>
    public static JavaProperties GetProperties() => new();

    /// <summary>Asks the wrapper to dump all thread stacks to its log; without a wrapper, writes them to stdout.</summary>
    public static void RequestThreadDump()
    {
        foreach (var t in ThreadRegistry.Snapshot())
            Console.WriteLine("\"" + t.GetName() + "\" id=" + t.GetId());
    }
}

/// <summary>java.util.Properties (string keys and values).</summary>
public sealed class JavaProperties : Dictionary<string, string>
{
    public string? GetProperty(string key) => TryGetValue(key, out var v) ? v : null;

    public string GetProperty(string key, string defaultValue) => TryGetValue(key, out var v) ? v : defaultValue;

    public void SetProperty(string key, string value) => this[key] = value;
}

/// <summary>java.lang.System properties fred reads.</summary>
public static class JavaSystem
{
    public static string? GetProperty(string key) => key switch
    {
        "java.version" => Environment.Version.ToString(),
        "java.vendor" => ".NET",
        "java.vm.name" => System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
        "java.vm.version" => Environment.Version.ToString(),
        "java.vm.vendor" => "Microsoft",
        "java.class.path" => AppContext.BaseDirectory,
        "java.io.tmpdir" => Path.GetTempPath(),
        "os.name" => OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "Mac OS X" : OperatingSystem.IsLinux() ? "Linux" : Environment.OSVersion.Platform.ToString(),
        "os.arch" => System.Runtime.InteropServices.RuntimeInformation.OSArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.X64 => "amd64",
            System.Runtime.InteropServices.Architecture.X86 => "x86",
            System.Runtime.InteropServices.Architecture.Arm64 => "aarch64",
            var a => a.ToString().ToLowerInvariant(),
        },
        "os.version" => Environment.OSVersion.Version.ToString(),
        "user.dir" => Environment.CurrentDirectory,
        "user.home" => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "user.name" => Environment.UserName,
        "file.separator" => Path.DirectorySeparatorChar.ToString(),
        "path.separator" => Path.PathSeparator.ToString(),
        "line.separator" => Environment.NewLine,
        "file.encoding" => "UTF-8",
        _ => Environment.GetEnvironmentVariable("FREENET_PROP_" + key.Replace('.', '_').ToUpperInvariant()),
    };

    public static string GetProperty(string key, string def) => GetProperty(key) ?? def;
}

/// <summary>java.util.Objects.</summary>
public static class JavaObjects
{
    public static int Hash(params object?[] values)
    {
        int h = 1;
        foreach (var v in values) h = 31 * h + (v?.GetHashCode() ?? 0);
        return h;
    }

    public static int HashCode(object? o) => o?.GetHashCode() ?? 0;
}

/// <summary>Java collection wrappers (Collections.synchronizedX etc.).</summary>
public static class JavaCollections
{
    public static ISet<T> SynchronizedSet<T>(ISet<T> s) => new SynchronizedSetImpl<T>(s);

    /// <summary>WeakHashSet locks internally and iterates a snapshot.</summary>
    public static Freenet.Support.WeakHashSet<T> SynchronizedSet<T>(Freenet.Support.WeakHashSet<T> s) where T : class => s;

    public static IDictionary<K, V> SynchronizedMap<K, V>(IDictionary<K, V> m) where K : notnull => new SynchronizedMapImpl<K, V>(m);

    public static IList<T> SynchronizedList<T>(IList<T> l) => new SynchronizedListImpl<T>(l);

    public static IList<T> UnmodifiableList<T>(IList<T> l) => new System.Collections.ObjectModel.ReadOnlyCollection<T>(l);

    public static ISet<T> UnmodifiableSet<T>(ISet<T> s) => s;

    public static IDictionary<K, V> UnmodifiableMap<K, V>(IDictionary<K, V> m) where K : notnull => new System.Collections.ObjectModel.ReadOnlyDictionary<K, V>(m);

    public static List<T> EmptyList<T>() => new();

    public static void Shuffle<T>(IList<T> l, Random? r = null)
    {
        r ??= Random.Shared;
        for (int i = l.Count; i > 1; i--)
        {
            int j = r.Next(i);
            (l[i - 1], l[j]) = (l[j], l[i - 1]);
        }
    }

    public static void Reverse<T>(IList<T> l)
    {
        for (int i = 0, j = l.Count - 1; i < j; i++, j--) (l[i], l[j]) = (l[j], l[i]);
    }

    /// <summary>Every operation locks the wrapper (callers iterate inside lock(wrapper), as in Java).</summary>
    private sealed class SynchronizedSetImpl<T>(ISet<T> s) : ISet<T>
    {
        public int Count { get { lock (this) return s.Count; } }
        public bool IsReadOnly => false;
        public bool Add(T item) { lock (this) return s.Add(item); }
        void ICollection<T>.Add(T item) { lock (this) s.Add(item); }
        public void Clear() { lock (this) s.Clear(); }
        public bool Contains(T item) { lock (this) return s.Contains(item); }
        public void CopyTo(T[] a, int i) { lock (this) s.CopyTo(a, i); }
        public bool Remove(T item) { lock (this) return s.Remove(item); }
        public IEnumerator<T> GetEnumerator() => s.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public void ExceptWith(IEnumerable<T> o) { lock (this) s.ExceptWith(o); }
        public void IntersectWith(IEnumerable<T> o) { lock (this) s.IntersectWith(o); }
        public bool IsProperSubsetOf(IEnumerable<T> o) { lock (this) return s.IsProperSubsetOf(o); }
        public bool IsProperSupersetOf(IEnumerable<T> o) { lock (this) return s.IsProperSupersetOf(o); }
        public bool IsSubsetOf(IEnumerable<T> o) { lock (this) return s.IsSubsetOf(o); }
        public bool IsSupersetOf(IEnumerable<T> o) { lock (this) return s.IsSupersetOf(o); }
        public bool Overlaps(IEnumerable<T> o) { lock (this) return s.Overlaps(o); }
        public bool SetEquals(IEnumerable<T> o) { lock (this) return s.SetEquals(o); }
        public void SymmetricExceptWith(IEnumerable<T> o) { lock (this) s.SymmetricExceptWith(o); }
        public void UnionWith(IEnumerable<T> o) { lock (this) s.UnionWith(o); }
    }

    private sealed class SynchronizedMapImpl<K, V>(IDictionary<K, V> m) : IDictionary<K, V> where K : notnull
    {
        public V this[K key] { get { lock (this) return m[key]; } set { lock (this) m[key] = value; } }
        public ICollection<K> Keys { get { lock (this) return m.Keys; } }
        public ICollection<V> Values { get { lock (this) return m.Values; } }
        public int Count { get { lock (this) return m.Count; } }
        public bool IsReadOnly => false;
        public void Add(K key, V value) { lock (this) m.Add(key, value); }
        public void Add(KeyValuePair<K, V> item) { lock (this) m.Add(item); }
        public void Clear() { lock (this) m.Clear(); }
        public bool Contains(KeyValuePair<K, V> item) { lock (this) return m.Contains(item); }
        public bool ContainsKey(K key) { lock (this) return m.ContainsKey(key); }
        public void CopyTo(KeyValuePair<K, V>[] a, int i) { lock (this) m.CopyTo(a, i); }
        public IEnumerator<KeyValuePair<K, V>> GetEnumerator() => m.GetEnumerator();
        public bool Remove(K key) { lock (this) return m.Remove(key); }
        public bool Remove(KeyValuePair<K, V> item) { lock (this) return m.Remove(item); }
        public bool TryGetValue(K key, out V value) { lock (this) return m.TryGetValue(key, out value!); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class SynchronizedListImpl<T>(IList<T> l) : IList<T>
    {
        public T this[int i] { get { lock (this) return l[i]; } set { lock (this) l[i] = value; } }
        public int Count { get { lock (this) return l.Count; } }
        public bool IsReadOnly => false;
        public void Add(T item) { lock (this) l.Add(item); }
        public void Clear() { lock (this) l.Clear(); }
        public bool Contains(T item) { lock (this) return l.Contains(item); }
        public void CopyTo(T[] a, int i) { lock (this) l.CopyTo(a, i); }
        public IEnumerator<T> GetEnumerator() => l.GetEnumerator();
        public int IndexOf(T item) { lock (this) return l.IndexOf(item); }
        public void Insert(int i, T item) { lock (this) l.Insert(i, item); }
        public bool Remove(T item) { lock (this) return l.Remove(item); }
        public void RemoveAt(int i) { lock (this) l.RemoveAt(i); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>java.util.stream subset over IEnumerable (sequential, lazy like Java streams).</summary>
public static class JavaStreams
{
    public static IEnumerable<T> Stream<T>(this IEnumerable<T> e) => e;

    public static IEnumerable<T> Filter<T>(this IEnumerable<T> e, Func<T, bool> p) => e.Where(p);

    public static IEnumerable<R> Map<T, R>(this IEnumerable<T> e, Func<T, R> f) => e.Select(f);

    public static IEnumerable<R> FlatMap<T, R>(this IEnumerable<T> e, Func<T, IEnumerable<R>> f) => e.SelectMany(f);

    public static IEnumerable<int> MapToInt<T>(this IEnumerable<T> e, Func<T, int> f) => e.Select(f);

    public static IEnumerable<long> MapToLong<T>(this IEnumerable<T> e, Func<T, long> f) => e.Select(f);

    public static IEnumerable<double> MapToDouble<T>(this IEnumerable<T> e, Func<T, double> f) => e.Select(f);

    public static bool AnyMatch<T>(this IEnumerable<T> e, Func<T, bool> p) => e.Any(p);

    public static bool AllMatch<T>(this IEnumerable<T> e, Func<T, bool> p) => e.All(p);

    public static bool NoneMatch<T>(this IEnumerable<T> e, Func<T, bool> p) => !e.Any(p);

    public static IEnumerable<T> Sorted<T>(this IEnumerable<T> e, IComparer<T>? c = null) => e.OrderBy(x => x, c ?? JavaComparer<T>.Natural);

    public static IEnumerable<T> Limit<T>(this IEnumerable<T> e, long n) => e.Take((int)Math.Min(int.MaxValue, n));

    public static IEnumerable<T> JDistinct<T>(this IEnumerable<T> e) => e.Distinct();

    public static T? FindFirstOrNull<T>(this IEnumerable<T> e) where T : class => e.FirstOrDefault();

    public static List<T> Collect<T>(this IEnumerable<T> e, Collectors.ListCollector _) => e.ToList();

    public static HashSet<T> Collect<T>(this IEnumerable<T> e, Collectors.SetCollector _) => e.ToHashSet();

    public static void ForEach<T>(this IEnumerable<T> e, Action<T> a)
    {
        foreach (var x in e) a(x);
    }

    public static void ForEach<K, V>(this IDictionary<K, V> m, Action<K, V> a) where K : notnull
    {
        foreach (var kv in m) a(kv.Key, kv.Value);
    }

    /// <summary>Map.computeIfAbsent.</summary>
    public static V ComputeIfAbsent<K, V>(this IDictionary<K, V> m, K key, Func<K, V> f) where K : notnull
    {
        if (m.TryGetValue(key, out var v) && v != null) return v;
        v = f(key);
        if (v != null) m[key] = v;
        return v;
    }
}

/// <summary>java.util.stream.Collectors (toList/toSet).</summary>
public static class Collectors
{
    public sealed class ListCollector { }

    public sealed class SetCollector { }

    public static ListCollector ToList() => new();

    public static SetCollector ToSet() => new();
}

/// <summary>java.lang.Math functions whose semantics differ from System.Math.</summary>
public static class JavaMath
{
    /// <summary>Math.random(): uniform in [0, 1).</summary>
    public static double Random() => System.Random.Shared.NextDouble();

    /// <summary>Math.round(double): floor(x + 0.5) as a long; NaN gives 0; saturates.</summary>
    public static long Round(double a)
    {
        if (double.IsNaN(a)) return 0;
        double r = Math.Floor(a + 0.5);
        if (r >= long.MaxValue) return long.MaxValue;
        if (r <= long.MinValue) return long.MinValue;
        return (long)r;
    }

    /// <summary>Math.round(float): floor(x + 0.5) as an int.</summary>
    public static int Round(float a)
    {
        if (float.IsNaN(a)) return 0;
        double r = Math.Floor(a + 0.5);
        if (r >= int.MaxValue) return int.MaxValue;
        if (r <= int.MinValue) return int.MinValue;
        return (int)r;
    }
}

/// <summary>Executor.execute with a Java lambda.</summary>
public static class JavaExecutorExtensions
{
    public static void Execute(this Freenet.Support.IExecutor e, Action a) => e.Execute(new Runnable(a));

    public static void Execute(this Freenet.Support.IExecutor e, Action a, string name) => e.Execute(new Runnable(a, name), name);
}
