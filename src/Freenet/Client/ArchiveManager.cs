using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Freenet.Client.Async;
using Freenet.Compat;
using Freenet.Compat.BZip2;
using Freenet.Compat.SevenZip;
using Freenet.Compat.Zip;
using Freenet.Keys;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Support.IO;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Client;

/// <summary>
/// Cache of recently decoded archives (port of freenet.client.ArchiveManager):
/// keeps up to N ArchiveStoreContexts in RAM, and up to Y bytes of extracted files in temp
/// buckets. Always take the lock on ArchiveStoreContext before the lock on ArchiveManager.
/// <para>
/// TAR is read with System.Formats.Tar and ZIP with System.IO.Compression instead of Apache
/// commons-compress and java.util.zip. Archive contents never leave the node (only the
/// files a fetch asks for), so differences on malformed archives only change which error
/// a fetch fails with.
/// </para>
/// </summary>
public partial class ArchiveManager
{
    public const string METADATA_NAME = ".metadata";
    private static bool logMINOR;

    /// <summary>Archive types. WARNING: the metadata IDs go into metadata; the names were persisted by fred.</summary>
    public sealed class ARCHIVE_TYPE : JavaEnum<ARCHIVE_TYPE>
    {
        private static readonly List<ARCHIVE_TYPE> values = [];

        /// <summary>Eventually get rid of ZIP support at some point.</summary>
        public static readonly ARCHIVE_TYPE ZIP = new(0, nameof(ZIP), 0, ["application/zip", "application/x-zip"]);
        public static readonly ARCHIVE_TYPE TAR = new(1, nameof(TAR), 1, ["application/x-tar"]);

        public readonly short metadataID;
        public readonly string[] mimeTypes;

        private ARCHIVE_TYPE(int ordinal, string name, short metadataID, string[] mimeTypes) : base(ordinal, name)
        {
            this.metadataID = metadataID;
            this.mimeTypes = mimeTypes;
            values.Add(this);
        }

        public static IReadOnlyList<ARCHIVE_TYPE> Values() => values;

        public static bool IsValidMetadataID(short id) => values.Any(t => t.metadataID == id);

        /// <summary>Is the given MIME type an archive type that we can deal with?</summary>
        public static bool IsUsableArchiveType(string type) => GetArchiveType(type) != null;

        public static ARCHIVE_TYPE? GetArchiveType(string? type)
        {
            if (type == null) return null;
            foreach (var current in values)
                foreach (string ctype in current.mimeTypes)
                    if (string.Equals(ctype, type, StringComparison.OrdinalIgnoreCase)) return current;
            return null;
        }

        public static ARCHIVE_TYPE? GetArchiveType(short type) => values.FirstOrDefault(t => t.metadataID == type);

        public static ARCHIVE_TYPE GetDefault() => TAR;
    }

    internal readonly long maxArchivedFileSize;

    // ArchiveHandler's
    internal readonly int maxArchiveHandlers;
    private readonly LRUMap<FreenetURI, ArchiveStoreContext> archiveHandlers;

    // Data cache
    /// <summary>Maximum number of cached ArchiveStoreItems.</summary>
    internal readonly int maxCachedElements;
    /// <summary>Maximum cached data in bytes.</summary>
    internal readonly long maxCachedData;
    /// <summary>Currently cached data in bytes.</summary>
    private long cachedData;
    /// <summary>Map from ArchiveKey to ArchiveStoreItem.</summary>
    private readonly LRUMap<ArchiveKey, ArchiveStoreItem> storedData;
    private readonly IBucketFactory tempBucketFactory;

    /// <summary>Create an ArchiveManager.</summary>
    /// <param name="maxHandlers">The maximum number of containers to track.</param>
    /// <param name="maxCachedData">The maximum size of the cache, in bytes.</param>
    /// <param name="maxArchivedFileSize">The maximum extracted size of a single file in any archive.</param>
    /// <param name="maxCachedElements">The maximum number of cached extracted files.</param>
    /// <param name="tempBucketFactory">Where extracted files are stored.</param>
    public ArchiveManager(int maxHandlers, long maxCachedData, long maxArchivedFileSize, int maxCachedElements, IBucketFactory tempBucketFactory)
    {
        maxArchiveHandlers = maxHandlers;
        archiveHandlers = LRUMap<FreenetURI, ArchiveStoreContext>.CreateSafeMap(FreenetURI.FAST_COMPARATOR);
        this.maxCachedElements = maxCachedElements;
        this.maxCachedData = maxCachedData;
        storedData = new LRUMap<ArchiveKey, ArchiveStoreItem>();
        this.maxArchivedFileSize = maxArchivedFileSize;
        this.tempBucketFactory = tempBucketFactory;
        logMINOR = Logger.ShouldLog(LogLevel.MINOR, this);
    }

