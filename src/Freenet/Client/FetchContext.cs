using Freenet.Client.Async;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Client;

/// <summary>
/// Context for a Fetcher: all the settings a fetcher needs to know about (port of
/// freenet.client.FetchContext).
/// </summary>
public class FetchContext : ICloneable
{
    public const int IDENTICAL_MASK = 0;
    public const int SPLITFILE_DEFAULT_BLOCK_MASK = 1;
    public const int SPLITFILE_DEFAULT_MASK = 2;
    public const int SET_RETURN_ARCHIVES = 4;
    /// <summary>Maximum length of the final returned data.</summary>
    public long maxOutputLength;
    /// <summary>Maximum length of data fetched in order to obtain the final data - metadata, containers, etc.</summary>
    public long maxTempLength;
    /// <summary>1 = only fetch a single block. 2 = allow one redirect, etc.</summary>
    public int maxRecursionLevel;
    public int maxArchiveRestarts;
    /// <summary>Maximum number of manifest lookups during a request (enforced by ArchiveContext).</summary>
    public int maxArchiveLevels;
    public bool dontEnterImplicitArchives;
    /// <summary>Maximum number of retries (after the original attempt) for a splitfile block. -1 = forever.</summary>
    public int maxSplitfileBlockRetries;
    /// <summary>Maximum number of retries (after the original attempt) for a non-splitfile block. -1 = forever.</summary>
    public int maxNonSplitfileRetries;
    public readonly int maxUSKRetries;
    /// <summary>Whether to download splitfiles.</summary>
    public bool allowSplitfiles;
    /// <summary>Whether to follow simple redirects.</summary>
    public bool followRedirects;
    /// <summary>If true, only read from the datastore and caches, do not send the request to the network.</summary>
    public bool localRequestOnly;
    /// <summary>If true, send the request to the network without checking whether the data is in the local store.</summary>
    public bool ignoreStore;
    /// <summary>Client events will be published to this.</summary>
    public readonly IClientEventProducer eventProducer;
    public int maxMetadataSize;
    /// <summary>Maximum number of data blocks per segment for splitfiles.</summary>
    public int maxDataBlocksPerSegment;
    /// <summary>Maximum number of check blocks per segment for splitfiles.</summary>
    public int maxCheckBlocksPerSegment;
    /// <summary>If true, and we get a ZIP manifest with no meta-strings left, return the manifest contents as data.</summary>
    public bool returnZIPManifests;
    /// <summary>If true, filter the fetched data.</summary>
    public bool filterData;
    public readonly bool ignoreTooManyPathComponents;
    /// <summary>If set, contains a set of blocks to be consulted before checking the datastore.</summary>
    public readonly IBlockSet? blocks;
    /// <summary>If non-null, the request will be stopped if its MIME type is not one of these, or it has none.</summary>
    public ISet<string>? allowedMIMETypes;
    /// <summary>If not-null, assume this charset for filtration.</summary>
    public string? charset;
    private readonly bool hasOwnEventProducer;
    /// <summary>Can this request write to the client-cache?</summary>
    public bool canWriteClientCache;
    /// <summary>Prefetch hook for HTML documents. Only really necessary for FProxy's web-pushing.</summary>
    public IFoundURICallback? prefetchHook;
    /// <summary>Callback needed for web-pushing.</summary>
    public ITagReplacerCallback? tagReplacer;
    /// <summary>Force the content filter to use this MIME type.</summary>
    public string? overrideMIME;
    /// <summary>Number of attempts before cooldown. Must be &lt;= RequestScheduler.COOLDOWN_RETRIES.</summary>
    private int cooldownRetries;
    /// <summary>Cooldown period. Must be no less than RequestScheduler.COOLDOWN_PERIOD.</summary>
    private long cooldownTime;

    /// <summary>Ignore USK DATEHINTs.</summary>
    public bool ignoreUSKDatehints;

    /// <summary>Scheme, host and port: force the prefix of a URI. Example: https://localhost:1234.</summary>
    private readonly string? schemeHostAndPort;

