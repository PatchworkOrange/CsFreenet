using Freenet.Client.Async;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using static Freenet.Client.ArchiveManager;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client;

/// <summary>
/// Object passed down a full fetch, including all the recursion. Used, at present, for
/// detecting archive fetch loops, hence the name.
/// </summary>
public class ArchiveContext
{
    private HashSet<FreenetURI>? soFar;
    internal readonly int maxArchiveLevels;
    internal readonly long maxArchiveSize;

    public ArchiveContext(long maxArchiveSize, int max)
    {
        maxArchiveLevels = max;
        this.maxArchiveSize = maxArchiveSize;
    }

    protected ArchiveContext() { }

    /// <summary>Check for a loop. The URI is expected to be a reasonably unique identifier for the archive.</summary>
    /// <exception cref="ArchiveFailureException"/>
    public void DoLoopDetection(FreenetURI key)
    {
        lock (this)
        {
            soFar ??= new HashSet<FreenetURI>();
            if (soFar.Count > maxArchiveLevels) throw new ArchiveFailureException(ArchiveFailureException.TOO_MANY_LEVELS);
            if (!soFar.Add(key)) throw new ArchiveFailureException(ArchiveFailureException.ARCHIVE_LOOP_DETECTED);
        }
    }

    public void Clear()
    {
        lock (this) soFar = null;
    }
}

/// <summary>Called when we have extracted an archive, and a specified file either is or isn't in it.</summary>
public interface IArchiveExtractCallback
{
    /// <summary>Got the data. The bucket will be persistent if the caller asked for an off-thread extraction.</summary>
    void GotBucket(IBucket data, ClientContext context);

    /// <summary>Not in the archive.</summary>
    void NotInArchive(ClientContext context);

    /// <summary>Failed: restart.</summary>
    void OnFailed(ArchiveRestartException e, ClientContext context);

    /// <summary>Failed for some other reason.</summary>
    void OnFailed(ArchiveFailureException e, ClientContext context);
}

/// <summary>
/// The public face (to Fetcher, for example) of ArchiveStoreContext. ArchiveManager is not
/// persistent, so it is passed in to each method.
/// </summary>
public interface IArchiveHandler
{
    /// <summary>Get the metadata for this ZIP manifest, as a Bucket (always non-persistent), or null.</summary>
    IBucket? GetMetadata(ArchiveContext archiveContext, ArchiveManager manager);

    /// <summary>Get a file from this ZIP manifest, as a Bucket, if it is in the cache; otherwise null.</summary>
    IBucket? Get(string internalName, ArchiveContext archiveContext, ArchiveManager manager);

    ARCHIVE_TYPE GetArchiveType();

    FreenetURI GetKey();

    /// <summary>Unpack a fetched archive to cache, and call the callback if there is one.</summary>
    void ExtractToCache(IBucket bucket, ArchiveContext actx, string? element, IArchiveExtractCallback? callback, ArchiveManager manager, ClientContext context);

    IArchiveHandler CloneHandler();
}

internal class ArchiveHandlerImpl : IArchiveHandler
{
    private static volatile bool logMINOR;

    static ArchiveHandlerImpl()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(ArchiveHandlerImpl))));
    }

    private readonly FreenetURI key;
    private bool forceRefetchArchive;
    internal ARCHIVE_TYPE archiveType;
    internal COMPRESSOR_TYPE? compressorType;

    internal ArchiveHandlerImpl(FreenetURI key, ARCHIVE_TYPE archiveType, COMPRESSOR_TYPE? ctype, bool forceRefetchArchive)
    {
        this.key = key;
        this.archiveType = archiveType;
        compressorType = ctype;
        this.forceRefetchArchive = forceRefetchArchive;
    }

    public IBucket? Get(string internalName, ArchiveContext archiveContext, ArchiveManager manager)
    {
        if (forceRefetchArchive) return null;
        if (logMINOR) Logger.Minor(this, "Checking cache: " + key + ' ' + internalName);
        return manager.GetCached(key, internalName);
    }

    public IBucket? GetMetadata(ArchiveContext archiveContext, ArchiveManager manager) => Get(".metadata", archiveContext, manager);

    public void ExtractToCache(IBucket bucket, ArchiveContext actx, string? element, IArchiveExtractCallback? callback, ArchiveManager manager, ClientContext context)
    {
        forceRefetchArchive = false; // now we don't need to force refetch any more
        ArchiveStoreContext ctx = manager.MakeContext(key, archiveType, compressorType, false)!;
        manager.ExtractToCache(key, archiveType, compressorType, bucket, actx, ctx, element, callback, context);
    }

    public ARCHIVE_TYPE GetArchiveType() => archiveType;

    public COMPRESSOR_TYPE? GetCompressorType() => compressorType;

    public FreenetURI GetKey() => key;

    public IArchiveHandler CloneHandler() => new ArchiveHandlerImpl(key, archiveType, compressorType, forceRefetchArchive);
}

public class ArchiveKey
{
    internal readonly FreenetURI key;
    internal readonly string filename;

    public ArchiveKey(FreenetURI key2, string filename2)
    {
        key = key2;
        filename = filename2;
    }

    public override bool Equals(object? o) =>
        o is ArchiveKey cmp && (ReferenceEquals(this, o) || (cmp.key.Equals(key) && cmp.filename == filename));

    public override int GetHashCode() => key.GetHashCode() ^ Compat.Java.StringHashCode(filename);

    public override string ToString() => key + ":" + filename;
}

