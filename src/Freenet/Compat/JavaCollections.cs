using System.Collections;
using System.Runtime.CompilerServices;

namespace Freenet.Compat;

/// <summary>java.util.TreeMap: sorted by the comparator, or by Java's natural ordering.</summary>
public class JavaTreeMap<K, V> : SortedDictionary<K, V> where K : notnull
{
    public JavaTreeMap() : base(JavaComparer<K>.Natural) { }

    public JavaTreeMap(IComparer<K>? comparer) : base(comparer ?? JavaComparer<K>.Natural) { }

    public JavaTreeMap(IDictionary<K, V> m) : base(m, JavaComparer<K>.Natural) { }

    public K FirstKey() => this.Count == 0 ? throw new InvalidOperationException("NoSuchElementException") : Keys.First();

    public K LastKey() => this.Count == 0 ? throw new InvalidOperationException("NoSuchElementException") : Keys.Last();
}

/// <summary>java.util.TreeSet.</summary>
public class JavaTreeSet<T> : SortedSet<T>
{
    public JavaTreeSet() : base(JavaComparer<T>.Natural) { }

    public JavaTreeSet(IComparer<T>? comparer) : base(comparer ?? JavaComparer<T>.Natural) { }

    public JavaTreeSet(IEnumerable<T> items) : base(items, JavaComparer<T>.Natural) { }

    public T First() => Count == 0 ? throw new InvalidOperationException("NoSuchElementException") : Min!;

    public T Last() => Count == 0 ? throw new InvalidOperationException("NoSuchElementException") : Max!;
}

/// <summary>
/// java.util.WeakHashMap: keys compared with Equals/GetHashCode like Java, held weakly; entries
/// whose key has been collected are dropped on the next access.
/// </summary>
public class JavaWeakHashMap<K, V> : IEnumerable<KeyValuePair<K, V>> where K : class
{
    private sealed class WeakKey
    {
        public readonly WeakReference<K> Ref;
        public readonly int Hash;
        public WeakKey(K k) { Ref = new WeakReference<K>(k); Hash = k.GetHashCode(); }
    }

    private sealed class KeyComparer : IEqualityComparer<WeakKey>
    {
        public bool Equals(WeakKey? a, WeakKey? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Hash != b.Hash) return false;
            return a.Ref.TryGetTarget(out var x) && b.Ref.TryGetTarget(out var y) && x.Equals(y);
        }

