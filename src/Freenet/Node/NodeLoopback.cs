using Freenet.Client.Async;
using Freenet.Keys;
using Freenet.Store;

namespace Freenet.Node;

/// <summary>Completion of a low-level request started by NodeClientCore.asyncGet (port of freenet.node.RequestCompletionListener).</summary>
public interface IRequestCompletionListener
{
    void OnSucceeded();

    void OnFailed(LowLevelGetException e);
}

/// <summary>
/// A node without stores or networking, for running and testing the client layer: inserts and
/// fetches go to NodeClientCore.loopback (see the hooks marked "loopback" in the translated
/// NodeClientCore.asyncGet/realPut and Node.fetch/store).
/// </summary>
public partial class Node
{
    /// <summary>A minimal node for the client layer (no stores, no network, no config).</summary>
    public Node(Freenet.Support.IExecutor executor)
    {
        this.executor = executor;
        collector = new Freenet.IO.Comm.IOStatisticCollector();
        startupTime = Freenet.Compat.Java.CurrentTimeMillis();
    }

    /// <summary>Attach the client layer (the minimal node is created before its NodeClientCore).</summary>
    public void SetClientCore(NodeClientCore core) => clientCore = core;
}

public partial class NodeClientCore
{
    /// <summary>
    /// An in-memory network for running the client layer without the routing layer (and for
    /// tests). When set, inserts store blocks here and requests are answered from here.
    /// </summary>
    public LoopbackNetwork? loopback;

    /// <summary>A client core for a minimal node: nothing is started, nothing is configured.</summary>
    public NodeClientCore(Node node, DatastoreChecker? storeChecker, Freenet.Support.IO.TempBucketFactory? tempBucketFactory)
    {
        this.node = node;
        this.storeChecker = storeChecker!;
        this.tempBucketFactory = tempBucketFactory!;
    }

    /// <summary>asyncGet on the loopback network: the block (if any) goes to everything waiting for the key.</summary>
    private void LoopbackAsyncGet(Key key, IRequestCompletionListener listener, bool realTimeFlag)
    {
        IKeyBlock? block = loopback!.Get(key);
        if (block == null)
        {
            listener.OnFailed(new LowLevelGetException(LowLevelGetException.DATA_NOT_FOUND));
            return;
        }
        loopback.Deliver(block, realTimeFlag);
        listener.OnSucceeded();
    }
}

public partial class RequestStarter
{
    /// <summary>A starter with no throttle or thread, for driving a scheduler directly.</summary>
    public RequestStarter(string name, bool isInsert, bool realTime)
    {
        this.name = name + (realTime ? " (realtime)" : " (bulk)");
        this.isInsert = isInsert;
        this.realTime = realTime;
    }
}

/// <summary>
/// The blocks of an in-memory "network": what NodeClientCore.loopback inserts to and fetches
/// from. SSK inserts of different data under an existing key collide, as on the real network.
/// </summary>
public class LoopbackNetwork
{
    private readonly Dictionary<Key, IKeyBlock> blocks = new();
    private readonly Func<bool, bool, Freenet.Client.Async.ClientRequestScheduler?[]>? schedulers;
    public int puts, gets;

    /// <param name="fetchSchedulers">(isSSK, realTime) => the fetch schedulers to tell about a found block.</param>
    public LoopbackNetwork(Func<bool, bool, Freenet.Client.Async.ClientRequestScheduler?[]>? fetchSchedulers = null)
    {
        schedulers = fetchSchedulers;
    }

    public void Put(IKeyBlock block)
    {
        lock (blocks)
        {
            puts++;
            Key k = block.GetKey();
            // SSKBlock.equals: same data and the same leading headers (the signature is not compared)
            if (blocks.TryGetValue(k, out var old) && k is NodeSSK && !old.Equals(block))
            {
                throw new LowLevelPutException(old);
            }
            blocks[k] = block;
        }
    }

    public IKeyBlock? Get(Key key)
    {
        lock (blocks)
        {
            gets++;
            return blocks.TryGetValue(key, out var b) ? b : null;
        }
    }

    public int Count { get { lock (blocks) return blocks.Count; } }

    public List<Key> Keys() { lock (blocks) return blocks.Keys.ToList(); }

    public bool Remove(Key key) { lock (blocks) return blocks.Remove(key); }

    public void Deliver(IKeyBlock block, bool realTime)
    {
        if (schedulers == null) return;
        foreach (var s in schedulers(block.GetKey() is NodeSSK, realTime))
            s?.TripPendingKey(block);
    }
}
