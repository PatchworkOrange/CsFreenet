using Freenet.Client.Async;

namespace Freenet.Support;

// The request selection tree (ports of freenet.support.RemoveRandom, RandomGrabArray,
// SectoredRandomGrabArray and friends). Not persistent: rebuilt on restart.
// LOCKING: there is a single lock for the whole tree, the ClientRequestSelector (root).

public sealed class RemoveRandomReturn
{
    public readonly IRandomGrabArrayItem? item;
    public readonly long wakeupTime;

    internal RemoveRandomReturn(IRandomGrabArrayItem item)
    {
        this.item = item;
        wakeupTime = -1;
    }

    internal RemoveRandomReturn(long wakeupTime)
    {
        item = null;
        this.wakeupTime = wakeupTime;
    }
}

public interface IRemoveRandom : IRequestSelectionTreeNode
{
    /// <summary>Returns either an item, a wakeup time, or null if this node is empty and should be removed.</summary>
    RemoveRandomReturn? RemoveRandom(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now);

    void SetParent(IRemoveRandomParent newTopLevel);
}

public interface IRemoveRandomParent : IRequestSelectionTreeNode
{
    /// <summary>If the specified RemoveRandom is empty, remove it.</summary>
    void MaybeRemove(IRemoveRandom r, ClientContext context);
}

public interface IRemoveRandomWithObject<T> : IRemoveRandom
{
    T GetObject();

    bool IsEmpty();

    void SetObject(T client);
}

public interface IRandomGrabArrayItem : IRequestSelectionTreeNode
{
    /// <summary>
    /// The time at which this item can usefully be chosen: 0 = now, -1 = finished/cancelled
    /// (remove it), Long.MaxValue = waiting for something to finish.
    /// </summary>
    new long GetWakeupTime(ClientContext context, long now);

    bool KnowsParentGrabArray();

    void SetParentGrabArray(RandomGrabArray? parent);

    new RandomGrabArray? GetParentGrabArray();
}

public interface IRandomGrabArrayItemExclusionList
{
    /// <summary>Whether to exclude the item: returns 0 if not, otherwise the time until which it is excluded.</summary>
    long Exclude(IRandomGrabArrayItem item, ClientContext context, long now);
}

/// <summary>An array which supports very fast remove-and-return-a-random-element.</summary>
public class RandomGrabArray : IRemoveRandom
{
    private sealed class Block
    {
        internal IRandomGrabArrayItem?[] reqs = null!;
    }

    /// <summary>Array of items. Non-nulls followed by nulls.</summary>
    private Block[] blocks;
    /// <summary>Index of first null item.</summary>
    private int index;
    private const int MIN_SIZE = 32;
    private const int BLOCK_SIZE = 1024;
    private IRemoveRandomParent? parent;
    protected readonly ClientRequestSelector root;
    private long wakeupTime;

    public RandomGrabArray(IRemoveRandomParent? parent, ClientRequestSelector root)
    {
        blocks = [new Block { reqs = new IRandomGrabArrayItem?[MIN_SIZE] }];
        index = 0;
        this.parent = parent;
        this.root = root;
    }