    public FetchContext(long curMaxLength, long curMaxTempLength, int maxMetadataSize, int maxRecursionLevel, int maxArchiveRestarts, int maxArchiveLevels,
        bool dontEnterImplicitArchives, int maxSplitfileBlockRetries, int maxNonSplitfileRetries, int maxUSKRetries,
        bool allowSplitfiles, bool followRedirects, bool localRequestOnly, bool filterData, int maxDataBlocksPerSegment, int maxCheckBlocksPerSegment,
        IBucketFactory? bucketFactory, IClientEventProducer producer, bool ignoreTooManyPathComponents, bool canWriteClientCache,
        string? charset, string? overrideMIME, string? schemeHostAndPort)
    {
        blocks = null;
        maxOutputLength = curMaxLength;
        if (maxOutputLength < 0) throw new ArgumentException("Bad max output length");
        maxTempLength = curMaxTempLength;
        if (maxTempLength < 0) throw new ArgumentException("Bad max temp length");
        this.maxMetadataSize = maxMetadataSize;
        if (maxMetadataSize < 0) throw new ArgumentException("Bad max metadata size");
        this.maxRecursionLevel = maxRecursionLevel;
        if (maxRecursionLevel < 0) throw new ArgumentException("Bad max recursion level");
        this.maxArchiveRestarts = maxArchiveRestarts;
        if (maxArchiveRestarts < 0) throw new ArgumentException("Bad max archive restarts");
        this.maxArchiveLevels = maxArchiveLevels;
        if (maxArchiveLevels < 0) throw new ArgumentException("Bad max archive levels");
        this.dontEnterImplicitArchives = dontEnterImplicitArchives;
        this.maxSplitfileBlockRetries = maxSplitfileBlockRetries;
        if (maxSplitfileBlockRetries < -1) throw new ArgumentException("Bad max splitfile block retries");
        this.maxNonSplitfileRetries = maxNonSplitfileRetries;
        if (maxNonSplitfileRetries < -1) throw new ArgumentException("Bad non-splitfile retries");
        this.maxUSKRetries = maxUSKRetries;
        if (maxUSKRetries < -1) throw new ArgumentException("Bad max USK retries");
        this.allowSplitfiles = allowSplitfiles;
        this.followRedirects = followRedirects;
        this.localRequestOnly = localRequestOnly;
        eventProducer = producer;
        this.maxDataBlocksPerSegment = maxDataBlocksPerSegment;
        if (maxDataBlocksPerSegment < 0 || maxDataBlocksPerSegment > FECCodec.MAX_TOTAL_BLOCKS_PER_SEGMENT)
            throw new ArgumentException("Bad max blocks per segment");
        this.maxCheckBlocksPerSegment = maxCheckBlocksPerSegment;
        if (maxCheckBlocksPerSegment < 0 || maxCheckBlocksPerSegment > FECCodec.MAX_TOTAL_BLOCKS_PER_SEGMENT)
            throw new ArgumentException("Bad max blocks per segment");
        this.filterData = filterData;
        this.ignoreTooManyPathComponents = ignoreTooManyPathComponents;
        this.canWriteClientCache = canWriteClientCache;
        this.charset = charset;
        this.overrideMIME = overrideMIME;
        cooldownRetries = IRequestScheduler.COOLDOWN_RETRIES;
        cooldownTime = IRequestScheduler.COOLDOWN_PERIOD;
        ignoreUSKDatehints = false; // FIXME (fred)
        hasOwnEventProducer = true;
        this.schemeHostAndPort = schemeHostAndPort;
    }

    /// <summary>Copy a FetchContext, creating a new EventProducer and not changing the blocks list.</summary>
    public FetchContext(FetchContext ctx, int maskID) : this(ctx, maskID, false, null) { }