    /// <summary>Add an ArchiveHandler by key.</summary>
    private void PutCached(FreenetURI key, ArchiveStoreContext zip)
    {
        lock (this)
        {
            if (logMINOR) Logger.Minor(this, "Put cached AH for " + key + " : " + zip);
            archiveHandlers.Push(key, zip);
            while (archiveHandlers.Size() > maxArchiveHandlers) archiveHandlers.PopKey(); // dump it
        }
    }

    /// <summary>Get an ArchiveHandler by key.</summary>
    internal ArchiveStoreContext? GetCached(FreenetURI key)
    {
        if (logMINOR) Logger.Minor(this, "Get cached AH for " + key);
        lock (this)
        {
            ArchiveStoreContext? handler = archiveHandlers.Get(key);
            if (handler == null) return null;
            archiveHandlers.Push(key, handler);
            return handler;
        }
    }

    /// <summary>Create (or get from cache) the store context for an archive.</summary>
    internal ArchiveStoreContext? MakeContext(FreenetURI key, ARCHIVE_TYPE archiveType, COMPRESSOR_TYPE? ctype, bool returnNullIfNotFound)
    {
        lock (this)
        {
            ArchiveStoreContext? handler = GetCached(key);
            if (handler != null) return handler;
            if (returnNullIfNotFound) return null;
            handler = new ArchiveStoreContext(key, archiveType);
            PutCached(key, handler);
            return handler;
        }
    }

    /// <summary>Create an archive handler. It will try to serve from cache, but if that fails, will re-fetch.</summary>
    public IArchiveHandler MakeHandler(FreenetURI key, ARCHIVE_TYPE archiveType, COMPRESSOR_TYPE? ctype, bool forceRefetch, bool persistent) =>
        new ArchiveHandlerImpl(key, archiveType, ctype, forceRefetch);

    /// <summary>Get a cached, previously extracted, file from an archive, or null.</summary>
    /// <exception cref="ArchiveFailureException"/>
    public IBucket? GetCached(FreenetURI key, string filename)
    {
        if (logMINOR) Logger.Minor(this, "Fetch cached: " + key + ' ' + filename);
        var k = new ArchiveKey(key, filename);
        ArchiveStoreItem? asi;
        lock (this)
        {
            asi = storedData.Get(k);
            if (asi == null) return null;
            // Promote to top of LRU
            storedData.Push(k, asi);
        }
        if (logMINOR) Logger.Minor(this, "Found data");
        return asi.GetReaderBucket();
    }

    /// <summary>Remove a file from the cache. Called after it has been removed from its ArchiveHandler.</summary>
    internal void RemoveCachedItem(ArchiveStoreItem item)
    {
        lock (this)
        {
            long size = item.SpaceUsed();
            storedData.RemoveKey(item.key);
            // Hard disk space limit = remove it here.
            cachedData -= size;
            if (logMINOR) Logger.Minor(this, "removeCachedItem: " + item);
            item.Close();
        }
    }