    private static bool LogMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RandomGrabArray));

    public void Add(IRandomGrabArrayItem req, ClientContext? context)
    {
        if (context != null && req.GetWakeupTime(context, Compat.Java.CurrentTimeMillis()) < 0)
        {
            if (LogMINOR) Logger.Minor(this, "Is finished already: " + req);
            return;
        }
        req.SetParentGrabArray(this);
        lock (root)
        {
            if (context != null) ClearWakeupTime(context);
            int x = 0;
            if (blocks.Length == 1 && index < BLOCK_SIZE)
            {
                for (int i = 0; i < index; i++)
                    if (ReferenceEquals(blocks[0].reqs[i], req)) return;
                if (index >= blocks[0].reqs.Length)
                    Array.Resize(ref blocks[0].reqs, Math.Min(BLOCK_SIZE, blocks[0].reqs.Length * 2));
                blocks[0].reqs[index++] = req;
                return;
            }
            int targetBlock = index / BLOCK_SIZE;
            for (int i = 0; i < blocks.Length; i++)
            {
                Block block = blocks[i];
                if (i != blocks.Length - 1 && block.reqs.Length != BLOCK_SIZE)
                    Logger.Error(this, "Block " + i + " of " + blocks.Length + " is wrong size: " + block.reqs.Length + " should be " + BLOCK_SIZE);
                for (int j = 0; j < block.reqs.Length; j++)
                {
                    if (x >= index) break;
                    if (ReferenceEquals(block.reqs[j], req)) return;
                    if (block.reqs[j] == null) Logger.Error(this, "reqs[" + i + "." + j + "] = null on " + this);
                    x++;
                }
            }
            if (blocks.Length <= targetBlock)
            {
                int oldLen = blocks.Length;
                Array.Resize(ref blocks, targetBlock + 1);
                for (int i = oldLen; i < blocks.Length; i++) blocks[i] = new Block { reqs = new IRandomGrabArrayItem?[BLOCK_SIZE] };
            }
            Block target = blocks[targetBlock];
            target.reqs[index++ % BLOCK_SIZE] = req;
        }
    }

    /// <summary>Must be less than BLOCK_SIZE.</summary>
    internal const int MAX_EXCLUDED = 10;

    public RemoveRandomReturn? RemoveRandom(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now)
    {
        lock (root)
        {
            if (index == 0) return null;
            if (index < MAX_EXCLUDED) return RemoveRandomExhaustiveSearch(excluding, context, now);
            IRandomGrabArrayItem? ret = RemoveRandomLimited(excluding, context, now);
            if (ret != null) return new RemoveRandomReturn(ret);
            if (index == 0) return null;
            return RemoveRandomExhaustiveSearch(excluding, context, now);
        }
    }

    private IRandomGrabArrayItem? RemoveRandomLimited(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now)
    {
        int excluded = 0;
        while (true)
        {
            int i = context.fastWeakRandom.NextInt(index);
            int blockNo = i / BLOCK_SIZE;
            IRandomGrabArrayItem? ret = blocks[blockNo].reqs[i % BLOCK_SIZE], oret;
            if (ret == null)
            {
                Logger.Error(this, "reqs[" + i + "] = null");
                Remove(blockNo, i);
                continue;
            }
            if (ret.GetWakeupTime(context, now) > 0)
            {
                excluded++;
                if (excluded > MAX_EXCLUDED) return null;
                continue;
            }
            oret = ret;
            long itemWakeTime = ret.GetWakeupTime(context, now);
            if (itemWakeTime == -1)
            {
                ret = null;
                // Will be removed in the do{} loop. Tell it that it's been removed first.
                oret.SetParentGrabArray(null);
            }
            if (itemWakeTime == 0) itemWakeTime = excluding.Exclude(ret!, context, now);
            if (ret != null && itemWakeTime > 0)
            {
                excluded++;
                if (excluded > MAX_EXCLUDED) return null;
                continue;
            }
            if (ret != null) return ret;
            // Remove an element.
            do
            {
                Remove(blockNo, i);
                oret = blocks[blockNo].reqs[i % BLOCK_SIZE];
            } while (index > i && oret == null);
            int newBlockCount;
            if (blocks.Length == 1 && index < blocks[0].reqs.Length / 4 && blocks[0].reqs.Length > MIN_SIZE)
                Array.Resize(ref blocks[0].reqs, Math.Max(index * 2, MIN_SIZE));
            else if (blocks.Length > 1 && (newBlockCount = ((index + BLOCK_SIZE / 2) / BLOCK_SIZE) + 1) < blocks.Length)
                Array.Resize(ref blocks, newBlockCount);
            return ret;
        }
    }

    private RemoveRandomReturn? RemoveRandomExhaustiveSearch(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now)
    {
        long wakeupTime = long.MaxValue;
        int random = -1;
        while (true)
        {
            IRandomGrabArrayItem?[] reqsReading = blocks[0].reqs;
            IRandomGrabArrayItem?[] reqsWriting = blocks[0].reqs;
            int blockNumReading = 0;
            int blockNumWriting = 0;
            int offset = -1;
            int writeOffset = -1;
            int exclude = 0;
            int valid = 0;
            int validIndex = -1;
            int target = 0;
            IRandomGrabArrayItem? chosenItem = null;
            IRandomGrabArrayItem? validItem = null;
            for (int i = 0; i < index; i++)
            {
                offset++;
                // Compact the array.
                if (offset == BLOCK_SIZE)
                {
                    offset = 0;
                    blockNumReading++;
                    reqsReading = blocks[blockNumReading].reqs;
                }
                IRandomGrabArrayItem? item = reqsReading[offset];
                if (item == null) continue;
                bool excludeItem = false;
                long itemWakeTime = item.GetWakeupTime(context, now);
                if (itemWakeTime > 0)
                {
                    // The item is in cooldown, will be wanted later.
                    excludeItem = true;
                    if (itemWakeTime < wakeupTime) wakeupTime = itemWakeTime;
                }
                else if (itemWakeTime == -1)
                {
                    // The item is no longer needed and should be removed.
                    reqsReading[offset] = null;
                    item.SetParentGrabArray(null);
                    continue;
                }
                else
                {
                    long excludeTime = excluding.Exclude(item, context, now);
                    if (excludeTime > 0)
                    {
                        excludeItem = true;
                        if (excludeTime < wakeupTime) wakeupTime = excludeTime;
                    }
                }
                writeOffset++;
                if (writeOffset == BLOCK_SIZE)
                {
                    writeOffset = 0;
                    blockNumWriting++;
                    reqsWriting = blocks[blockNumWriting].reqs;
                }
                if (i != target)
                {
                    reqsReading[offset] = null;
                    reqsWriting[writeOffset] = item;
                }
                target++;
                if (excludeItem) exclude++;
                else
                {
                    if (valid == random) chosenItem = item; // Picked on previous round
                    if (validIndex == -1)
                    {
                        // Take the first valid item
                        validIndex = target - 1;
                        validItem = item;
                    }
                    valid++;
                }
            }
            if (index != target) index = target;
            // We reach this point if 1) the random number we picked last round is invalid because an item
            // became cancelled or excluded or 2) we are on the first round anyway.
            if (chosenItem != null) return new RemoveRandomReturn(chosenItem);
            if (valid == 0 && exclude == 0) return null; // Caller should remove the whole RGA
            if (valid == 0)
            {
                SetWakeupTime(wakeupTime, context);
                return new RemoveRandomReturn(wakeupTime);
            }
            if (valid == 1) return new RemoveRandomReturn(validItem!);
            random = context.fastWeakRandom.NextInt(valid);
            // Loop
        }
    }

    private void Remove(int blockNo, int i)
    {
        index--;
        int endBlock = index / BLOCK_SIZE;
        if (blocks.Length == 1 || blockNo == endBlock)
        {
            IRandomGrabArrayItem?[] items = blocks[blockNo].reqs;
            int idx = index % BLOCK_SIZE;
            items[i % BLOCK_SIZE] = items[idx];
            items[idx] = null;
        }
        else
        {
            IRandomGrabArrayItem?[] toItems = blocks[blockNo].reqs;
            IRandomGrabArrayItem?[] endItems = blocks[endBlock].reqs;
            toItems[i % BLOCK_SIZE] = endItems[index % BLOCK_SIZE];
            endItems[index % BLOCK_SIZE] = null;
        }
    }

    public void Remove(IRandomGrabArrayItem it, ClientContext? context)
    {
        bool matched = false;
        bool empty = false;
        lock (root)
        {
            if (blocks.Length == 1)
            {
                Block block = blocks[0];
                for (int i = 0; i < index; i++)
                {
                    if (ReferenceEquals(block.reqs[i], it))
                    {
                        block.reqs[i] = block.reqs[--index];
                        block.reqs[index] = null;
                        matched = true;
                        break;
                    }
                }
                if (index == 0) empty = true;
            }
            else
            {
                int x = 0;
                for (int i = 0; i < blocks.Length; i++)
                {
                    Block block = blocks[i];
                    for (int j = 0; j < block.reqs.Length; j++)
                    {
                        if (x >= index) break;
                        x++;
                        if (ReferenceEquals(block.reqs[j], it))
                        {
                            int pullFrom = --index;
                            int idx = pullFrom % BLOCK_SIZE;
                            int endBlock = pullFrom / BLOCK_SIZE;
                            if (i == endBlock)
                            {
                                block.reqs[j] = block.reqs[idx];
                                block.reqs[idx] = null;
                            }
                            else
                            {
                                Block fromBlock = blocks[endBlock];
                                block.reqs[j] = fromBlock.reqs[idx];
                                fromBlock.reqs[idx] = null;
                            }
                            matched = true;
                            break;
                        }
                    }
                }
                if (index == 0) empty = true;
            }
        }
        // Caller will typically clear it before calling for synchronization reasons.
        RandomGrabArray? oldArray = it.GetParentGrabArray();
        if (oldArray == this) it.SetParentGrabArray(null);
        else if (oldArray != null)
            Logger.Error(this, "Removing item " + it + " from " + this + " but RGA is " + it.GetParentGrabArray(), new Exception("debug"));
        if (!matched) return;
        if (empty && parent != null) parent.MaybeRemove(this, context!);
    }

    public bool IsEmpty()
    {
        lock (root) return index == 0;
    }

    public bool Contains(IRandomGrabArrayItem item)
    {
        lock (root)
        {
            // fred's multi-block branch indexes block.reqs[i] (a bug); scan correctly here.
            for (int k = 0; k < index; k++)
                if (ReferenceEquals(blocks[k / BLOCK_SIZE].reqs[k % BLOCK_SIZE], item)) return true;
        }
        return false;
    }

    public int Size()
    {
        lock (root) return index;
    }

    public IRandomGrabArrayItem? Get(int idx)
    {
        lock (root) return blocks[idx / BLOCK_SIZE].reqs[idx % BLOCK_SIZE];
    }

    /// <summary>Only called on startup. Does not move cooldown items.</summary>
    public void MoveElementsTo(RandomGrabArray existingGrabber, bool canCommit)
    {
        foreach (Block block in blocks)
        {
            for (int j = 0; j < block.reqs.Length; j++)
            {
                IRandomGrabArrayItem? item = block.reqs[j];
                if (item == null) continue;
                item.SetParentGrabArray(null);
                existingGrabber.Add(item, null);
                block.reqs[j] = null;
            }
        }
    }

    public void SetParent(IRemoveRandomParent newParent)
    {
        lock (root) parent = newParent;
    }

    public IRequestSelectionTreeNode? GetParentGrabArray()
    {
        lock (root) return parent;
    }

    public long GetWakeupTime(ClientContext context, long now)
    {
        lock (root)
        {
            if (wakeupTime < now) wakeupTime = 0;
            return wakeupTime;
        }
    }

    /// <summary>Set the wakeup time, and update parents recursively if it is reduced.</summary>
    private void SetWakeupTime(long wakeupTime, ClientContext context)
    {
        lock (root)
        {
            if (this.wakeupTime > wakeupTime)
            {
                this.wakeupTime = wakeupTime; // Set before calling parent.
                parent?.ReduceWakeupTime(wakeupTime, context);
            }
            else this.wakeupTime = wakeupTime;
        }
    }

    public bool ReduceWakeupTime(long wakeupTime, ClientContext context)
    {
        lock (root)
        {
            if (this.wakeupTime > wakeupTime)
            {
                this.wakeupTime = wakeupTime;
                parent?.ReduceWakeupTime(wakeupTime, context);
                return true;
            }
            return false;
        }
    }

    public void ClearWakeupTime(ClientContext context)
    {
        lock (root)
        {
            wakeupTime = 0;
            parent?.ClearWakeupTime(context);
        }
    }
}