    /// <summary>Copy a FetchContext.</summary>
    /// <param name="ctx">The old FetchContext to copy.</param>
    /// <param name="maskID">Mask mode for the copy operation e.g. SPLITFILE_DEFAULT_BLOCK_MASK.</param>
    /// <param name="keepProducer">If true, keep the existing EventProducer (only within a single request).</param>
    /// <param name="blocks">Replacement block set, or null to keep ctx's.</param>
    public FetchContext(FetchContext ctx, int maskID, bool keepProducer, IBlockSet? blocks)
    {
        eventProducer = keepProducer ? ctx.eventProducer : new SimpleEventProducer();
        hasOwnEventProducer = !keepProducer;
        ignoreTooManyPathComponents = ctx.ignoreTooManyPathComponents;
        this.blocks = blocks ?? ctx.blocks;

        allowedMIMETypes = ctx.allowedMIMETypes;
        maxUSKRetries = ctx.maxUSKRetries;
        localRequestOnly = ctx.localRequestOnly;
        maxArchiveLevels = ctx.maxArchiveLevels;
        maxMetadataSize = ctx.maxMetadataSize;
        maxNonSplitfileRetries = ctx.maxNonSplitfileRetries;
        maxOutputLength = ctx.maxOutputLength;
        maxSplitfileBlockRetries = ctx.maxSplitfileBlockRetries;
        maxTempLength = ctx.maxTempLength;
        allowSplitfiles = ctx.allowSplitfiles;
        dontEnterImplicitArchives = ctx.dontEnterImplicitArchives;
        followRedirects = ctx.followRedirects;
        maxArchiveRestarts = ctx.maxArchiveRestarts;
        maxCheckBlocksPerSegment = ctx.maxCheckBlocksPerSegment;
        maxDataBlocksPerSegment = ctx.maxDataBlocksPerSegment;
        filterData = ctx.filterData;
        maxRecursionLevel = ctx.maxRecursionLevel;
        returnZIPManifests = ctx.returnZIPManifests;
        canWriteClientCache = ctx.canWriteClientCache;
        prefetchHook = ctx.prefetchHook;
        tagReplacer = ctx.tagReplacer;
        overrideMIME = ctx.overrideMIME;
        cooldownRetries = ctx.cooldownRetries;
        cooldownTime = ctx.cooldownTime;
        ignoreUSKDatehints = ctx.ignoreUSKDatehints;
        schemeHostAndPort = ctx.schemeHostAndPort;
        // Like Java, charset and ignoreStore are not copied.

        if (maskID == IDENTICAL_MASK || maskID == SPLITFILE_DEFAULT_MASK)
        {
            // DEFAULT
        }
        else if (maskID == SPLITFILE_DEFAULT_BLOCK_MASK)
        {
            maxRecursionLevel = 1;
            maxArchiveRestarts = 0;
            dontEnterImplicitArchives = true;
            allowSplitfiles = false;
            followRedirects = false;
            maxDataBlocksPerSegment = 0;
            maxCheckBlocksPerSegment = 0;
            returnZIPManifests = false;
        }
        else if (maskID == SET_RETURN_ARCHIVES)
        {
            returnZIPManifests = true;
        }
        else throw new ArgumentException();
    }

    /// <summary>Field for field copy.</summary>
    public FetchContext Clone() => (FetchContext)MemberwiseClone();

    object ICloneable.Clone() => Clone();

    public void SetCooldownRetries(int cooldownRetries)
    {
        if (cooldownRetries < 0) throw new ArgumentException("Bogus negative retries");
        if (cooldownRetries > IRequestScheduler.COOLDOWN_RETRIES)
            throw new ArgumentException("Invalid COOLDOWN_RETRIES: Must be <= " + IRequestScheduler.COOLDOWN_RETRIES + " since the network will not tolerate more than that");
        this.cooldownRetries = cooldownRetries;
    }

    /// <summary>Set the cooldown time.</summary>
    public void SetCooldownTime(long cooldownTime) => SetCooldownTime(cooldownTime, false);

    /// <summary>Only for tests.</summary>
    public void SetCooldownTime(long cooldownTime, bool force)
    {
        if (cooldownTime < 0) throw new ArgumentException("Bogus negative cooldown time");
        if (cooldownTime < IRequestScheduler.COOLDOWN_PERIOD && !force)
            throw new ArgumentException("Invalid COOLDOWN_PERIOD: Must be >= " + IRequestScheduler.COOLDOWN_PERIOD + " since ULPRs will ensure fast response at that level");
        this.cooldownTime = cooldownTime;
    }

    public int GetCooldownRetries() => cooldownRetries;

    public string? GetSchemeHostAndPort() => schemeHostAndPort;

    public long GetCooldownTime() => cooldownTime;

    private const long CLIENT_DETAIL_MAGIC = 0x5ae53b0ce18dd821L;
    private const int CLIENT_DETAIL_VERSION = 1;

    public void WriteTo(IDataOutput dos)
    {
        dos.WriteLong(CLIENT_DETAIL_MAGIC);
        dos.WriteInt(CLIENT_DETAIL_VERSION);
        dos.WriteLong(maxOutputLength);
        dos.WriteLong(maxTempLength);
        dos.WriteInt(maxRecursionLevel);
        dos.WriteInt(maxArchiveRestarts);
        dos.WriteInt(maxArchiveLevels);
        dos.WriteBoolean(dontEnterImplicitArchives);
        dos.WriteInt(maxSplitfileBlockRetries);
        dos.WriteInt(maxNonSplitfileRetries);
        dos.WriteInt(maxUSKRetries);
        dos.WriteBoolean(allowSplitfiles);
        dos.WriteBoolean(followRedirects);
        dos.WriteBoolean(localRequestOnly);
        dos.WriteBoolean(ignoreStore);
        dos.WriteInt(maxMetadataSize);
        dos.WriteInt(maxDataBlocksPerSegment);
        dos.WriteInt(maxCheckBlocksPerSegment);
        dos.WriteBoolean(returnZIPManifests);
        dos.WriteBoolean(filterData);
        dos.WriteBoolean(ignoreTooManyPathComponents);
        if (blocks != null) throw new NotSupportedException("Binary blob not supported");
        if (allowedMIMETypes != null)
        {
            dos.WriteInt(allowedMIMETypes.Count);
            foreach (string s in allowedMIMETypes) dos.WriteUTF(s);
        }
        else dos.WriteInt(0);
        dos.WriteUTF(charset ?? "");
        dos.WriteBoolean(canWriteClientCache);
        if (prefetchHook != null) throw new NotSupportedException("Prefetch hook not supported");
        if (tagReplacer != null) throw new NotSupportedException("Tag replacer not supported");
        dos.WriteUTF(overrideMIME ?? "");
        dos.WriteInt(cooldownRetries);
        dos.WriteLong(cooldownTime);
        dos.WriteBoolean(ignoreUSKDatehints);
        dos.WriteUTF(schemeHostAndPort ?? "");
    }

