using Freenet.Compat;

namespace Freenet.Support;

/// <summary>
/// A map with least-recently-pushed ordering: Push moves a key to the top, Pop removes the
/// oldest. Thread-safe.
/// </summary>
public class LRUMap<K, V> where K : notnull
{
    private static volatile bool logMINOR;

    static LRUMap()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(LRUMap<K, V>))));
    }

    private readonly DoublyLinkedListImpl<QItem> list = new();
    private readonly IDictionary<K, QItem> hash;

    public LRUMap()
    {
        hash = new Dictionary<K, QItem>();
    }

    private LRUMap(IDictionary<K, QItem> map)
    {
        hash = map;
    }

    /// <summary>A map backed by a sorted tree, so it is safe against hash-collision attacks.</summary>
    public static LRUMap<K, V> CreateSafeMap() => new(new SortedDictionary<K, QItem>(JavaComparer<K>.Natural));

    public static LRUMap<K, V> CreateSafeMap(IComparer<K> comparator) => new(new SortedDictionary<K, QItem>(comparator));

    /// <summary>Adds or moves the key to the top; returns the old value, if any.</summary>
    public V? Push(K key, V value)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (this)
        {
            V? old = default;
            if (!hash.TryGetValue(key, out QItem? insert))
            {
                insert = new QItem(key, value);
                hash[key] = insert;
            }
            else
            {
                old = insert.value;
                insert.value = value;
                list.Remove(insert);
            }
            if (logMINOR) Logger.Minor(this, "Pushed " + insert + " ( " + key + ' ' + value + " )");
            list.Unshift(insert);
            return old;
        }
    }

    /// <summary>Removes the least recently pushed key.</summary>
    public K? PopKey()
    {
        lock (this)
        {
            if (list.IsEmpty()) return default;
            K k = list.Pop()!.obj;
            hash.Remove(k, out QItem? q);
            return q!.obj;
        }
    }

    /// <summary>Removes the least recently pushed key, returning its value.</summary>
    public V? PopValue()
    {
        lock (this)
        {
            if (list.IsEmpty()) return default;
            K k = list.Pop()!.obj;
            hash.Remove(k, out QItem? q);
            return q!.value;
        }
    }

    public V? PeekValue()
    {
        lock (this) return list.IsEmpty() ? default : hash[list.Tail()!.obj].value;
    }

    public K? PeekKey()
    {
        lock (this) return list.IsEmpty() ? default : hash[list.Tail()!.obj].obj;
    }

    public int Size() => list.Size();

    public bool RemoveKey(K key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (this)
        {
            if (hash.Remove(key, out QItem? i))
            {
                list.Remove(i);
                return true;
            }
            return false;
        }
    }

    public bool ContainsKey(K key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (this) return hash.ContainsKey(key);
    }

    public V? Get(K key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (this) return hash.TryGetValue(key, out QItem? q) ? q.value : default;
    }

    /// <summary>Keys from least to most recently pushed.</summary>
    public IEnumeration<K> Keys() => new MappedEnumeration<K>(this, q => q.obj);

    /// <summary>Values from least to most recently pushed.</summary>
    public IEnumeration<V> Values() => new MappedEnumeration<V>(this, q => q.value);

    private sealed class MappedEnumeration<R>(LRUMap<K, V> map, Func<QItem, R> f) : IEnumeration<R>
    {
        private readonly IEnumeration<QItem> source = map.list.ReverseElements();

        public bool HasMoreElements()
        {
            lock (map) return source.HasMoreElements();
        }

        public R NextElement()
        {
            lock (map) return f(source.NextElement());
        }
    }

    public sealed class QItem : DoublyLinkedListImpl<QItem>.Item
    {
        public K obj;
        public V value;

        public QItem(K key, V val)
        {
            obj = key;
            value = val;
        }

        public override string ToString() => Atomic.ObjectToString(this) + ": " + obj + ' ' + value;
    }

    public bool IsEmpty() => list.IsEmpty();

    public void ValuesToArray(V[] entries)
    {
        lock (this)
        {
            var values = Values();
            int i = 0;
            while (values.HasMoreElements()) entries[i++] = values.NextElement();
        }
    }

    public void Clear()
    {
        lock (this)
        {
            list.Clear();
            hash.Clear();
        }
    }
}

/// <summary>A queue of distinct items in least-recently-pushed order. Thread-safe.</summary>
public class LRUQueue<T> where T : notnull
{
    private readonly DoublyLinkedListImpl<QItem> list = new();
    private readonly Dictionary<T, QItem> hash = new();

    /// <summary>Adds or moves the item to the top (most recent).</summary>
    public void Push(T obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        lock (this)
        {
            if (!hash.TryGetValue(obj, out QItem? insert))
            {
                insert = new QItem(obj);
                hash[obj] = insert;
            }
            else
            {
                list.Remove(insert);
            }
            list.Unshift(insert);
        }
    }

    /// <summary>Adds or moves the item to the bottom (least recent).</summary>
    public void PushLeast(T obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        lock (this)
        {
            if (!hash.TryGetValue(obj, out QItem? insert))
            {
                insert = new QItem(obj);
                hash[obj] = insert;
            }
            else
            {
                list.Remove(insert);
            }
            list.Push(insert);
        }
    }