public class RandomGrabArrayWithObject<T> : RandomGrabArray, IRemoveRandomWithObject<T>
{
    private T client;

    public RandomGrabArrayWithObject(T client, IRemoveRandomParent? parent, ClientRequestSelector root) : base(parent, root) => this.client = client;

    public T GetObject()
    {
        lock (root) return client;
    }

    public void SetObject(T client)
    {
        lock (root) this.client = client;
    }
}

/// <summary>
/// Like RandomGrabArray, but there is an equal chance of any given client's requests being returned.
/// </summary>
public class SectoredRandomGrabArray<T, C> : IRemoveRandom, IRemoveRandomParent where C : class, IRemoveRandomWithObject<T>
{
    private IRemoveRandomWithObject<T>?[] grabArrays = [];
    private T[] grabClients = [];
    private IRemoveRandomParent? parent;
    protected readonly ClientRequestSelector root;
    private long wakeupTime;

    public SectoredRandomGrabArray(IRemoveRandomParent? parent, ClientRequestSelector root)
    {
        this.parent = parent;
        this.root = root;
    }

    protected void AddElement(T client, C rga)
    {
        lock (root)
        {
            int len = grabArrays.Length;
            Array.Resize(ref grabArrays, len + 1);
            grabArrays[len] = rga;
            Array.Resize(ref grabClients, len + 1);
            grabClients[len] = client;
        }
    }