    /// <summary>Extract data to cache. Call synchronized on ctx.</summary>
    /// <param name="key">The key the data was fetched from.</param>
    /// <param name="archiveType">The archive type.</param>
    /// <param name="ctype">Compression applied to the archive, or null.</param>
    /// <param name="data">The actual data fetched.</param>
    /// <param name="archiveContext">The context for the whole fetch process.</param>
    /// <param name="ctx">The ArchiveStoreContext for this key.</param>
    /// <param name="element">A particular element that the caller is especially interested in, or null.</param>
    /// <param name="callback">Called if we find that element, or if we don't.</param>
    /// <param name="context">The client context, passed to the callback.</param>
    /// <exception cref="ArchiveFailureException">If we could not extract the data, or it was too big, etc.</exception>
    /// <exception cref="ArchiveRestartException">If the archive changed and the request must be restarted.</exception>
    internal void ExtractToCache(FreenetURI key, ARCHIVE_TYPE archiveType, COMPRESSOR_TYPE? ctype, IBucket data, ArchiveContext archiveContext, ArchiveStoreContext ctx, string? element, IArchiveExtractCallback? callback, ClientContext context)
    {
        logMINOR = Logger.ShouldLog(LogLevel.MINOR, this);

        // Java leaves this null when element is null and would then NPE; it is never null in practice.
        var gotElement = new MutableBoolean();

        if (logMINOR) Logger.Minor(this, "Extracting " + key);
        ctx.RemoveAllCachedItems(this); // flush cache anyway
        long expectedSize = ctx.GetLastSize();
        long archiveSize = data.Size();
        // Set if we need to throw a RestartedException rather than returning success, after we have unpacked everything.
        bool throwAtExit = false;
        if (expectedSize != -1 && archiveSize != expectedSize)
        {
            throwAtExit = true;
            ctx.SetLastSize(archiveSize);
        }
        byte[]? expectedHash = ctx.GetLastHash();
        if (expectedHash != null)
        {
            byte[] realHash;
            try
            {
                realHash = BucketTools.Hash(data);
            }
            catch (IOException e)
            {
                throw new ArchiveFailureException("Error reading archive data: " + e, e);
            }
            if (!realHash.AsSpan().SequenceEqual(expectedHash)) throwAtExit = true;
            ctx.SetLastHash(realHash);
        }

        if (archiveSize > archiveContext.maxArchiveSize)
            throw new ArchiveFailureException("Archive too big (" + archiveSize + " > " + archiveContext.maxArchiveSize + ")!");
        else if (archiveSize <= 0)
            throw new ArchiveFailureException("Archive too small! (" + archiveSize + ')');
        else if (logMINOR)
            Logger.Minor(this, "Container size (possibly compressed): " + archiveSize + " for " + data);

        Stream? @is = null;
        IBucket? decompressed = null;
        try
        {
            if (ctype == null || ARCHIVE_TYPE.ZIP == archiveType)
            {
                if (logMINOR) Logger.Minor(this, "No compression");
                @is = data.GetInputStream();
            }
            else if (ctype == COMPRESSOR_TYPE.BZIP2)
            {
                if (logMINOR) Logger.Minor(this, "dealing with BZIP2");
                // Like commons-compress BZip2CompressorInputStream: expects the full "BZh" header.
                @is = new BZip2InputStream(data.GetInputStream());
            }
            else if (ctype == COMPRESSOR_TYPE.GZIP)
            {
                if (logMINOR) Logger.Minor(this, "dealing with GZIP");
                @is = new GZIPInputStream(data.GetInputStream());
            }
            else if (ctype == COMPRESSOR_TYPE.LZMA_NEW)
            {
                // Java decompresses on another thread through a pipe, with maxLength = the compressed
                // size and maxCheckSizeLength = expectedSize. Here it goes to a temp bucket first.
                decompressed = tempBucketFactory.MakeBucket(-1);
                try
                {
                    using Stream inp = data.GetInputStream();
                    using Stream os = decompressed.GetOutputStream();
                    COMPRESSOR_TYPE.LZMA_NEW.Decompress(inp, os, data.Size(), expectedSize);
                }
                catch (Exception e) when (e is IOException || e is CompressionOutputSizeException)
                {
                    Logger.Error(this, "Failed to decompress archive: " + e, e);
                    throw new ArchiveFailureException("An exception occured decompressing: " + e.Message, e);
                }
                @is = decompressed.GetInputStream();
            }
            else if (ctype == COMPRESSOR_TYPE.LZMA)
            {
                if (logMINOR) Logger.Minor(this, "dealing with LZMA");
                decompressed = DecodeLzmaAlone(data);
                @is = decompressed.GetInputStream();
            }
            else
            {
                @is = data.GetInputStream();
            }

            if (ARCHIVE_TYPE.ZIP == archiveType)
                HandleZIPArchive(ctx, key, @is, element, callback, gotElement, throwAtExit, context);
            else if (ARCHIVE_TYPE.TAR == archiveType)
                HandleTARArchive(ctx, key, @is, element, callback, gotElement, throwAtExit, context);
            else
                throw new ArchiveFailureException("Unknown or unsupported archive algorithm " + archiveType);
        }
        catch (IOException ioe)
        {
            throw new ArchiveFailureException("An IOE occured: " + ioe.Message, ioe);
        }
        finally
        {
            if (@is != null) Closer.Close(@is);
            decompressed?.Free();
        }
    }

