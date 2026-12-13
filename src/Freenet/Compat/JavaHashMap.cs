using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Freenet.Compat;

/// <summary>
/// A hash map whose iteration order is the same as java.util.HashMap's (OpenJDK 8+).
/// This matters wherever fred serializes a HashMap by iterating it, e.g. manifest metadata:
/// a different order gives different bytes and therefore a different CHK for the same site.
///
/// Emulated: table sizing (default 16, load factor 0.75, copy-constructor sizing, explicit
/// initial capacity), the spread hash (h ^ h&gt;&gt;&gt;16), bucket index, insertion order within
/// a bucket, and the order-preserving lo/hi split on resize. Not emulated: treeified bins
/// (more than 8 colliding keys in one bucket of a table of 64+), whose order can differ.
/// Keys must have Java-compatible hash codes: strings use String.hashCode(); other keys use
/// GetHashCode(), which ported types implement with Java semantics.
/// </summary>
public class JavaHashMap<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private sealed class Node
    {
        public readonly int hash;
        public readonly TKey key;
        public TValue value;
        public Node? next;
        public Node(int hash, TKey key, TValue value, Node? next) { this.hash = hash; this.key = key; this.value = value; this.next = next; }
    }

    private const int DEFAULT_INITIAL_CAPACITY = 16;
    private const int MAXIMUM_CAPACITY = 1 << 30;
    private const float LOAD_FACTOR = 0.75f;

    private Node?[]? table;
    private int size;
    private int threshold;
    private int modCount;
    private readonly IEqualityComparer<TKey> comparer = EqualityComparer<TKey>.Default;

    public JavaHashMap() { }

    public JavaHashMap(int initialCapacity)
    {
        if (initialCapacity < 0) throw new ArgumentException("Illegal initial capacity: " + initialCapacity);
        if (initialCapacity > MAXIMUM_CAPACITY) initialCapacity = MAXIMUM_CAPACITY;
        threshold = TableSizeFor(initialCapacity);
    }

    /// <summary>Equivalent of new HashMap(Map m).</summary>
    public JavaHashMap(IEnumerable<KeyValuePair<TKey, TValue>> m) => PutMapEntries(m);

    private static int TableSizeFor(int cap)
    {
        // Java: -1 >>> numberOfLeadingZeros(cap - 1). Shift counts are masked to 5 bits in both
        // languages, so cap == 1 gives -1 >>> 32 == -1, exactly as in Java.
        int n = -1 >>> System.Numerics.BitOperations.LeadingZeroCount((uint)(cap - 1));
        return n < 0 ? 1 : n >= MAXIMUM_CAPACITY ? MAXIMUM_CAPACITY : n + 1;
    }

    public static int KeyHash(TKey key) => key switch
    {
        string s => Java.StringHashCode(s),
        _ => key.GetHashCode(),
    };

    private static int Spread(TKey key)
    {
        int h = KeyHash(key);
        return h ^ (h >>> 16);
    }

    private void PutMapEntries(IEnumerable<KeyValuePair<TKey, TValue>> m)
    {
        int s = m is ICollection<KeyValuePair<TKey, TValue>> c ? c.Count : m is IReadOnlyCollection<KeyValuePair<TKey, TValue>> rc ? rc.Count : m.Count();
        if (s > 0)
        {
            if (table == null)
            {
                float ft = s / LOAD_FACTOR + 1.0f;
                int t = ft < MAXIMUM_CAPACITY ? (int)ft : MAXIMUM_CAPACITY;
                if (t > threshold) threshold = TableSizeFor(t);
            }
            else
            {
                while (s > threshold && table.Length < MAXIMUM_CAPACITY) Resize();
            }
            foreach (var e in m) PutVal(Spread(e.Key), e.Key, e.Value, false);
        }
    }

    private Node?[] Resize()
    {
        Node?[]? oldTab = table;
        int oldCap = oldTab?.Length ?? 0;
        int oldThr = threshold;
        int newCap, newThr = 0;
        if (oldCap > 0)
        {
            if (oldCap >= MAXIMUM_CAPACITY) { threshold = int.MaxValue; return oldTab!; }
            newCap = oldCap << 1;
            if (newCap < MAXIMUM_CAPACITY && oldCap >= DEFAULT_INITIAL_CAPACITY) newThr = oldThr << 1;
        }
        else if (oldThr > 0) newCap = oldThr;
        else { newCap = DEFAULT_INITIAL_CAPACITY; newThr = (int)(DEFAULT_LOAD_THRESHOLD); }
        if (newThr == 0)
        {
            float ft = newCap * LOAD_FACTOR;
            newThr = newCap < MAXIMUM_CAPACITY && ft < MAXIMUM_CAPACITY ? (int)ft : int.MaxValue;
        }
        threshold = newThr;
        var newTab = new Node?[newCap];
        table = newTab;
        if (oldTab != null)
        {
            for (int j = 0; j < oldCap; ++j)
            {
                Node? e = oldTab[j];
                if (e == null) continue;
                oldTab[j] = null;
                if (e.next == null) { newTab[e.hash & (newCap - 1)] = e; continue; }
                Node? loHead = null, loTail = null, hiHead = null, hiTail = null;
                Node? next;
                do
                {
                    next = e.next;
                    if ((e.hash & oldCap) == 0)
                    {
                        if (loTail == null) loHead = e; else loTail.next = e;
                        loTail = e;
                    }
                    else
                    {
                        if (hiTail == null) hiHead = e; else hiTail.next = e;
                        hiTail = e;
                    }
                } while ((e = next) != null);
                if (loTail != null) { loTail.next = null; newTab[j] = loHead; }
                if (hiTail != null) { hiTail.next = null; newTab[j + oldCap] = hiHead; }
            }
        }
        return newTab;
    }

    private const float DEFAULT_LOAD_THRESHOLD = DEFAULT_INITIAL_CAPACITY * LOAD_FACTOR;

    private bool PutVal(int hash, TKey key, TValue value, bool onlyIfAbsent) => PutVal(hash, key, value, onlyIfAbsent, out _);

    private bool PutVal(int hash, TKey key, TValue value, bool onlyIfAbsent, out TValue? old)
    {
        Node?[] tab = table == null || table.Length == 0 ? Resize() : table;
        int n = tab.Length;
        int i = (n - 1) & hash;
        Node? p = tab[i];
        if (p == null) tab[i] = new Node(hash, key, value, null);
        else
        {
            Node? e = null;
            while (true)
            {
                if (p.hash == hash && comparer.Equals(p.key, key)) { e = p; break; }
                if (p.next == null) { p.next = new Node(hash, key, value, null); break; }
                p = p.next;
            }
            if (e != null)
            {
                old = e.value;
                if (!onlyIfAbsent) e.value = value;
                return true;
            }
        }
        ++modCount;
        if (++size > threshold) Resize();
        old = default;
        return false;
    }

    private Node? GetNode(TKey key)
    {
        if (table == null || table.Length == 0) return null;
        int hash = Spread(key);
        for (Node? e = table[(table.Length - 1) & hash]; e != null; e = e.next)
            if (e.hash == hash && comparer.Equals(e.key, key)) return e;
        return null;
    }

    /// <summary>Java put(): returns the previous value (default if none).</summary>
    public TValue? Put(TKey key, TValue value)
    {
        PutVal(Spread(key), key, value, false, out TValue? old);
        return old;
    }

    public void PutAll(IEnumerable<KeyValuePair<TKey, TValue>> m) => PutMapEntries(m);

    /// <summary>Java get(): default if absent.</summary>
    public TValue? Get(TKey key) => GetNode(key) is { } n ? n.value : default;

    public bool Remove(TKey key) => RemoveNode(key, out _);

    public bool Remove(TKey key, [MaybeNullWhen(false)] out TValue value) => RemoveNode(key, out value);

    private bool RemoveNode(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        value = default;
        if (table == null || table.Length == 0) return false;
        int hash = Spread(key);
        int index = (table.Length - 1) & hash;
        Node? prev = null;
        for (Node? e = table[index]; e != null; prev = e, e = e.next)
        {
            if (e.hash == hash && comparer.Equals(e.key, key))
            {
                if (prev == null) table[index] = e.next; else prev.next = e.next;
                ++modCount;
                --size;
                value = e.value;
                return true;
            }
        }
        return false;
    }

    public int Count => size;

    public bool IsReadOnly => false;

    public bool IsEmpty => size == 0;

    public TValue this[TKey key]
    {
        get => GetNode(key) is { } n ? n.value : throw new KeyNotFoundException(key.ToString());
        set => Put(key, value);
    }

    public ICollection<TKey> Keys => this.Select(e => e.Key).ToList();

    public ICollection<TValue> Values => this.Select(e => e.Value).ToList();

    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;

    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

    public void Add(TKey key, TValue value)
    {
        if (ContainsKey(key)) throw new ArgumentException("Duplicate key: " + key);
        Put(key, value);
    }

    public void Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);

    public bool ContainsKey(TKey key) => GetNode(key) != null;

    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (GetNode(key) is { } n) { value = n.value; return true; }
        value = default;
        return false;
    }

    public void Clear()
    {
        if (table != null && size > 0)
        {
            Array.Clear(table);
            size = 0;
            ++modCount;
        }
    }

    public bool Contains(KeyValuePair<TKey, TValue> item) =>
        GetNode(item.Key) is { } n && EqualityComparer<TValue>.Default.Equals(n.value, item.Value);

    public void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
    {
        foreach (var e in this) array[arrayIndex++] = e;
    }

    public bool Remove(KeyValuePair<TKey, TValue> item) => Contains(item) && Remove(item.Key);

    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
    {
        if (table == null) yield break;
        int expected = modCount;
        foreach (Node? head in table)
        {
            for (Node? e = head; e != null; e = e.next)
            {
                if (modCount != expected) throw new InvalidOperationException("ConcurrentModificationException");
                yield return new KeyValuePair<TKey, TValue>(e.key, e.value);
            }
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