    protected int HaveClient(T client)
    {
        lock (root)
        {
            for (int i = 0; i < grabClients.Length; i++)
                if (ReferenceEquals(grabClients[i], client)) return i;
            return -1;
        }
    }

    public C? GetGrabber(T client)
    {
        lock (root)
        {
            int idx = HaveClient(client);
            return idx == -1 ? null : (C?)grabArrays[idx];
        }
    }

    public T GetClient(int x)
    {
        lock (root) return grabClients[x];
    }

    public void AddGrabber(T client, C requestGrabber, ClientContext? context)
    {
        lock (root)
        {
            if (!ReferenceEquals(requestGrabber.GetObject(), client))
                throw new ArgumentException("Client not equal to RemoveRandomWithObject's client: client=" + client + " rr=" + requestGrabber + " his object=" + requestGrabber.GetObject());
            AddElement(client, requestGrabber);
            if (context != null) ClearWakeupTime(context);
        }
    }

    public RemoveRandomReturn? RemoveRandom(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now)
    {
        lock (root)
        {
            while (true)
            {
                if (grabArrays.Length == 0) return null;
                if (grabArrays.Length == 1) return RemoveRandomOneOnly(excluding, context, now);
                if (grabArrays.Length == 2)
                {
                    RemoveRandomReturn? ret = RemoveRandomTwoOnly(excluding, context, now);
                    if (ret == null) continue; // Go around loop again, it has reduced to 1 or 0.
                    return ret;
                }
                IRandomGrabArrayItem? item = RemoveRandomLimited(excluding, context, now);
                if (item != null) return new RemoveRandomReturn(item);
                return RemoveRandomExhaustive(excluding, context, now);
            }
        }
    }