        public int GetHashCode(WeakKey k) => k.Hash;
    }

    private readonly Dictionary<WeakKey, V> map = new(new KeyComparer());

    private void Expunge()
    {
        List<WeakKey>? dead = null;
        foreach (var k in map.Keys)
            if (!k.Ref.TryGetTarget(out _)) (dead ??= new()).Add(k);
        if (dead != null) foreach (var k in dead) map.Remove(k);
    }

    public int Count { get { Expunge(); return map.Count; } }

    public int Size() => Count;

    public V? JGet(K key) { Expunge(); return map.TryGetValue(new WeakKey(key), out var v) ? v : default; }

    public V? JPut(K key, V value)
    {
        Expunge();
        var wk = new WeakKey(key);
        map.TryGetValue(wk, out var old);
        map.Remove(wk);
        map[wk] = value;
        return old;
    }

    public V? JRemove(K key) { Expunge(); var wk = new WeakKey(key); return map.Remove(wk, out var v) ? v : default; }

    public bool ContainsKey(K key) { Expunge(); return map.ContainsKey(new WeakKey(key)); }

    public void Clear() => map.Clear();

    public IEnumerator<KeyValuePair<K, V>> GetEnumerator()
    {
        Expunge();
        foreach (var kv in map.ToList())
            if (kv.Key.Ref.TryGetTarget(out var k)) yield return new KeyValuePair<K, V>(k, kv.Value);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A java.util.Iterator with remove().</summary>
public interface IRemovableIterator<T> : IJavaIterator<T>
{
    void Remove();
}

/// <summary>
/// Java-style iteration over a snapshot of a collection; Remove() takes the last returned element
/// out of the underlying collection (what Iterator.remove() does).
/// </summary>
public sealed class SnapshotIterator<T> : IRemovableIterator<T>
{
    private readonly T[] items;
    private readonly Action<T, int> remove;
    private int pos;
    private int removed;
    private bool canRemove;

    public SnapshotIterator(IEnumerable<T> source, Action<T, int> remove)
    {
        items = source.ToArray();
        this.remove = remove;
    }

    public bool HasNext() => pos < items.Length;

    public T Next()
    {
        if (pos >= items.Length) throw new InvalidOperationException("NoSuchElementException");
        canRemove = true;
        return items[pos++];
    }

    public void Remove()
    {
        if (!canRemove) throw new InvalidOperationException("IllegalStateException");
        canRemove = false;
        // index in the live list: elements before it that were already removed have shifted it down
        remove(items[pos - 1], pos - 1 - removed);
        removed++;
    }

    public IEnumerator<T> GetEnumerator()
    {
        while (HasNext()) yield return Next();
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class JavaIterators
{
    public static int Size<T>(this ICollection<T> c) => c.Count;

    /// <summary>Map.putAll.</summary>
    public static void PutAll<K, V>(this IDictionary<K, V> m, IEnumerable<KeyValuePair<K, V>> from) where K : notnull
    {
        foreach (var kv in from.ToList()) m[kv.Key] = kv.Value;
    }

    public static IRemovableIterator<T> Iterator<T>(this ICollection<T> c) =>
        c is IList<T> list
            ? new SnapshotIterator<T>(c, (_, i) => list.RemoveAt(i))
            : new SnapshotIterator<T>(c, (x, _) => c.Remove(x));

    public static IRemovableIterator<KeyValuePair<K, V>> Iterator<K, V>(this IDictionary<K, V> d) =>
        new SnapshotIterator<KeyValuePair<K, V>>(d, (kv, _) => d.Remove(kv.Key));

    public static IRemovableIterator<K> KeysIterator<K, V>(this IDictionary<K, V> d) =>
        new SnapshotIterator<K>(d.Keys, (k, _) => d.Remove(k));

    public static IRemovableIterator<V> ValuesIterator<K, V>(this IDictionary<K, V> d) =>
        new SnapshotIterator<KeyValuePair<K, V>>(d, (kv, _) => d.Remove(kv.Key)) is var it
            ? new ValueIterator<K, V>(it) : throw new InvalidOperationException();

    private sealed class ValueIterator<K, V>(SnapshotIterator<KeyValuePair<K, V>> inner) : IRemovableIterator<V>
    {
        public bool HasNext() => inner.HasNext();
        public V Next() => inner.Next().Value;
        public void Remove() => inner.Remove();
        public IEnumerator<V> GetEnumerator() { while (HasNext()) yield return Next(); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}


/// <summary>java.util.LinkedList / ArrayDeque / Deque: a list with Java's queue and deque methods.</summary>
public class JavaLinkedList<T> : List<T>
{
    public JavaLinkedList() { }

    public JavaLinkedList(IEnumerable<T> items) : base(items) { }

    public JavaLinkedList(int capacity) : base(capacity) { }

    public void AddFirst(T x) => Insert(0, x);

    public void AddLast(T x) => Add(x);

    public bool OfferFirst(T x) { AddFirst(x); return true; }

    public bool OfferLast(T x) { Add(x); return true; }

    public bool Offer(T x) { Add(x); return true; }

    public void Push(T x) => AddFirst(x);

    public T Pop() => RemoveFirst();

    public T GetFirst() => Count == 0 ? throw new InvalidOperationException("NoSuchElementException") : this[0];

    public T GetLast() => Count == 0 ? throw new InvalidOperationException("NoSuchElementException") : this[Count - 1];

    public T Element() => GetFirst();

    public T RemoveFirst()
    {
        T x = GetFirst();
        RemoveAt(0);
        return x;
    }

    public T RemoveLast()
    {
        T x = GetLast();
        RemoveAt(Count - 1);
        return x;
    }

    /// <summary>Queue.remove(): the head.</summary>
    public T Remove() => RemoveFirst();

    public T? PeekFirst() => Count == 0 ? default : this[0];

    public T? PeekLast() => Count == 0 ? default : this[Count - 1];

    public T? Peek() => PeekFirst();

    public T? PollFirst() => Count == 0 ? default : RemoveFirst();

    public T? PollLast() => Count == 0 ? default : RemoveLast();

    public T? Poll() => PollFirst();

    public IRemovableIterator<T> DescendingIterator()
    {
        var snap = Enumerable.Range(0, Count).Reverse().Select(i => this[i]).ToList();
        return new SnapshotIterator<T>(snap, (x, _) => base.Remove(x));
    }
}

/// <summary>java.util.LinkedHashSet: a set that iterates in insertion order.</summary>
public class JavaLinkedHashSet<T> : ICollection<T>, IReadOnlyCollection<T> where T : notnull
{
    private readonly OrderedDictionary<T, bool> items = new();

    public JavaLinkedHashSet() { }

    public JavaLinkedHashSet(IEnumerable<T> src) { foreach (var x in src) Add(x); }

    public JavaLinkedHashSet(int capacity) { }

    public int Count => items.Count;

    public bool IsReadOnly => false;

    public bool Add(T x) => items.TryAdd(x, true);

    void ICollection<T>.Add(T x) => Add(x);

    public bool Remove(T x) => items.Remove(x);

    public bool Contains(T x) => items.ContainsKey(x);

    public void Clear() => items.Clear();

    public void CopyTo(T[] array, int index) => items.Keys.CopyTo(array, index);

    public IEnumerator<T> GetEnumerator() => items.Keys.GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>java.util.EnumMap: iterates in the order of the enum constants.</summary>
public class JavaEnumMap<K, V> : SortedDictionary<K, V> where K : JavaEnum<K>
{
    private sealed class ByOrdinal : IComparer<K>
    {
        public int Compare(K? a, K? b) => a!.Ordinal().CompareTo(b!.Ordinal());
    }

    public JavaEnumMap() : base(new ByOrdinal()) { }

    public JavaEnumMap(Type _) : this() { }

    public JavaEnumMap(IDictionary<K, V> m) : base(m, new ByOrdinal()) { }
}
