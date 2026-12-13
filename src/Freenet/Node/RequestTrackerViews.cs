// Java's RequestTracker.getTracker returns HashMap<Long, ? extends UIDTag>; C# generics are
// invariant, so the translated code reads the maps through this view. Lock() is the map itself,
// so locking stays on the same object as everywhere else.
using System.Collections;

namespace Freenet.Node;

public sealed class UidMapView : IEnumerable<KeyValuePair<long, UIDTag>>
{
    private readonly object map;
    private readonly Func<IEnumerable<KeyValuePair<long, UIDTag>>> entries;
    private readonly Func<int> count;

    private UidMapView(object map, Func<IEnumerable<KeyValuePair<long, UIDTag>>> entries, Func<int> count)
    {
        this.map = map;
        this.entries = entries;
        this.count = count;
    }

    public static UidMapView Of<T>(IDictionary<long, T> m) where T : UIDTag =>
        new(m, () => m.Select(kv => new KeyValuePair<long, UIDTag>(kv.Key, kv.Value)), () => m.Count);

    /// <summary>The underlying map (what the Java code synchronizes on).</summary>
    public object Lock => map;

    public int Size() => count();

    public IEnumerator<KeyValuePair<long, UIDTag>> GetEnumerator() => entries().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