    private RemoveRandomReturn? RemoveRandomExhaustive(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now)
    {
        lock (root)
        {
            long wakeupTime = long.MaxValue;
            if (grabArrays.Length == 0) return null;
            int x = context.fastWeakRandom.NextInt(grabArrays.Length);
            for (int i = 0; i < grabArrays.Length; i++)
            {
                x++;
                if (x >= grabArrays.Length) x = 0;
                IRemoveRandomWithObject<T> rga = grabArrays[x]!;
                long excludeTime = rga.GetWakeupTime(context, now);
                if (excludeTime > 0)
                {
                    if (wakeupTime > excludeTime) wakeupTime = excludeTime;
                    continue;
                }
                IRandomGrabArrayItem? item = null;
                RemoveRandomReturn? val = rga.RemoveRandom(excluding, context, now);
                if (val != null)
                {
                    if (val.item != null) item = val.item;
                    else if (wakeupTime > val.wakeupTime) wakeupTime = val.wakeupTime;
                }
                if (item != null) return new RemoveRandomReturn(item);
                if (rga.IsEmpty()) RemoveElement(x);
            }
            ReduceWakeupTime(wakeupTime, context);
            return new RemoveRandomReturn(wakeupTime);
        }
    }

    private IRandomGrabArrayItem? RemoveRandomLimited(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now)
    {
        lock (root)
        {
            // Count of arrays that have items but didn't return anything because of exclusions
            const int MAX_EXCLUDED = 10;
            int excluded = 0;
            while (true)
            {
                if (grabArrays.Length == 0) return null;
                int x = context.fastWeakRandom.NextInt(grabArrays.Length);
                IRemoveRandomWithObject<T>? rga = grabArrays[x];
                if (rga == null)
                {
                    Logger.Error(this, "Slot " + x + " is null for client " + grabClients[x]);
                    excluded++;
                    if (excluded > MAX_EXCLUDED) return null;
                    continue;
                }
                long excludeTime = rga.GetWakeupTime(context, now);
                if (excludeTime > 0)
                {
                    excluded++;
                    if (excluded > MAX_EXCLUDED) return null;
                    continue;
                }
                IRandomGrabArrayItem? item = null;
                RemoveRandomReturn? val = rga.RemoveRandom(excluding, context, now);
                if (val != null && val.item != null) item = val.item;
                // If it is not empty but returns null we exclude it, and count the exclusion.
                // If it is empty we remove it, and don't count the exclusion.
                if (item != null) return item;
                if (rga.IsEmpty()) RemoveElement(x);
                else
                {
                    excluded++;
                    if (excluded > MAX_EXCLUDED) return null;
                }
            }
        }
    }

