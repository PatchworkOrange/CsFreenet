namespace Freenet.Compat;

/// <summary>Lock-free AtomicReference.updateAndGet.</summary>
public static class Atomic
{
    public static T UpdateAndGet<T>(ref T location, Func<T, T> update) where T : class
    {
        while (true)
        {
            T prev = Volatile.Read(ref location);
            T next = update(prev);
            if (ReferenceEquals(Interlocked.CompareExchange(ref location, next, prev), prev)) return next;
        }
    }

    /// <summary>Java's Object.toString(): class name @ identity hash.</summary>
    public static string ObjectToString(object o) =>
        o.GetType().FullName + "@" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o).ToString("x");
}

/// <summary>Java natural ordering: Comparable.compareTo, with strings compared as UTF-16 code units (not culture-aware).</summary>
public static class JavaComparer<T>
{
    public static readonly IComparer<T> Natural =
        typeof(T) == typeof(string) ? (IComparer<T>)(object)StringComparer.Ordinal : Comparer<T>.Default;
}