    /// <summary>
    /// Decode an LZMA "alone" stream (5 property bytes, 8 byte little-endian uncompressed size,
    /// -1 = until end marker), as net.contrapunctus.lzma.LzmaInputStream reads it.
    /// </summary>
    private IBucket DecodeLzmaAlone(IBucket data)
    {
        IBucket output = tempBucketFactory.MakeBucket(-1);
        bool success = false;
        try
        {
            using (Stream inp = data.GetInputStream())
            using (Stream os = output.GetOutputStream())
            {
                byte[] props = new byte[5];
                byte[] sizeBytes = new byte[8];
                if (inp.ReadAtLeast(props, 5, false) != 5 || inp.ReadAtLeast(sizeBytes, 8, false) != 8)
                    throw new IOException("LZMA: truncated header");
                long outSize = BitConverter.ToInt64(BitConverter.IsLittleEndian ? sizeBytes : sizeBytes.Reverse().ToArray());
                var decoder = new LzmaDecoder();
                if (!decoder.SetDecoderProperties(props)) throw new IOException("LZMA: corrupted header");
                if (!decoder.Code(inp, os, outSize)) throw new IOException("LZMA: corrupted data");
            }
            success = true;
            return output;
        }
        finally
        {
            if (!success) output.Free();
        }
    }

    private interface IArchiveEntryReader
    {
        /// <summary>Next non-directory entry's (name, declared size, data stream or null), or null at the end.</summary>
        (string name, long size, Stream? data)? Next();
    }

    private sealed class TarEntries(Stream s) : IArchiveEntryReader, IDisposable
    {
        private readonly TarReader reader = new(s, leaveOpen: true);

        public (string name, long size, Stream? data)? Next()
        {
            while (true)
            {
                TarEntry? entry = reader.GetNextEntry(copyData: false);
                if (entry == null) return null;
                // commons-compress consumes PAX global headers itself.
                if (entry.EntryType == TarEntryType.GlobalExtendedAttributes) continue;
                // commons-compress: directory type, or a name ending with '/'.
                if (entry.EntryType == TarEntryType.Directory || entry.Name.EndsWith('/')) continue;
                return (entry.Name, entry.Length, entry.DataStream);
            }
        }

        public void Dispose() => reader.Dispose();
    }

    private sealed class ZipEntries(Stream s) : IArchiveEntryReader, IDisposable
    {
        // java.util.zip.ZipInputStream(in) decodes names as UTF-8.
        private readonly ZipArchive zip = new(s, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: Encoding.UTF8);
        private int index;
        private Stream? current;

        public (string name, long size, Stream? data)? Next()
        {
            current?.Dispose();
            current = null;
            while (index < zip.Entries.Count)
            {
                ZipArchiveEntry entry = zip.Entries[index++];
                if (entry.FullName.EndsWith('/')) continue; // ZipEntry.isDirectory()
                current = entry.Open();
                return (entry.FullName, entry.Length, current);
            }
            return null;
        }

        public void Dispose()
        {
            current?.Dispose();
            zip.Dispose();
        }
    }

    private void HandleTARArchive(ArchiveStoreContext ctx, FreenetURI key, Stream data, string? element, IArchiveExtractCallback? callback, MutableBoolean gotElement, bool throwAtExit, ClientContext context)
    {
        if (logMINOR) Logger.Minor(this, "Handling a TAR Archive");
        TarEntries? reader = null;
        try
        {
            reader = new TarEntries(data);
            HandleArchive(reader, ctx, key, element, callback, gotElement, throwAtExit, context);
        }
        catch (Exception e) when (e is IOException || e is InvalidDataException || e is FormatException || e is ArgumentException)
        {
            throw new ArchiveFailureException("Error reading archive: " + e.Message, e);
        }
        finally
        {
            reader?.Dispose();
        }
    }

    private void HandleZIPArchive(ArchiveStoreContext ctx, FreenetURI key, Stream data, string? element, IArchiveExtractCallback? callback, MutableBoolean gotElement, bool throwAtExit, ClientContext context)
    {
        if (logMINOR) Logger.Minor(this, "Handling a ZIP Archive");
        ZipEntries? reader = null;
        try
        {
            reader = new ZipEntries(data);
            HandleArchive(reader, ctx, key, element, callback, gotElement, throwAtExit, context);
        }
        catch (Exception e) when (e is IOException || e is InvalidDataException || e is ArgumentException)
        {
            throw new ArchiveFailureException("Error reading archive: " + e.Message, e);
        }
        finally
        {
            try
            {
                reader?.Dispose();
            }
            catch (Exception e)
            {
                Logger.Error(this, "Failed to close stream: " + e, e);
            }
        }
    }

