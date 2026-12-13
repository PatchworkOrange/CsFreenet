using System.Collections;
using System.Runtime.CompilerServices;
using System.Text;
using Freenet.Compat;

namespace Freenet.Support;

public static class ListUtils
{
    /// <summary>Removes o by moving the last element into its slot (O(1) apart from the search; reorders).</summary>
    public static bool RemoveBySwapLast<E>(IList<E> a, object? o)
    {
        int idx = -1;
        for (int i = 0; i < a.Count; i++)
        {
            if (Equals(o, a[i]))
            {
                idx = i;
                break;
            }
        }
        if (idx == -1) return false;
        RemoveBySwapLast(a, idx);
        return true;
    }

    /// <summary>Removes the element at idx by moving the last element into its slot; returns the moved element.</summary>
    public static E RemoveBySwapLast<E>(IList<E> a, int idx)
    {
        int size = a.Count;
        if (idx < 0 || idx >= size) throw new ArgumentOutOfRangeException(nameof(idx), idx + " out of range [0;" + size + ")");
        E moved = a[size - 1];
        a.RemoveAt(size - 1);
        if (idx != size - 1) a[idx] = moved;
        return moved;
    }

    public sealed class RandomRemoveResult<E>
    {
        public readonly E removed;
        public readonly E moved;

        internal RandomRemoveResult(E removed, E moved)
        {
            this.removed = removed;
            this.moved = moved;
        }
    }

    /// <summary>Removes a random element by swap-last; null if empty.</summary>
    public static RandomRemoveResult<E>? RemoveRandomBySwapLast<E>(JavaRandom random, IList<E> a)
    {
        int size = a.Count;
        if (size == 0) return null;
        if (size == 1)
        {
            E only = a[0];
            a.RemoveAt(0);
            return new RandomRemoveResult<E>(only, only);
        }
        int idx = random.NextInt(size);
        E removed = a[idx];
        return new RandomRemoveResult<E>(removed, RemoveBySwapLast(a, idx));
    }

    public static E? RemoveRandomBySwapLastSimple<E>(JavaRandom random, IList<E> a)
    {
        int size = a.Count;
        if (size == 0) return default;
        if (size == 1)
        {
            E only = a[0];
            a.RemoveAt(0);
            return only;
        }
        int idx = random.NextInt(size);
        E removed = a[idx];
        RemoveBySwapLast(a, idx);
        return removed;
    }
}

public class MutableBoolean
{
    public bool value;
}

/// <summary>Iterates an array, in a random order if a random source is given (an incremental Fisher-Yates shuffle).</summary>
public class RandomArrayIterator<E> : IEnumerator<E>
{
    private readonly E[] array;
    private readonly int[] indices;
    private JavaRandom? random;
    private int i;
    private E current = default!;

    public RandomArrayIterator(E[] array, JavaRandom? random)
    {
        this.array = array;
        indices = new int[array.Length];
        for (int k = 0; k < indices.Length; k++) indices[k] = k;
        Reset(random);
    }

    public RandomArrayIterator(E[] array) : this(array, null) { }

    public void Reset(JavaRandom? random)
    {
        this.random = random;
        i = 0;
    }

    public bool HasNext() => i < indices.Length;

    public E Next()
    {
        if (!HasNext()) throw new InvalidOperationException("NoSuchElementException");
        if (random != null) ShuffleStep();
        return array[indices[i++]];
    }

    /// <summary>Iterator.remove(): not supported.</summary>
    public void Remove() => throw new NotSupportedException();

    private void ShuffleStep()
    {
        int j = random!.NextInt(indices.Length - i) + i;
        (indices[j], indices[i]) = (indices[i], indices[j]);
    }

    public bool MoveNext()
    {
        if (!HasNext()) return false;
        current = Next();
        return true;
    }

    public E Current => current;

    object? IEnumerator.Current => current;

    void IEnumerator.Reset() => Reset(random);

    public void Dispose() { }
}

/// <summary>Remembers when the last N sequence numbers were sent (oldest inserted are dropped first).</summary>
public class SentTimeCache
{
    private readonly int maxSize;
    private readonly Dictionary<int, LinkedListNode<KeyValuePair<int, long>>> map = new();
    private readonly LinkedList<KeyValuePair<int, long>> order = new();

