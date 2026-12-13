using Freenet.Keys;

namespace Freenet.Client.Async;

/// <summary>A set of blocks consulted before the datastore (e.g. a binary blob).</summary>
public interface IBlockSet
{
    IKeyBlock? Get(Key key);

    void Add(IKeyBlock block);

    ISet<Key> Keys();

    IClientKeyBlock? Get(ClientKey key);
}