    private RemoveRandomReturn? RemoveRandomTwoOnly(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now)
    {
        lock (root)
        {
            long wakeupTime = long.MaxValue;
            // Another simple common case
            int x = context.fastWeakRandom.NextBoolean() ? 1 : 0;
            IRemoveRandomWithObject<T>? rga = grabArrays[x];
            IRemoveRandomWithObject<T>? firstRGA = rga;
            if (rga == null)
            {
                Logger.Error(this, "rga = null on " + this);
                if (grabArrays[1 - x] == null)
                {
                    Logger.Error(this, "other rga is also null on " + this);
                    grabArrays = [];
                    grabClients = [];
                    return null;
                }
                Logger.Error(this, "grabArrays[" + (1 - x) + "] is valid but [" + x + "] is null, correcting...");
                grabArrays = [grabArrays[1 - x]];
                grabClients = [grabClients[1 - x]];
                return null;
            }
            IRandomGrabArrayItem? item = null;
            RemoveRandomReturn? val;
            long excludeTime = rga.GetWakeupTime(context, now);
            if (excludeTime > 0)
            {
                wakeupTime = excludeTime;
                rga = null;
                firstRGA = null;
            }
            else
            {
                val = rga.RemoveRandom(excluding, context, now);
                if (val != null)
                {
                    if (val.item != null) item = val.item;
                    else if (wakeupTime > val.wakeupTime) wakeupTime = val.wakeupTime;
                }
            }
            if (item != null) return new RemoveRandomReturn(item);
            x = 1 - x;
            rga = grabArrays[x];
            if (rga == null)
            {
                Logger.Error(this, "Other RGA is null later on on " + this);
                grabArrays = [grabArrays[1 - x]];
                grabClients = [grabClients[1 - x]];
                ReduceWakeupTime(wakeupTime, context);
                return new RemoveRandomReturn(wakeupTime);
            }
            excludeTime = rga.GetWakeupTime(context, now);
            if (excludeTime > 0)
            {
                if (wakeupTime > excludeTime) wakeupTime = excludeTime;
                rga = null;
            }
            else
            {
                val = rga.RemoveRandom(excluding, context, now);
                if (val != null)
                {
                    if (val.item != null) item = val.item;
                    else if (wakeupTime > val.wakeupTime) wakeupTime = val.wakeupTime;
                }
            }
            if (firstRGA != null && firstRGA.IsEmpty() && rga != null && rga.IsEmpty())
            {
                grabArrays = [];
                grabClients = [];
            }
            else if (firstRGA != null && firstRGA.IsEmpty())
            {
                grabArrays = [grabArrays[x]]; // don't use RGA, it may be nulled out
                grabClients = [grabClients[x]];
            }
            if (item == null)
            {
                if (grabArrays.Length == 0) return null; // Remove this as well
                ReduceWakeupTime(wakeupTime, context);
                return new RemoveRandomReturn(wakeupTime);
            }
            return new RemoveRandomReturn(item);
        }
    }

    private RemoveRandomReturn? RemoveRandomOneOnly(IRandomGrabArrayItemExclusionList excluding, ClientContext context, long now)
    {
        lock (root)
        {
            long wakeupTime = long.MaxValue;
            // Optimise the common case
            IRemoveRandomWithObject<T>? rga = grabArrays[0];
            if (rga == null)
            {
                Logger.Error(this, "Only one entry and that is null");
                grabArrays = [];
                grabClients = [];
                return null;
            }
            long excludeTime = rga.GetWakeupTime(context, now);
            if (excludeTime > 0) return new RemoveRandomReturn(excludeTime);
            RemoveRandomReturn? val = rga.RemoveRandom(excluding, context, now);
            IRandomGrabArrayItem? item = null;
            if (val != null)
            {
                // val == null => remove it
                if (val.item != null) item = val.item;
                else wakeupTime = val.wakeupTime;
            }
            if (rga.IsEmpty())
            {
                grabArrays = [];
                grabClients = [];
            }
            if (item == null)
            {
                if (grabArrays.Length == 0) return null; // Remove this as well
                ReduceWakeupTime(wakeupTime, context);
                return new RemoveRandomReturn(wakeupTime);
            }
            return new RemoveRandomReturn(item);
        }
    }