    public SentTimeCache(int maxSize)
    {
        if (maxSize <= 0) throw new ArgumentException("Negative or zero maxSize");
        this.maxSize = maxSize;
    }

    public void Report(int seqnum, long time)
    {
        lock (this)
        {
            // LinkedHashMap in insertion order: replacing a value keeps the original position.
            if (map.TryGetValue(seqnum, out var node))
            {
                node.Value = new KeyValuePair<int, long>(seqnum, time);
                return;
            }
            map[seqnum] = order.AddLast(new KeyValuePair<int, long>(seqnum, time));
            if (map.Count > maxSize)
            {
                var eldest = order.First!;
                order.RemoveFirst();
                map.Remove(eldest.Value.Key);
            }
        }
    }

    public void Sent(int seqnum) => Report(seqnum, Java.CurrentTimeMillis());

    /// <summary>The time the sequence number was sent (removing it), or -1.</summary>
    public long QueryAndRemove(int seqnum)
    {
        lock (this)
        {
            if (!map.Remove(seqnum, out var node)) return -1;
            order.Remove(node);
            return node.Value.Value;
        }
    }

    internal int Size()
    {
        lock (this) return map.Count;
    }
}

/// <summary>A sorted set of ints backed by a sorted array list. Deprecated in Java.</summary>
[Obsolete("Use SortedSet<int>.")]
public class SortedIntSet : IEnumerable<int>
{
    private readonly List<int> data;

    public SortedIntSet()
    {
        data = new List<int>();
    }

    public SortedIntSet(int[] input)
    {
        for (int i = 1; i < input.Length; i++)
            if (input[i - 1] > input[i]) throw new InvalidOperationException("Input must be sorted");
        data = new List<int>(input);
    }

    public int Size()
    {
        lock (this) return data.Count;
    }

    /// <summary>The first element, or -1 if empty.</summary>
    public int GetFirst()
    {
        lock (this) return data.Count == 0 ? -1 : data[0];
    }

    public int GetLast()
    {
        lock (this) return data.Count == 0 ? -1 : data[^1];
    }

    public bool IsEmpty()
    {
        lock (this) return data.Count == 0;
    }

    public bool Contains(int num)
    {
        lock (this) return data.BinarySearch(num) >= 0;
    }

    public bool Remove(int item)
    {
        lock (this)
        {
            int x = data.BinarySearch(item);
            if (x < 0) return false;
            data.RemoveAt(x);
            return true;
        }
    }

    /// <summary>Adds num if absent; returns whether it was added.</summary>
    public bool Push(int num)
    {
        lock (this)
        {
            int x = data.BinarySearch(num);
            if (x >= 0) return false;
            data.Insert(~x, num);
            return true;
        }
    }

    /// <summary>Adds num; throws if present.</summary>
    public void Add(int num)
    {
        lock (this)
        {
            int x = data.BinarySearch(num);
            if (x >= 0) throw new ArgumentException("already exists");
            data.Insert(~x, num);
        }
    }

    public int RemoveFirst()
    {
        int val = GetFirst();
        Remove(val);
        return val;
    }

    public void Clear()
    {
        lock (this) data.Clear();
    }

    public int[] ToIntArray()
    {
        lock (this) return data.ToArray();
    }

    public int[] ToArrayRaw() => ToIntArray();

    public int First() => GetFirst();

    public int Last() => GetLast();

    public IEnumerator<int> GetEnumerator() => data.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A set of disjoint, merged int ranges (inclusive bounds).</summary>
public class SparseBitmap : IEnumerable<int[]>
{
    // Disjoint ranges sorted by start.
    private readonly List<(int start, int end)> ranges = new();

    public SparseBitmap() { }

    public SparseBitmap(SparseBitmap original)
    {
        foreach (int[] range in original) Add(range[0], range[1]);
    }

