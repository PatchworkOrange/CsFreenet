using Freenet.Keys;
using Freenet.Support;

namespace Freenet.Client.Async;

/// <summary>
/// The translated client-layer code calls one-argument get/add/remove as JGet/JAdd/JRemove (so that
/// java.util collections keep Java's semantics). These forward the same calls on hand-ported types
/// that have a plain Get/Add.
/// </summary>
public static class JavaNameShims
{
    public static V? JGet<K, V>(this LRUMap<K, V> m, K key) where K : notnull => m.Get(key);

    public static IKeyBlock? JGet(this IBlockSet s, Key key) => s.Get(key);

    public static IClientKeyBlock? JGet(this IBlockSet s, ClientKey key) => s.Get(key);

    public static Freenet.Config.SubConfig? JGet(this Freenet.Config.Config c, string name) => c.Get(name);
}