    private void RemoveElement(int x)
    {
        lock (root)
        {
            int len = grabArrays.Length;
            int newLen = len > 1 ? len - 1 : 0;
            var newArray = new IRemoveRandomWithObject<T>?[newLen];
            var newClients = new T[newLen];
            if (x > 0)
            {
                Array.Copy(grabArrays, 0, newArray, 0, x);
                Array.Copy(grabClients, 0, newClients, 0, x);
            }
            if (x < len - 1)
            {
                Array.Copy(grabArrays, x + 1, newArray, x, len - (x + 1));
                Array.Copy(grabClients, x + 1, newClients, x, len - (x + 1));
            }
            grabArrays = newArray;
            grabClients = newClients;
        }
    }

    public bool IsEmpty()
    {
        lock (root) return grabArrays.Length == 0;
    }

    public int Size()
    {
        lock (root) return grabArrays.Length;
    }

    public void MaybeRemove(IRemoveRandom r, ClientContext context)
    {
        int count = 0;
        int finalSize;
        lock (root)
        {
            while (true)
            {
                int found = -1;
                for (int i = 0; i < grabArrays.Length; i++)
                {
                    if (ReferenceEquals(grabArrays[i], r))
                    {
                        found = i;
                        break;
                    }
                }
                if (found == -1) break;
                count++;
                if (count > 1) Logger.Error(this, "Found " + r + " many times in " + this, new Exception("error"));
                RemoveElement(found);
            }
            finalSize = grabArrays.Length;
        }
        if (finalSize == 0 && parent != null) parent.MaybeRemove(this, context);
    }

    public void SetParent(IRemoveRandomParent newParent)
    {
        lock (root) parent = newParent;
    }

    public IRequestSelectionTreeNode? GetParentGrabArray()
    {
        lock (root) return parent;
    }

    public long GetWakeupTime(ClientContext context, long now)
    {
        lock (root)
        {
            if (wakeupTime < now) wakeupTime = 0;
            return wakeupTime;
        }
    }

    public bool ReduceWakeupTime(long wakeupTime, ClientContext context)
    {
        bool reachedRoot = false;
        lock (root)
        {
            if (this.wakeupTime > wakeupTime)
            {
                this.wakeupTime = wakeupTime;
                if (parent != null) parent.ReduceWakeupTime(wakeupTime, context);
                else reachedRoot = true; // Even if it reduces it we need to wake it up.
            }
            else return false;
        }
        if (reachedRoot) root.WakeUp(context);
        return true;
    }

    public void ClearWakeupTime(ClientContext context)
    {
        lock (root)
        {
            wakeupTime = 0;
            parent?.ClearWakeupTime(context);
        }
    }
}

public class SectoredRandomGrabArrayWithObject<MyType, ChildType, GrabType> : SectoredRandomGrabArray<ChildType, GrabType>, IRemoveRandomWithObject<MyType>
    where GrabType : class, IRemoveRandomWithObject<ChildType>
{
    private MyType @object;

    public SectoredRandomGrabArrayWithObject(MyType @object, IRemoveRandomParent? parent, ClientRequestSelector root) : base(parent, root) => this.@object = @object;

    public MyType GetObject()
    {
        lock (root) return @object;
    }

    public override string ToString() => base.ToString() + ":" + @object;

    public void SetObject(MyType client)
    {
        lock (root) @object = client;
    }
}

public class SectoredRandomGrabArrayWithInt<T, C> : SectoredRandomGrabArray<T, C>, IIntNumberedItem where C : class, IRemoveRandomWithObject<T>
{
    private readonly int number;

    public SectoredRandomGrabArrayWithInt(int number, IRemoveRandomParent? parent, ClientRequestSelector root) : base(parent, root) => this.number = number;

    public int GetNumber() => number;

    public override string ToString() => base.ToString() + ":" + number;
}

public class SectoredRandomGrabArraySimple<MyType, ChildType> : SectoredRandomGrabArrayWithObject<MyType, ChildType, RandomGrabArrayWithObject<ChildType>>
{
    public SectoredRandomGrabArraySimple(MyType @object, IRemoveRandomParent? parent, ClientRequestSelector root) : base(@object, parent, root) { }

    public void Add(ChildType client, IRandomGrabArrayItem item, ClientContext? context)
    {
        lock (root)
        {
            RandomGrabArrayWithObject<ChildType>? rga = GetGrabber(client);
            if (rga == null)
            {
                rga = new RandomGrabArrayWithObject<ChildType>(client, this, root);
                AddElement(client, rga);
            }
            rga.Add(item, context);
            if (context != null) ClearWakeupTime(context);
        }
    }
}