    /// <summary>Index of the first range with start >= key (lower bound).</summary>
    private int LowerBound(long key)
    {
        int lo = 0, hi = ranges.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (ranges[mid].start < key) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>The index range [from, to) of ranges overlapping (or, with includeTouching, adjacent to) [start, end].</summary>
    private (int from, int to) Overlaps(int start, int end, bool includeTouching)
    {
        int from = LowerBound(start);
        if (from > 0)
        {
            var lower = ranges[from - 1];
            if (lower.end >= (includeTouching ? (long)start - 1 : start)) from--;
        }
        // Ranges with start < end + 1, or <= end + 1 when touching.
        int to = LowerBound(includeTouching ? (long)end + 2 : (long)end + 1);
        return (from, System.Math.Max(from, to));
    }

    public void Add(int start, int end)
    {
        if (start > end) throw new ArgumentException("Tried adding bad range. Start: " + start + ", end: " + end);
        var (from, to) = Overlaps(start, end, true);
        if (to > from)
        {
            if (ranges[from].start < start) start = ranges[from].start;
            if (ranges[to - 1].end > end) end = ranges[to - 1].end;
            ranges.RemoveRange(from, to - from);
        }
        ranges.Insert(from, (start, end));
    }

    public void Clear() => ranges.Clear();

    /// <summary>Whether every value in [start, end] is in the set.</summary>
    public bool Contains(int start, int end)
    {
        if (start > end) throw new ArgumentException("Tried checking bad range. Start: " + start + ", end: " + end);
        // floor: the last range with range.start <= start.
        int idx = LowerBound((long)start + 1) - 1;
        return idx >= 0 && ranges[idx].end >= end;
    }

    public void Remove(int start, int end)
    {
        if (start > end) throw new ArgumentException("Removing bad range. Start: " + start + ", end: " + end);
        var (from, to) = Overlaps(start, end, false);
        var toAdd = new List<(int, int)>();
        for (int i = from; i < to; i++)
        {
            var range = ranges[i];
            if (range.start < start)
            {
                toAdd.Add((range.start, start - 1));
                if (range.end > end) toAdd.Add((end + 1, range.end));
            }
            else if (range.end > end)
            {
                toAdd.Add((end + 1, range.end));
            }
        }
        ranges.RemoveRange(from, to - from);
        ranges.InsertRange(from, toAdd);
    }

    public IEnumerator<int[]> GetEnumerator()
    {
        foreach (var r in ranges.ToArray()) yield return [r.start, r.end];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool IsEmpty() => ranges.Count == 0;

    public override string ToString()
    {
        var s = new StringBuilder();
        foreach (var r in ranges)
        {
            if (s.Length != 0) s.Append(", ");
            s.Append(r.start).Append("->").Append(r.end);
        }
        return s.ToString();
    }

    /// <summary>How many values in [start, end] are not in the set.</summary>
    public int NotOverlapping(int start, int end)
    {
        int count = end - start + 1;
        var (from, to) = Overlaps(start, end, false);
        for (int i = from; i < to; i++)
        {
            var range = ranges[i];
            if (range.end < start || range.start > end) throw new InvalidOperationException();
            int overlap = range.end - range.start + 1;
            if (range.start < start) overlap -= start - range.start;
            if (range.end > end) overlap -= range.end - end;
            count -= overlap;
        }
        return count;
    }
}

/// <summary>Values with timestamps, sorted by time; one entry per value.</summary>
public class TimeSortedHashtable<T> where T : IComparable<T>
{
    private sealed class Element(long t, T? v)
    {
        internal long time = t;
        internal readonly T? value = v;
    }

    private static int Compare(Element a, Element o)
    {
        if (a.time > o.time) return 1;
        if (a.time < o.time) return -1;
        bool an = a.value == null, on = o.value == null;
        if (an && on) return 0;
        if (an) return 1; // a null value sorts after every value with the same time
        if (on) return -1;
        return a.value!.CompareTo(o.value!);
    }

    private readonly SortedSet<Element> elements = new(Comparer<Element>.Create(Compare));
    private readonly Dictionary<T, Element> valueToElement = new();

    public void Push(T value, long now)
    {
        ArgumentNullException.ThrowIfNull(value);
        lock (this)
        {
            if (!valueToElement.TryGetValue(value, out Element? e))
            {
                e = new Element(now, value);
                elements.Add(e);
                valueToElement[value] = e;
            }
            else
            {
                elements.Remove(e);
                e.time = now;
                elements.Add(e);
            }
        }
    }

    public int Size() => elements.Count;

    public bool RemoveValue(T value)
    {
        lock (this)
        {
            if (!valueToElement.Remove(value, out Element? e)) return false;
            elements.Remove(e);
            return true;
        }
    }

    public bool ContainsValue(T key)
    {
        lock (this) return valueToElement.ContainsKey(key);
    }

    /// <summary>
    /// The value's time, or -1. As in Java this also drops the value from the lookup table, but
    /// not from the time-sorted set (no callers use it).
    /// </summary>
    public long GetTime(T value)
    {
        lock (this) return valueToElement.Remove(value, out Element? e) ? e.time : -1;
    }

    /// <summary>The number of values with a time strictly after t.</summary>
    public int CountValuesAfter(long t)
    {
        lock (this) return elements.Count(e => e.time > t);
    }

    /// <summary>Removes the values with a time at or before t.</summary>
    public void RemoveBefore(long t)
    {
        lock (this)
        {
            var old = elements.TakeWhile(e => e.time <= t).ToList();
            foreach (var e in old)
            {
                elements.Remove(e);
                valueToElement.Remove(e.value!);
            }
        }
    }

    /// <summary>Fills valuesArray with the values after timestamp (in time order); returns { valuesArray, long[] times }.</summary>
    public object[] PairsAfter(long timestamp, T[] valuesArray)
    {
        lock (this)
        {
            var s = elements.Where(e => e.time > timestamp).ToList();
            var timeArray = new long[s.Count];
            int i = 0;
            foreach (var e in s)
            {
                timeArray[i] = e.time;
                valuesArray[i] = e.value!;
                i++;
            }
            return [valuesArray, timeArray];
        }
    }
}

/// <summary>A set using reference identity rather than Equals.</summary>
public class IdentityHashSet<T> : HashSet<T> where T : class
{
    public IdentityHashSet() : base(ReferenceEqualityComparer.Instance) { }
}

/// <summary>
/// A set whose members can be garbage collected. Membership is by reference identity
/// (Java's WeakHashSet uses equals(), but its users only store listeners and peers, which use
/// identity anyway).
/// </summary>
public class WeakHashSet<E> : IEnumerable<E> where E : class
{
    private static readonly object placeholder = new();
    private readonly ConditionalWeakTable<E, object> map = new();

    public bool Add(E key)
    {
        lock (map) return map.TryAdd(key, placeholder);
    }

    public void Clear()
    {
        lock (map) map.Clear();
    }

    public bool Contains(E key)
    {
        lock (map) return map.TryGetValue(key, out _);
    }

    public bool IsEmpty() => Size() == 0;

    public bool Remove(E key)
    {
        lock (map) return map.Remove(key);
    }

    public int Size()
    {
        lock (map) return ((IEnumerable<KeyValuePair<E, object>>)map).Count();
    }

    public E[] ToArray()
    {
        lock (map) return ((IEnumerable<KeyValuePair<E, object>>)map).Select(kv => kv.Key).ToArray();
    }

    public IEnumerator<E> GetEnumerator() => ((IEnumerable<E>)ToArray()).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Counts occurrences of strings, e.g. reject reasons.</summary>
public class StringCounter
{
    private sealed class Item(string s)
    {
        internal readonly string str = s;
        internal int counter;
    }

    private readonly Dictionary<string, Item> map = new();

    public void Inc(string s)
    {
        lock (this)
        {
            if (!map.TryGetValue(s, out Item? item))
            {
                item = new Item(s) { counter = 1 };
                map[s] = item;
            }
            else
            {
                item.counter++;
            }
        }
    }

    public int Get(string s)
    {
        lock (this) return map.TryGetValue(s, out Item? item) ? item.counter : 0;
    }

    private Item[] SortedItems(bool ascending)
    {
        lock (this)
        {
            Item[] items = map.Values.ToArray();
            Array.Sort(items, (a, b) =>
            {
                int ret = a.counter > b.counter ? 1 : a.counter < b.counter ? -1 : string.CompareOrdinal(a.str, b.str);
                return ascending ? ret : -ret;
            });
            return items;
        }
    }

    /// <summary>"string\tcount" lines, most frequent first.</summary>
    public string ToLongString()
    {
        Item[] items = SortedItems(false);
        if (items.Length == 0) return "";
        var sb = new StringBuilder();
        foreach (Item it in items) sb.Append(it.str).Append('\t').Append(it.counter).Append('\n');
        sb.Length--;
        return sb.ToString();
    }

    public int ToTableRows(HTMLNode table)
    {
        Item[] items = SortedItems(false);
        foreach (Item it in items)
        {
            HTMLNode row = table.AddChild("tr");
            row.AddChild("td", it.counter + " ");
            row.AddChild("td", it.str);
        }
        return items.Length;
    }
}