    /// <summary>Create from a saved form, e.g. for restarting a request from scratch. Creates its own SimpleEventProducer.</summary>
    /// <exception cref="StorageFormatException">If the data is badly formatted.</exception>
    /// <exception cref="IOException">If unable to read from the stream.</exception>
    public FetchContext(IDataInput dis)
    {
        long magic = dis.ReadLong();
        if (magic != CLIENT_DETAIL_MAGIC) throw new StorageFormatException("Bad magic for fetch settings (FetchContext)");
        int version = dis.ReadInt();
        if (version != CLIENT_DETAIL_VERSION) throw new StorageFormatException("Bad version for fetch settings (FetchContext)");
        maxOutputLength = dis.ReadLong();
        if (maxOutputLength < 0) throw new StorageFormatException("Bad max output length");
        maxTempLength = dis.ReadLong();
        if (maxTempLength < 0) throw new StorageFormatException("Bad max temp length");
        maxRecursionLevel = dis.ReadInt();
        if (maxRecursionLevel < 0) throw new StorageFormatException("Bad max recursion level");
        maxArchiveRestarts = dis.ReadInt();
        if (maxArchiveRestarts < 0) throw new StorageFormatException("Bad max archive restarts");
        maxArchiveLevels = dis.ReadInt();
        if (maxArchiveLevels < 0) throw new StorageFormatException("Bad max archive levels");
        dontEnterImplicitArchives = dis.ReadBoolean();
        maxSplitfileBlockRetries = dis.ReadInt();
        if (maxSplitfileBlockRetries < -1) throw new StorageFormatException("Bad max splitfile block retries");
        maxNonSplitfileRetries = dis.ReadInt();
        if (maxNonSplitfileRetries < -1) throw new StorageFormatException("Bad non-splitfile retries");
        maxUSKRetries = dis.ReadInt();
        if (maxUSKRetries < -1) throw new StorageFormatException("Bad max USK retries");
        allowSplitfiles = dis.ReadBoolean();
        followRedirects = dis.ReadBoolean();
        localRequestOnly = dis.ReadBoolean();
        ignoreStore = dis.ReadBoolean();
        maxMetadataSize = dis.ReadInt();
        if (maxMetadataSize < 0) throw new StorageFormatException("Bad max metadata size");
        maxDataBlocksPerSegment = dis.ReadInt();
        if (maxDataBlocksPerSegment < 0 || maxDataBlocksPerSegment > FECCodec.MAX_TOTAL_BLOCKS_PER_SEGMENT)
            throw new StorageFormatException("Bad max blocks per segment");
        maxCheckBlocksPerSegment = dis.ReadInt();
        if (maxCheckBlocksPerSegment < 0 || maxCheckBlocksPerSegment > FECCodec.MAX_TOTAL_BLOCKS_PER_SEGMENT)
            throw new StorageFormatException("Bad max blocks per segment");
        returnZIPManifests = dis.ReadBoolean();
        filterData = dis.ReadBoolean();
        ignoreTooManyPathComponents = dis.ReadBoolean();
        int x = dis.ReadInt();
        if (x < 0) throw new StorageFormatException("Bad allowed MIME types length " + x);
        if (x == 0) allowedMIMETypes = null;
        else
        {
            allowedMIMETypes = new HashSet<string>();
            for (int i = 0; i < x; i++) allowedMIMETypes.Add(dis.ReadUTF());
        }
        string s = dis.ReadUTF();
        charset = s.Length == 0 ? null : s;
        canWriteClientCache = dis.ReadBoolean();
        s = dis.ReadUTF();
        overrideMIME = s.Length == 0 ? null : s;
        cooldownRetries = dis.ReadInt();
        cooldownTime = dis.ReadLong();
        ignoreUSKDatehints = dis.ReadBoolean();
        try
        {
            s = dis.ReadUTF();
        }
        catch (EOFException)
        {
            // Old version without schemeHostAndPort.
            s = "";
        }
        schemeHostAndPort = s.Length == 0 ? null : s;
        hasOwnEventProducer = true;
        eventProducer = new SimpleEventProducer();
        blocks = null;
    }