    /// <summary>The common body of fred's handleTARArchive / handleZIPArchive.</summary>
    private void HandleArchive(IArchiveEntryReader reader, ArchiveStoreContext ctx, FreenetURI key, string? element, IArchiveExtractCallback? callback, MutableBoolean gotElement, bool throwAtExit, ClientContext context)
    {
        byte[] buf = new byte[32768];
        var names = new HashSet<string>();
        bool gotMetadata = false;

        while (true)
        {
            var next = reader.Next();
            if (next == null) break;
            var (rawName, size, entryData) = next.Value;
            string name = StripLeadingSlashes(rawName);
            if (names.Contains(name))
            {
                Logger.Error(this, "Duplicate key " + name + " in archive " + key);
                continue;
            }
            if (name == ".metadata") gotMetadata = true;
            if (size > maxArchivedFileSize && name != element)
            {
                addErrorElement(name, "File too big: " + size + " greater than current archived file size limit " + maxArchivedFileSize);
                continue;
            }
            // Read the element
            long realLen = 0;
            IBucket output = tempBucketFactory.MakeBucket(size);
            Stream? @out = output.GetOutputStream();
            bool tooBigWhileReading = false;
            try
            {
                int readBytes;
                while (entryData != null && (readBytes = entryData.Read(buf, 0, buf.Length)) > 0)
                {
                    @out.Write(buf, 0, readBytes);
                    // Deliberate fix: fred adds realLen to readBytes (and never updates realLen), so
                    // this limit only ever looked at one 32KB chunk; a ZIP entry with no declared size
                    // could then be any size. Count the real length.
                    realLen += readBytes;
                    if (realLen > maxArchivedFileSize && name != element)
                    {
                        addErrorElement(name, "File too big: " + maxArchivedFileSize + " greater than current archived file size limit " + maxArchivedFileSize);
                        @out.Dispose();
                        @out = null;
                        output.Free();
                        tooBigWhileReading = true;
                        break;
                    }
                }
            }
            finally
            {
                @out?.Dispose();
            }
            if (tooBigWhileReading) continue;
            if (size <= maxArchivedFileSize && realLen <= maxArchivedFileSize)
            {
                AddStoreElement(ctx, key, name, output, gotElement, element, callback, context);
                names.Add(name);
                TrimStoredData();
            }
            else
            {
                // We are here because they asked for this file.
                callback!.GotBucket(output, context);
                gotElement.value = true;
                addErrorElement(name, "File too big: " + Math.Max(size, realLen) + " greater than current archived file size limit " + maxArchivedFileSize);
            }
        }

        // If no metadata, generate some
        if (!gotMetadata)
        {
            GenerateMetadata(ctx, key, names, gotElement, element, callback, context);
            TrimStoredData();
        }
        if (throwAtExit) throw new ArchiveRestartException("Archive changed on re-fetch");

        if (!gotElement.value && element != null) callback!.NotInArchive(context);

        void addErrorElement(string n, string error) => AddErrorElement(ctx, key, n, error, true);
    }

    private static string StripLeadingSlashes(string name)
    {
        while (name.Length > 1 && name[0] == '/') name = name.Substring(1);
        return name;
    }

    /// <summary>Generate fake metadata for an archive which doesn't have any.</summary>
    private ArchiveStoreItem GenerateMetadata(ArchiveStoreContext ctx, FreenetURI key, ISet<string> names, MutableBoolean gotElement, string? element2, IArchiveExtractCallback? callback, ClientContext context)
    {
        // Construct a filesystem tree of the names; each level becomes a simple manifest of
        // archive internal redirects; the result is stored as ".metadata".
        var dir = new JavaHashMap<string, object>();
        foreach (string name in names) AddToDirectory(dir, name, "");
        var metadata = new Metadata(dir, "");
        int x = 0;
        while (true)
        {
            try
            {
                IBucket bucket = metadata.ToBucket(tempBucketFactory);
                return AddStoreElement(ctx, key, ".metadata", bucket, gotElement, element2, callback, context);
            }
            catch (MetadataUnresolvedException e)
            {
                try
                {
                    x = Resolve(e, x, tempBucketFactory, ctx, key, gotElement, element2, callback, context);
                }
                catch (IOException e1)
                {
                    throw new ArchiveFailureException("Failed to create metadata: " + e1, e1);
                }
            }
            catch (IOException e1)
            {
                Logger.Error(this, "Failed to create metadata: " + e1, e1);
                throw new ArchiveFailureException("Failed to create metadata: " + e1, e1);
            }
        }
    }