/// <summary>
/// Tracks all files currently in the cache from a given key. Keeps the last known hash of the
/// key (if this changes in a fetch, we flush the cache, unpack, then throw an
/// ArchiveRestartException). Always take the lock on ArchiveStoreContext before the lock on
/// ArchiveManager, NOT the other way around.
/// </summary>
internal class ArchiveStoreContext
{
    private readonly FreenetURI key;
    private readonly ARCHIVE_TYPE archiveType;
    /// <summary>Archive size.</summary>
    private long lastSize = -1;
    /// <summary>Archive hash.</summary>
    private byte[]? lastHash;
    /// <summary>Still-cached items with this key. Inner lock only: never take another lock while holding it.</summary>
    private readonly LinkedList<ArchiveStoreItem> myItems = new();

    private static volatile bool logMINOR;

    static ArchiveStoreContext()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(ArchiveStoreContext))));
    }

    internal ArchiveStoreContext(FreenetURI key, ARCHIVE_TYPE archiveType)
    {
        this.key = key;
        this.archiveType = archiveType;
    }

    /// <summary>Returns the size of the archive last time we fetched it, or -1.</summary>
    internal long GetLastSize() => lastSize;

    internal void SetLastSize(long size) => lastSize = size;

    /// <summary>Returns the hash of the archive last time we fetched it, or null.</summary>
    internal byte[]? GetLastHash() => lastHash;

    internal void SetLastHash(byte[] realHash) => lastHash = realHash;

    /// <summary>Remove all ArchiveStoreItems with this key from the cache.</summary>
    internal void RemoveAllCachedItems(ArchiveManager manager)
    {
        while (true)
        {
            ArchiveStoreItem? item;
            lock (myItems)
            {
                // removeCachedItem() will call removeItem(), so don't remove it here.
                item = myItems.First?.Value;
            }
            if (item == null) break;
            manager.RemoveCachedItem(item);
        }
    }

    /// <summary>Notify that a new archive store item with this key has been added to the cache.</summary>
    internal void AddItem(ArchiveStoreItem item)
    {
        lock (myItems) myItems.AddFirst(item);
    }

    /// <summary>Notify that an item with this key has been expelled from the cache; free its data.</summary>
    internal void RemoveItem(ArchiveStoreItem item)
    {
        lock (myItems)
        {
            if (!myItems.Remove(item))
            {
                if (logMINOR) Logger.Minor(this, "Not removing: " + item + " for " + this + " - already removed");
                return; // only removed once
            }
        }
        item.InnerClose();
    }

    public short GetArchiveType() => archiveType.metadataID;

    public FreenetURI GetKey() => key;
}

/// <summary>Base class for items stored in the archive cache.</summary>
internal abstract class ArchiveStoreItem
{
    internal readonly ArchiveKey key;
    internal readonly ArchiveStoreContext context;

    internal ArchiveStoreItem(ArchiveKey key, ArchiveStoreContext context)
    {
        this.key = key;
        this.context = context;
    }

    internal void AddToContext() => context.AddItem(this);

    /// <summary>Delete any stored data. Called with locks held, so only low level operations.</summary>
    internal virtual void InnerClose() { }

    /// <summary>Shortcut to start the removal/cleanup process.</summary>
    internal void Close() => context.RemoveItem(this);

    /// <summary>Return cached data as a Bucket, or throw an ArchiveFailureException.</summary>
    internal abstract IBucket GetDataOrThrow();

    /// <summary>Cache space used by the item. May be called inside locks.</summary>
    internal abstract long SpaceUsed();

    /// <summary>Get the data as a Bucket that won't be freed until the returned bucket is freed.</summary>
    internal abstract IBucket? GetReaderBucket();
}

internal class RealArchiveStoreItem : ArchiveStoreItem
{
    private readonly MultiReaderBucket mb;
    private readonly IBucket bucket;
    private readonly long spaceUsed;

    private static volatile bool logMINOR;

    static RealArchiveStoreItem()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(RealArchiveStoreItem))));
    }

    internal RealArchiveStoreItem(ArchiveStoreContext ctx, FreenetURI key2, string realName, IBucket bucket) : base(new ArchiveKey(key2, realName), ctx)
    {
        if (bucket == null) throw new NullReferenceException();
        mb = new MultiReaderBucket(bucket);
        this.bucket = mb.GetReaderBucket() ?? throw new NullReferenceException();
        this.bucket.SetReadOnly();
        spaceUsed = this.bucket.Size();
    }

    /// <summary>Return the data, as a Bucket, in plaintext.</summary>
    internal IBucket DataAsBucket() => bucket;

    internal long DataSize() => bucket.Size();

    internal override long SpaceUsed() => spaceUsed;

    internal override void InnerClose()
    {
        if (logMINOR) Logger.Minor(this, "innerClose(): " + this + " : " + bucket);
        bucket.Free();
    }

    internal override IBucket GetDataOrThrow() => DataAsBucket();

    internal override IBucket? GetReaderBucket() => mb.GetReaderBucket();
}

internal class ErrorArchiveStoreItem : ArchiveStoreItem
{
    /// <summary>Error message. Usually something about the file being too big.</summary>
    internal string error;
    internal bool tooBig;

    public ErrorArchiveStoreItem(ArchiveStoreContext ctx, FreenetURI key2, string name, string error, bool tooBig) : base(new ArchiveKey(key2, name), ctx)
    {
        this.error = error;
        this.tooBig = tooBig;
    }

    internal override IBucket GetDataOrThrow() => throw new ArchiveFailureException(error);

    internal override long SpaceUsed() => 0;

    internal override IBucket? GetReaderBucket()
    {
        if (tooBig) return null;
        throw new ArchiveFailureException(error);
    }

    public bool TooBig() => tooBig;
}
