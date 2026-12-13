using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text;
using Freenet.Compat;

namespace Freenet.Support;

/// <summary>
/// A thread-safe map from keys to immutable lists of values; each update replaces a key's list
/// atomically.
/// </summary>
public class MultiValueTable<K, V> where K : notnull
{
    private static readonly IReadOnlyList<V> Empty = Array.Empty<V>();
    private readonly ConcurrentDictionary<K, IReadOnlyList<V>> table;

    public MultiValueTable()
    {
        table = new ConcurrentDictionary<K, IReadOnlyList<V>>();
    }

    public MultiValueTable(int initialSize)
    {
        table = new ConcurrentDictionary<K, IReadOnlyList<V>>(Environment.ProcessorCount, System.Math.Max(initialSize, 1));
    }

    [Obsolete("The second argument is unused.")]
    public MultiValueTable(int initialSize, int unused) : this(initialSize) { }

    public static MultiValueTable<K, V> From(K[] keys, V[] values)
    {
        if (keys.Length != values.Length)
            throw new ArgumentException(string.Format("keys and values must contain the same number of values, but there are {0} keys and {1} values", keys.Length, values.Length));
        var t = new MultiValueTable<K, V>(keys.Length);
        for (int i = 0; i < keys.Length; i++) t.Put(keys[i], values[i]);
        return t;
    }

    public static MultiValueTable<K, V> From(K key, params V[] values) => From(key, (IEnumerable<V>)values);

    public static MultiValueTable<K, V> From(K key, IEnumerable<V> values)
    {
        var t = new MultiValueTable<K, V>(1);
        t.PutAll(key, values);
        return t;
    }

    private static IReadOnlyList<V> Freeze(List<V> l) => new ReadOnlyCollection<V>(l);

    public void Put(K key, V value) =>
        table.AddOrUpdate(key, _ => Freeze([value]), (_, prev) =>
        {
            var result = new List<V>(prev.Count + 1);
            result.AddRange(prev);
            result.Add(value);
            return Freeze(result);
        });

    public void PutAll(K key, IEnumerable<V> elements)
    {
        var add = elements.ToList();
        table.AddOrUpdate(key, _ => Freeze(new List<V>(add)), (_, prev) =>
        {
            var result = new List<V>(prev.Count + add.Count);
            result.AddRange(prev);
            result.AddRange(add);
            return Freeze(result);
        });
    }

    [Obsolete("Use GetFirst.")]
    public V? Get(K key) => GetFirst(key);

    public V? GetFirst(K key) => table.TryGetValue(key, out var list) && list.Count > 0 ? list[0] : default;

    public bool ContainsKey(K key) => table.ContainsKey(key);

    public bool ContainsElement(K key, V value) => table.TryGetValue(key, out var list) && list.Contains(value);

    [Obsolete("Use GetAllAsList.")]
    public IEnumeration<V> GetAll(K key) => new ListEnumeration<V>(GetAllAsList(key));

    public IReadOnlyList<V> GetAllAsList(K key) => table.TryGetValue(key, out var list) ? list : Empty;

    public IEnumerable<V> IterateAll(K key) => GetAllAsList(key);

    public int CountAll(K key) => GetAllAsList(key).Count;

    [Obsolete("Returns a copy of the list.")]
    public object? GetSync(K key) => table.TryGetValue(key, out var l) ? new List<V>(l) : null;

    [Obsolete("Use GetAllAsList.")]
    public object?[]? GetArray(K key) => table.TryGetValue(key, out var l) ? l.Cast<object?>().ToArray() : null;

    public void Remove(K key) => table.TryRemove(key, out _);

    public bool IsEmpty() => table.IsEmpty;

    public int Size() => table.Count;

    public void Clear() => table.Clear();

    /// <summary>entrySet(): each key with its (read-only) list of values.</summary>
    public IEnumerator<KeyValuePair<K, IList<V>>> GetEnumerator()
    {
        foreach (var kv in table) yield return new KeyValuePair<K, IList<V>>(kv.Key, (IList<V>)kv.Value);
    }

    /// <summary>Removes the first occurrence of value under key; drops the key if its list empties.</summary>
    public bool RemoveElement(K key, V value)
    {
        while (true)
        {
            if (!table.TryGetValue(key, out var prev)) return false;
            int idx = -1;
            for (int i = 0; i < prev.Count; i++)
            {
                if (Equals(prev[i], value))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0) return false;
            if (prev.Count == 1)
            {
                if (table.TryRemove(new KeyValuePair<K, IReadOnlyList<V>>(key, prev))) return true;
                continue;
            }
            var result = new List<V>(prev.Count - 1);
            for (int i = 0; i < prev.Count; i++)
                if (i != idx) result.Add(prev[i]);
            if (table.TryUpdate(key, Freeze(result), prev)) return true;
        }
    }

    [Obsolete("Use KeySet.")]
    public IEnumeration<K> Keys() => new ListEnumeration<K>(KeySet().ToList());

    /// <summary>A snapshot of the keys.</summary>
    public IReadOnlySet<K> KeySet() => new HashSet<K>(table.Keys);

    [Obsolete("Use Values.")]
    public IEnumeration<V> Elements() => new ListEnumeration<V>(Values());

    /// <summary>A snapshot of all values.</summary>
    public IReadOnlyList<V> Values()
    {
        var all = new List<V>();
        foreach (var l in table.Values) all.AddRange(l);
        return all.AsReadOnly();
    }

    /// <summary>A snapshot of the entries.</summary>
    public IReadOnlyCollection<KeyValuePair<K, IReadOnlyList<V>>> EntrySet() => table.ToArray();

    public override string ToString()
    {
        var sb = new StringBuilder("[MultiValueTable table={");
        bool first = true;
        foreach (var kv in table)
        {
            if (!first) sb.Append(", ");
            first = false;
            sb.Append(kv.Key).Append("=[").Append(string.Join(", ", kv.Value)).Append(']');
        }
        return sb.Append("}]").ToString();
    }
}

/// <summary>A java.util.Enumeration over a list.</summary>
public sealed class ListEnumeration<T>(IReadOnlyList<T> list) : IEnumeration<T>
{
    private int i;

    public bool HasMoreElements() => i < list.Count;

    public T NextElement() => i < list.Count ? list[i++] : throw new NoSuchElementException();
}

/// <summary>Static factories of MultiValueTable with inferred type arguments (Java's MultiValueTable.from).</summary>
public static class MultiValueTable
{
    public static MultiValueTable<K, V> From<K, V>(K[] keys, V[] values) where K : notnull => MultiValueTable<K, V>.From(keys, values);

    public static MultiValueTable<K, V> From<K, V>(K key, params V[] values) where K : notnull => MultiValueTable<K, V>.From(key, values);

    public static MultiValueTable<K, V> From<K, V>(K key, IEnumerable<V> values) where K : notnull => MultiValueTable<K, V>.From(key, values);
}