    private int Resolve(MetadataUnresolvedException e, int x, IBucketFactory bf, ArchiveStoreContext ctx, FreenetURI key, MutableBoolean gotElement, string? element2, IArchiveExtractCallback? callback, ClientContext context)
    {
        foreach (Metadata m in e.mustResolve)
        {
            try
            {
                AddStoreElement(ctx, key, ".metadata-" + x++, m.ToBucket(bf), gotElement, element2, callback, context);
            }
            catch (MetadataUnresolvedException)
            {
                // Bug kept from fred: it recurses on the outer exception e, not the new one.
                x = Resolve(e, x, bf, ctx, key, gotElement, element2, callback, context);
            }
        }
        return x;
    }

    private static void AddToDirectory(IDictionary<string, object> dir, string name, string prefix)
    {
        int x = name.IndexOf('/');
        if (x < 0)
        {
            if (dir.ContainsKey(name)) throw new ArchiveFailureException("Invalid archive: contains " + prefix + name + " twice");
            dir[name] = name;
        }
        else
        {
            string before = name.Substring(0, x);
            string after = x == name.Length - 1 ? "" : name.Substring(x + 1);
            if (!dir.TryGetValue(before, out object? o))
            {
                o = new JavaHashMap<string, object>();
                dir[before] = o;
            }
            else if (o is string)
                throw new ArchiveFailureException("Invalid archive: contains " + name + " as both file and dir");
            AddToDirectory(Metadata.ForceMap(o), after, prefix + before + '/');
        }
    }

    /// <summary>Add an error element to the cache (a file in the archive that is invalid, usually too large).</summary>
    private void AddErrorElement(ArchiveStoreContext ctx, FreenetURI key, string name, string error, bool tooBig)
    {
        var element = new ErrorArchiveStoreItem(ctx, key, name, error, tooBig);
        element.AddToContext();
        if (logMINOR) Logger.Minor(this, "Adding error element: " + element + " for " + key + ' ' + name);
        lock (this)
        {
            ArchiveStoreItem? oldItem = storedData.Get(element.key);
            storedData.Push(element.key, element);
            if (oldItem != null)
            {
                oldItem.Close();
                cachedData -= oldItem.SpaceUsed();
                if (logMINOR) Logger.Minor(this, "Dropping old store element from archive cache: " + oldItem);
            }
        }
    }

    /// <summary>
    /// Add a store element. If it is the file the callback wants (and we have not already
    /// delivered it), a reader bucket is taken before it enters the LRU and is passed to the
    /// callback.
    /// </summary>
    private ArchiveStoreItem AddStoreElement(ArchiveStoreContext ctx, FreenetURI key, string name, IBucket temp, MutableBoolean gotElement, string? callbackName, IArchiveExtractCallback? callback, ClientContext context)
    {
        var element = new RealArchiveStoreItem(ctx, key, name, temp);
        element.AddToContext();
        if (logMINOR) Logger.Minor(this, "Adding store element: " + element + " ( " + key + ' ' + name + " size " + element.SpaceUsed() + " )");
        IBucket? matchBucket = null;
        if (!gotElement.value && name == callbackName) matchBucket = element.GetReaderBucket();
        lock (this)
        {
            ArchiveStoreItem? oldItem = storedData.Get(element.key);
            storedData.Push(element.key, element);
            cachedData += element.SpaceUsed();
            if (oldItem != null)
            {
                cachedData -= oldItem.SpaceUsed();
                if (logMINOR) Logger.Minor(this, "Dropping old store element from archive cache: " + oldItem);
                oldItem.Close();
            }
        }
        if (matchBucket != null)
        {
            callback!.GotBucket(matchBucket, context);
            gotElement.value = true;
        }
        return element;
    }

    /// <summary>Drop any stored data beyond the limit.</summary>
    private void TrimStoredData()
    {
        lock (this)
        {
            while (true)
            {
                if (cachedData <= maxCachedData && storedData.Size() <= maxCachedElements) return;
                if (storedData.IsEmpty())
                {
                    Logger.Error(this, "storedData is empty but still over limit: cachedData=" + cachedData + " / " + maxCachedData);
                    return;
                }
                ArchiveStoreItem item = storedData.PopValue()!;
                cachedData -= item.SpaceUsed();
                // Hard limit: delete within the lock.
                if (logMINOR)
                    Logger.Minor(this, "Dropping " + item + " : cachedData=" + cachedData + " of " + maxCachedData + " stored items : " + storedData.Size() + " of " + maxCachedElements);
                item.Close();
            }
        }
    }
}
