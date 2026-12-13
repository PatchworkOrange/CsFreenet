namespace Freenet.Store;

/// <summary>A block that can be stored in a datastore. Converted from freenet.store.StorableBlock.</summary>
public interface IStorableBlock
{
    byte[] GetRoutingKey();

    byte[] GetFullKey();
}