    private static int B(bool b) => b ? 1231 : 1237;

    private static int H(string? s) => s == null ? 0 : Java.StringHashCode(s);

    private static int H(long v) => (int)(v ^ (v >>> 32));

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        unchecked
        {
            // eventProducer is not included, assumed to be unique. Blocks are not included either.
            result = prime * result + B(allowSplitfiles);
            result = prime * result + (allowedMIMETypes == null ? 0 : allowedMIMETypes.Aggregate(0, (acc, m) => acc + Java.StringHashCode(m)));
            result = prime * result + B(canWriteClientCache);
            result = prime * result + H(charset);
            result = prime * result + cooldownRetries;
            result = prime * result + H(cooldownTime);
            result = prime * result + B(dontEnterImplicitArchives);
            result = prime * result + B(filterData);
            result = prime * result + B(followRedirects);
            result = prime * result + B(hasOwnEventProducer);
            result = prime * result + B(ignoreStore);
            result = prime * result + B(ignoreTooManyPathComponents);
            result = prime * result + B(ignoreUSKDatehints);
            result = prime * result + B(localRequestOnly);
            result = prime * result + maxArchiveLevels;
            result = prime * result + maxArchiveRestarts;
            result = prime * result + maxCheckBlocksPerSegment;
            result = prime * result + maxDataBlocksPerSegment;
            result = prime * result + maxMetadataSize;
            result = prime * result + maxNonSplitfileRetries;
            result = prime * result + H(maxOutputLength);
            result = prime * result + maxRecursionLevel;
            result = prime * result + maxSplitfileBlockRetries;
            result = prime * result + H(maxTempLength);
            result = prime * result + maxUSKRetries;
            result = prime * result + H(overrideMIME);
            result = prime * result + (prefetchHook == null ? 0 : prefetchHook.GetHashCode());
            result = prime * result + B(returnZIPManifests);
            result = prime * result + (tagReplacer == null ? 0 : tagReplacer.GetHashCode());
            result = prime * result + H(schemeHostAndPort);
        }
        return result;
    }

    /// <summary>Compares only the actual config values; ignores the EventProducer.</summary>
    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || obj.GetType() != GetType()) return false;
        var other = (FetchContext)obj;
        if (allowSplitfiles != other.allowSplitfiles) return false;
        if (allowedMIMETypes == null ? other.allowedMIMETypes != null : other.allowedMIMETypes == null || !allowedMIMETypes.SetEquals(other.allowedMIMETypes)) return false;
        // We *DO* compare on blocks (reference equality unless the set overrides Equals), like fred.
        if (!Equals(blocks, other.blocks)) return false;
        return canWriteClientCache == other.canWriteClientCache
            && charset == other.charset
            && cooldownRetries == other.cooldownRetries
            && cooldownTime == other.cooldownTime
            && dontEnterImplicitArchives == other.dontEnterImplicitArchives
            && filterData == other.filterData
            && followRedirects == other.followRedirects
            && hasOwnEventProducer == other.hasOwnEventProducer
            && ignoreStore == other.ignoreStore
            && ignoreTooManyPathComponents == other.ignoreTooManyPathComponents
            && ignoreUSKDatehints == other.ignoreUSKDatehints
            && localRequestOnly == other.localRequestOnly
            && maxArchiveLevels == other.maxArchiveLevels
            && maxArchiveRestarts == other.maxArchiveRestarts
            && maxCheckBlocksPerSegment == other.maxCheckBlocksPerSegment
            && maxDataBlocksPerSegment == other.maxDataBlocksPerSegment
            && maxMetadataSize == other.maxMetadataSize
            && maxNonSplitfileRetries == other.maxNonSplitfileRetries
            && maxOutputLength == other.maxOutputLength
            && maxRecursionLevel == other.maxRecursionLevel
            && maxSplitfileBlockRetries == other.maxSplitfileBlockRetries
            && maxTempLength == other.maxTempLength
            && maxUSKRetries == other.maxUSKRetries
            && overrideMIME == other.overrideMIME
            && Equals(prefetchHook, other.prefetchHook)
            && returnZIPManifests == other.returnZIPManifests
            && Equals(tagReplacer, other.tagReplacer)
            && schemeHostAndPort == other.schemeHostAndPort;
    }
}