    /// <summary>Removes the least recently pushed item.</summary>
    public T? Pop()
    {
        lock (this)
        {
            if (list.IsEmpty()) return default;
            T o = list.Pop()!.obj;
            hash.Remove(o, out QItem? q);
            return q!.obj;
        }
    }

    public int Size() => list.Size();

    public bool Remove(T obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        lock (this)
        {
            if (hash.Remove(obj, out QItem? i))
            {
                list.Remove(i);
                return true;
            }
            return false;
        }
    }

    public bool Contains(T obj)
    {
        lock (this) return hash.ContainsKey(obj);
    }

    /// <summary>Items from least to most recently pushed (not thread-safe, as in Java).</summary>
    public IEnumeration<T> Elements() => new ItemEnumeration(list.ReverseElements());

    private sealed class ItemEnumeration(IEnumeration<QItem> source) : IEnumeration<T>
    {
        public bool HasMoreElements() => source.HasMoreElements();

        public T NextElement() => source.NextElement().obj;
    }

    private sealed class QItem(T obj) : DoublyLinkedListImpl<QItem>.Item
    {
        public readonly T obj = obj;
    }

    /// <summary>The items in no particular order.</summary>
    public T[] ToArray()
    {
        lock (this) return hash.Keys.ToArray();
    }

    /// <summary>Collection.toArray(E[]): fills array if it is big enough (nulling the next slot), else allocates.</summary>
    /// <summary>toArray(new T[n]) as the translator spells it.</summary>
    public TT[] JToArray<TT>() => ToArray().Cast<TT>().ToArray();

    public T[] ToArray(T[] array)
    {
        lock (this)
        {
            if (array.Length < hash.Count) return hash.Keys.ToArray();
            hash.Keys.CopyTo(array, 0);
            if (array.Length > hash.Count) array[hash.Count] = default!;
            return array;
        }
    }

    /// <summary>As ToArrayOrdered(), into array, which must be exactly the queue's size.</summary>
    public T[] ToArrayOrdered(T[] array)
    {
        lock (this)
        {
            array = ToArray(array);
            int listSize = list.Size();
            if (array.Length != listSize) throw new InvalidOperationException("array.length=" + array.Length + " but list.size=" + listSize);
            int x = 0;
            for (var e = list.ReverseElements(); e.HasMoreElements();) array[x++] = e.NextElement().obj;
            return array;
        }
    }

    /// <summary>The items from least to most recently pushed.</summary>
    public T[] ToArrayOrdered()
    {
        lock (this)
        {
            var array = new T[list.Size()];
            int x = 0;
            for (var e = list.ReverseElements(); e.HasMoreElements();) array[x++] = e.NextElement().obj;
            return array;
        }
    }

    public bool IsEmpty()
    {
        lock (this) return hash.Count == 0;
    }

    public void Clear()
    {
        lock (this)
        {
            list.Clear();
            hash.Clear();
        }
    }

    /// <summary>The queued instance equal to obj, or null.</summary>
    public T? Get(T obj)
    {
        lock (this) return hash.TryGetValue(obj, out QItem? val) ? val.obj : default;
    }
}

/// <summary>A size-limited LRU cache with optional expiry. Not thread-safe beyond LRUMap's own locking.</summary>
public sealed class LRUCache<TKey, TValue> where TKey : IComparable<TKey>
{
    private readonly int mSizeLimit;
    private readonly long mExpirationDelay;

    private sealed class Entry
    {
        private readonly TValue mValue;
        private readonly long mExpirationDate;

        public Entry(TValue myValue, long expirationDelay)
        {
            mValue = myValue;
            mExpirationDate = expirationDelay < long.MaxValue ? Java.CurrentTimeMillis() + expirationDelay : long.MaxValue;
        }

        public bool Expired(long time) => mExpirationDate < time;

        public bool Expired() => Expired(Java.CurrentTimeMillis());

        public TValue GetValue() => mValue;
    }

    private readonly LRUMap<TKey, Entry> mCache;

    public LRUCache(int sizeLimit) : this(sizeLimit, long.MaxValue) { }

    public LRUCache(int sizeLimit, long expirationDelay)
    {
        mCache = LRUMap<TKey, Entry>.CreateSafeMap();
        mSizeLimit = sizeLimit;
        mExpirationDelay = expirationDelay;
    }

    private void FreeCapacity(int capacity)
    {
        System.Diagnostics.Debug.Assert(capacity <= mSizeLimit);
        int limit = mSizeLimit - capacity;
        while (mCache.Size() > limit) mCache.PopValue();
    }

    public void Put(TKey key, TValue value)
    {
        mCache.Push(key, new Entry(value, mExpirationDelay));
        FreeCapacity(0);
    }

    public TValue? Get(TKey key)
    {
        Entry? entry = mCache.Get(key);
        if (entry == null) return default;
        if (mExpirationDelay < long.MaxValue && entry.Expired())
        {
            mCache.RemoveKey(key);
            return default;
        }
        mCache.Push(key, entry); // Move the key to the top.
        return entry.GetValue();
    }

    public void Clear() => mCache.Clear();
}
