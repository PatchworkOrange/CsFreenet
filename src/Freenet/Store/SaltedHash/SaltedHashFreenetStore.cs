using System.Buffers.Binary;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.L10n;
using Freenet.Node;
using Freenet.Node.Stats;
using Freenet.Node.UserAlerts;
using Freenet.Support;
using Freenet.Support.IO;
using Rijndael = Freenet.Crypt.Ciphers.Rijndael;

namespace Freenet.Store.SaltedHash;

/// <summary>Statics shared by every SaltedHashFreenetStore, whatever its block type (Java statics are per class, not per type argument).</summary>
public static class SaltedHashFreenetStore
{
    /// <summary>Only one store resizes or rebuilds at a time.</summary>
    internal static readonly object CleanerGlobalLock = new();

    /// <summary>For tests: start the cleaner without the initial random sleep.</summary>
    public static bool NO_CLEANER_SLEEP;
}

/// <summary>
/// Index-less datastore based on a salted hash. Pseudo-random replacement based on a salt chosen
/// when the store is created; keys are checked against the slot filter before probing. Data are
/// encrypted with the routing key and the salt, so they can't be recovered without the routing key.
/// The files (.config, .metadata, .hd, .slotfilter) have the same format as the Java node's, so
/// an existing datastore opens unchanged.
/// </summary>
public class SaltedHashFreenetStore<T> : IFreenetStore<T> where T : class, IStorableBlock
{
    /// <summary>SECURITY: never enable for a client cache!</summary>
    private const bool OPTION_SAVE_PLAINKEY = false;
    internal const int OPTION_MAX_PROBE = 5;

    private const int FLAG_DIRTY = 0x1;
    private const int FLAG_REBUILD_BLOOM = 0x2;

    /// <summary>
    /// Slot filter: one int per slot, so we know exactly which slots to check. bit 31 = checked
    /// (0: unknown, read the entry); bit 30 = occupied; bit 29 = new block (post-1224); bit 28 =
    /// stored in the wrong store; bits 0-23 = first 3 bytes of the salted key.
    /// </summary>
    private readonly ResizablePersistentIntBuffer? slotFilter;
    private readonly bool slotFilterDisabled;
    private const bool USE_SLOT_FILTER = true;

    private const int SLOT_CHECKED = 1 << 31;
    private const int SLOT_OCCUPIED = 1 << 30;
    private const int SLOT_NEW_BLOCK = 1 << 29;
    private const int SLOT_WRONG_STORE = 1 << 28;

    private static bool logMINOR;
    private static bool logDEBUG;

    private readonly string baseDir;
    private readonly string name;
    private readonly StoreCallback<T> callback;
    private readonly bool collisionPossible;
    private readonly int headerBlockLength;
    private readonly int fullKeyLength;
    private readonly int dataBlockLength;
    private readonly JavaRandom random;
    private readonly string bloomFile;

    private long storeSize;
    private int generation;
    private int flags;

    private bool preallocate = true;

    private int closeCalled;

    /// <summary>
    /// If this store is full, try writing to the alternate store with the wrong-store flag set.
    /// Must only go one way (cache to store), or deadlock or infinite recursion can result.
    /// </summary>
    private SaltedHashFreenetStore<T>? altStore;

    public void SetAltStore(SaltedHashFreenetStore<T> store)
    {
        if (store.altStore != null) throw new ArgumentException("Target must not have an altStore - deadlock can result");
        altStore = store;
    }

    public static SaltedHashFreenetStore<T> Construct(string baseDir, string name, StoreCallback<T> callback, JavaRandom random, long maxKeys, bool useSlotFilter,
        SemiOrderedShutdownHook shutdownHook, bool preallocate, bool resizeOnStart, ITicker? exec, byte[]? masterKey) =>
        new(baseDir, name, callback, random, maxKeys, useSlotFilter, shutdownHook, preallocate, resizeOnStart, masterKey);

    private SaltedHashFreenetStore(string baseDir, string name, StoreCallback<T> callback, JavaRandom random, long maxKeys, bool enableSlotFilters,
        SemiOrderedShutdownHook shutdownHook, bool preallocate, bool resizeOnStart, byte[]? masterKey)
    {
        logMINOR = Logger.ShouldLog(LogLevel.MINOR, this);
        logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, this);
        this.baseDir = baseDir;
        this.name = name;
        this.callback = callback;
        collisionPossible = callback.CollisionPossible();
        headerBlockLength = callback.HeaderLength();
        fullKeyLength = callback.FullKeyLength();
        dataBlockLength = callback.DataLength();
        hdPadding = ((headerBlockLength + dataBlockLength + 512 - 1) & ~(512 - 1)) - (headerBlockLength + dataBlockLength);
        this.random = random;
        storeSize = maxKeys;
        this.preallocate = preallocate;
        lockManager = new LockManager();
        NOT_MODIFIED = new Entry(this);
        Directory.CreateDirectory(baseDir);
        if (storeSize > int.MaxValue) // FIXME 64-bit.
            throw new ArgumentException("Store size over MAXINT not supported due to ResizablePersistentIntBuffer limitations.");

        configFile = Path.Combine(baseDir, name + ".config");
        bool newStore = LoadConfigFile(masterKey);
        if (storeSize != 0 && storeSize != maxKeys && prevStoreSize == 0)
        {
            // If not already resizing, start resizing to the new store size.
            prevStoreSize = storeSize;
            storeSize = maxKeys;
            WriteConfigFile();
        }

        newStore |= OpenStoreFiles(baseDir, name);

        bloomFile = Path.Combine(baseDir, name + ".bloom");
        if (System.IO.File.Exists(bloomFile))
        {
            System.IO.File.Delete(bloomFile);
            Console.Error.WriteLine("Deleted old bloom filter for " + name + " - obsoleted by slot filter");
            Console.Error.WriteLine("We will need to rebuild the slot filters, it will take a while and there will be a lot of disk access, but once it's done there should be a lot less disk access.");
        }

        string slotFilterFile = Path.Combine(baseDir, name + ".slotfilter");
        int size = (int)Math.Max(storeSize, prevStoreSize);
        slotFilterDisabled = !enableSlotFilters;
        if (!slotFilterDisabled)
        {
            slotFilter = new ResizablePersistentIntBuffer(slotFilterFile, size);
            Console.Error.WriteLine("Slot filter (" + slotFilterFile + ") for " + name + " is loaded (new=" + (slotFilter.IsNew() ? "true" : "false") + ").");
            if (newStore && slotFilter.IsNew()) slotFilter.Fill(SLOT_CHECKED);
        }
        else if (System.IO.File.Exists(slotFilterFile))
        {
            try
            {
                System.IO.File.Delete(slotFilterFile);
                Console.Error.WriteLine("Old slot filter file deleted as slot filters are disabled, keeping it might cause data loss when they are turned back on.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("Old slot filter file " + slotFilterFile + " could not be deleted. If you turn on slot filters later you might lose data from your datastore. Please delete it manually.");
            }
        }

        if ((flags & FLAG_DIRTY) != 0) Console.Error.WriteLine("Datastore(" + name + ") is dirty.");
        flags |= FLAG_DIRTY; // dirty until FlushAndClose()
        WriteConfigFile();

        callback.SetStore(this);
        shutdownHook.AddEarlyJob(Close, "Shutdown salted hash store");

        cleanerThread = new Cleaner(this);
        cleanerStatusUserAlert = new CleanerStatusUserAlert(this, cleanerThread);

        // Finish all resizing before continuing.
        if (resizeOnStart && prevStoreSize != 0 && Monitor.TryEnter(cleanerGlobalLock))
        {
            Console.WriteLine("Resizing datastore (" + name + ")");
            try
            {
                cleanerThread.ResizeStore(prevStoreSize, false);
            }
            finally
            {
                Monitor.Exit(cleanerGlobalLock);
            }
            WriteConfigFile();
        }

        if (!slotFilterDisabled && slotFilter!.IsNew() && !newStore)
        {
            flags |= FLAG_REBUILD_BLOOM;
            Console.WriteLine("Rebuilding slot filter because new");
        }
        else if ((flags & FLAG_REBUILD_BLOOM) != 0)
        {
            Console.WriteLine("Slot filter still needs rebuilding");
        }
    }

    private bool started;

    /// <summary>
    /// Completes the start if it is quick, or if longStart is true. Otherwise returns true (the
    /// caller should start again with longStart later). Doesn't start twice.
    /// </summary>
    public bool Start(ITicker? ticker, bool longStart)
    {
        if (started) return true;
        if (!slotFilterDisabled && ticker != null) slotFilter!.Start(ticker);
        long curStoreFileSize = hdRAF.Length;
        long curMetaFileSize = metaRAF.Length;
        // While shrinking or growing, the file size should be between the old and new sizes; if not, pad it.
        long smallerSize = storeSize;
        if (prevStoreSize < storeSize && prevStoreSize > 0) smallerSize = prevStoreSize;
        if (smallerSize * (headerBlockLength + dataBlockLength + hdPadding) > curStoreFileSize || smallerSize * Entry.METADATA_LENGTH > curMetaFileSize)
        {
            // Pad it up to the minimum size before proceeding.
            if (!longStart) return true;
            SetStoreFileSize(storeSize);
            curStoreFileSize = hdRAF.Length;
            curMetaFileSize = metaRAF.Length;
        }
        // Otherwise the Cleaner completes the resize, but storeFileOffsetReady must still be set.
        storeFileOffsetReady = Math.Min(curStoreFileSize / (headerBlockLength + dataBlockLength + hdPadding), curMetaFileSize / Entry.METADATA_LENGTH);
        if (ticker == null) cleanerThread.Start();
        else ticker.QueueTimedJob(new FastRunnable(cleanerThread.Start), "Start cleaner thread", 0, true, false);
        started = true;
        return false;
    }

    private bool EnterConfigReadLock(out bool shuttingDown)
    {
        shuttingDown = false;
        int retry = 0;
        while (!configLock.TryEnterReadLock(2000))
        {
            if (shutdown)
            {
                shuttingDown = true;
                return false;
            }
            if (retry++ > 10) throw new IOException("lock timeout (20s)");
        }
        return true;
    }

    public T? Fetch(byte[] routingKey, byte[]? fullKey, bool dontPromote, bool canReadClientCache, bool canReadSlashdotCache, bool ignoreOldBlocks, BlockMetadata? meta)
    {
        if (logMINOR) Logger.Minor(this, "Fetch " + HexUtil.BytesToHex(routingKey) + " for " + callback);
        if (!EnterConfigReadLock(out _)) return null;
        try
        {
            byte[] digestedKey = cipherManager!.GetDigestedKey(routingKey);
            SortedDictionary<long, object>? lockMap = LockDigestedKey(digestedKey, true);
            if (lockMap == null)
            {
                if (logDEBUG) Logger.Debug(this, "cannot lock key: " + HexUtil.BytesToHex(routingKey) + ", shutting down?");
                return null;
            }
            try
            {
                Entry? entry = ProbeEntry(digestedKey, routingKey, true);
                if (entry == null)
                {
                    Interlocked.Increment(ref misses);
                    return null;
                }
                if ((entry.flag & Entry.ENTRY_NEW_BLOCK) == 0)
                {
                    if (ignoreOldBlocks)
                    {
                        Logger.Normal(this, "Ignoring old block");
                        return null;
                    }
                    meta?.SetOldBlock();
                }
                try
                {
                    T? block = entry.GetStorableBlock(routingKey, fullKey, canReadClientCache, canReadSlashdotCache, meta, null);
                    if (block == null)
                    {
                        Interlocked.Increment(ref misses);
                        return null;
                    }
                    Interlocked.Increment(ref hits);
                    return block;
                }
                catch (KeyVerifyException e)
                {
                    Logger.Minor(this, "key verification exception", e);
                    Interlocked.Increment(ref misses);
                    return null;
                }
            }
            finally
            {
                UnlockDigestedKey(digestedKey, true, lockMap);
            }
        }
        finally
        {
            configLock.ExitReadLock();
        }
    }

    /// <summary>Finds an entry by routing key (doesn't lock it).</summary>
    private Entry? ProbeEntry(byte[] digestedKey, byte[] routingKey, bool withData)
    {
        Entry? entry = ProbeEntry0(digestedKey, routingKey, storeSize, withData);
        if (entry == null && prevStoreSize != 0) entry = ProbeEntry0(digestedKey, routingKey, prevStoreSize, withData);
        return entry;
    }

    private Entry? ProbeEntry0(byte[] digestedKey, byte[] routingKey, long probeStoreSize, bool withData)
    {
        long[] offset = GetOffsetFromDigestedKey(digestedKey, probeStoreSize);
        for (int i = 0; i < offset.Length; i++)
        {
            if (logDEBUG) Logger.Debug(this, "probing for i=" + i + ", offset=" + offset[i]);
            try
            {
                if (storeFileOffsetReady == -1 || offset[i] < storeFileOffsetReady)
                {
                    Entry? entry = ReadEntry(offset[i], digestedKey, routingKey, withData);
                    if (entry != null) return entry;
                }
            }
            catch (EOFException e)
            {
                if (prevStoreSize == 0) Logger.Error(this, "EOFException on probeEntry", e); // may occur on store shrinking
            }
        }
        return null;
    }

    public void Put(T block, byte[] data, byte[] header, bool overwrite, bool isOldBlock) => Put(block, data, header, overwrite, isOldBlock, false);

    /// <summary>Stores a block; returns false if it was not stored (already there, or no room in the wrong store).</summary>
    public bool Put(T block, byte[] data, byte[] header, bool overwrite, bool isOldBlock, bool wrongStore)
    {
        byte[] routingKey = block.GetRoutingKey();
        byte[] fullKey = block.GetFullKey();
        if (logMINOR) Logger.Minor(this, "Putting " + HexUtil.BytesToHex(routingKey) + " (" + name + ")");
        if (!EnterConfigReadLock(out _)) return true;
        try
        {
            byte[] digestedKey = cipherManager!.GetDigestedKey(routingKey);
            SortedDictionary<long, object>? lockMap = LockDigestedKey(digestedKey, false);
            if (lockMap == null)
            {
                if (logDEBUG) Logger.Debug(this, "cannot lock key: " + HexUtil.BytesToHex(routingKey) + ", shutting down?");
                return false;
            }
            try
            {
                // Lazy loading: this may lose data if digested routing keys collide but collisionPossible
                // is false. Very rare, as the digest is a SHA-256 hash.
                Entry? oldEntry = ProbeEntry(digestedKey, routingKey, false);
                if (oldEntry != null && !oldEntry.IsFree())
                {
                    long oldOffset = oldEntry.curOffset;
                    try
                    {
                        if (!collisionPossible)
                        {
                            if ((oldEntry.flag & Entry.ENTRY_NEW_BLOCK) == 0 && !isOldBlock)
                            {
                                oldEntry = ReadEntry(oldEntry.curOffset, digestedKey, routingKey, true)!;
                                // Currently flagged as an old block
                                oldEntry.flag |= Entry.ENTRY_NEW_BLOCK;
                                if (logMINOR) Logger.Minor(this, "Setting old block to new block");
                                oldEntry.storeSize = storeSize;
                                WriteEntry(oldEntry, digestedKey, oldOffset);
                            }
                            return true;
                        }
                        oldEntry.SetHD(ReadHD(oldOffset)); // read from disk
                        T? oldBlock = oldEntry.GetStorableBlock(routingKey, fullKey, false, false, null, block is SSKBlock ssk ? ssk.GetPubKey() : null);
                        if (block.Equals(oldBlock))
                        {
                            if (logDEBUG) Logger.Debug(this, "Block already stored");
                            if ((oldEntry.flag & Entry.ENTRY_NEW_BLOCK) == 0 && !isOldBlock)
                            {
                                oldEntry.flag |= Entry.ENTRY_NEW_BLOCK;
                                if (logMINOR) Logger.Minor(this, "Setting old block to new block");
                                oldEntry.storeSize = storeSize;
                                WriteEntry(oldEntry, digestedKey, oldOffset);
                            }
                            return false; // already in store
                        }
                        if (!overwrite) throw new KeyCollisionException();
                    }
                    catch (KeyVerifyException)
                    {
                        // ignore
                    }
                    // Overwrite old offset with same key
                    var entry0 = new Entry(this, routingKey, header, data, !isOldBlock, wrongStore);
                    WriteEntry(entry0, digestedKey, oldOffset);
                    if (oldEntry.generation != generation) Interlocked.Increment(ref keyCount);
                    return true;
                }

                var entry = new Entry(this, routingKey, header, data, !isOldBlock, wrongStore);
                long[] offset = entry.GetOffset();
                int firstWrongStoreIndex = -1;
                int wrongStoreCount = 0;
                for (int i = 0; i < offset.Length; i++)
                {
                    if (offset[i] < storeFileOffsetReady)
                    {
                        long flag = GetFlag(offset[i], false);
                        if ((flag & Entry.ENTRY_FLAG_OCCUPIED) == 0)
                        {
                            // write to free block
                            if (logDEBUG) Logger.Debug(this, "probing, write to i=" + i + ", offset=" + offset[i]);
                            WriteEntry(entry, digestedKey, offset[i]);
                            Interlocked.Increment(ref keyCount);
                            OnWrite();
                            return true;
                        }
                        if ((flag & Entry.ENTRY_WRONG_STORE) == Entry.ENTRY_WRONG_STORE)
                        {
                            if (wrongStoreCount == 0) firstWrongStoreIndex = i;
                            wrongStoreCount++;
                        }
                    }
                }

                if (!wrongStore && altStore != null)
                {
                    if (altStore.Put(block, data, header, overwrite, isOldBlock, true))
                    {
                        if (logMINOR) Logger.Minor(this, "Successfully wrote block to wrong store " + altStore + " on " + this);
                        return true;
                    }
                    if (logMINOR) Logger.Minor(this, "Writing to wrong store " + altStore + " on " + this + " failed");
                }

                // There are no free slots for this entry, so some slot must be overwritten.
                int indexToOverwrite;
                if (wrongStore)
                {
                    // Distribute overwrites evenly between the right store and the wrong store.
                    int a = OPTION_MAX_PROBE;
                    int b = wrongStoreCount;
                    if (random.NextInt(a + b) < b) indexToOverwrite = firstWrongStoreIndex; // in the wrong store
                    else return false; // force it into the right store
                }
                else
                {
                    // By default, overwrite offset[0] when not writing to the wrong store.
                    indexToOverwrite = 0;
                }
                if (logDEBUG) Logger.Debug(this, "collision, write to i=" + indexToOverwrite + ", offset=" + offset[indexToOverwrite]);
                oldEntry = ReadEntry(offset[indexToOverwrite], null, null, false)!;
                WriteEntry(entry, digestedKey, offset[indexToOverwrite]);
                if (oldEntry.generation != generation) Interlocked.Increment(ref keyCount);
                OnWrite();
                return true;
            }
            finally
            {
                UnlockDigestedKey(digestedKey, false, lockMap);
            }
        }
        finally
        {
            configLock.ExitReadLock();
        }
    }

    private bool OnWrite() => Interlocked.Increment(ref writes) % (storeSize * 2) == 0;

    // ------------- Entry I/O
    private string metaFile = null!;
    private FileStream metaRAF = null!;
    private string hdFile = null!;
    private FileStream hdRAF = null!;
    private readonly int hdPadding;

    /// <summary>
    /// A slot. Metadata block (0x80 bytes): 0x00 digested routing key (32), 0x20 data encrypt IV
    /// (16), 0x30 flag (8), 0x38 store size (8), 0x40 plain routing key (32, only with
    /// ENTRY_FLAG_PLAINKEY), 0x60 generation (4), rest reserved. Big-endian, as in Java.
    /// </summary>
    internal sealed class Entry : ISaltedEntry
    {
        /// <summary>Flag for occupied space</summary>
        internal const long ENTRY_FLAG_OCCUPIED = 0x00000001L;
        /// <summary>Flag for plain key available</summary>
        internal const long ENTRY_FLAG_PLAINKEY = 0x00000002L;
        /// <summary>Flag for a block added after we stopped caching local (and high htl) requests</summary>
        internal const long ENTRY_NEW_BLOCK = 0x00000004L;
        /// <summary>Flag set if the block was stored in the wrong datastore i.e. store instead of cache</summary>
        internal const long ENTRY_WRONG_STORE = 0x00000008L;

        /// <summary>Control block length</summary>
        internal const int METADATA_LENGTH = 0x80;

        private readonly SaltedHashFreenetStore<T> s;
        internal byte[]? plainRoutingKey;
        internal byte[]? digestedRoutingKey;
        internal byte[]? dataEncryptIV;
        internal long flag;
        internal long storeSize;
        internal int generation;
        internal byte[]? header;
        internal byte[]? data;
        internal bool isEncrypted;
        internal long curOffset = -1;

        bool ISaltedEntry.IsEncrypted { get => isEncrypted; set => isEncrypted = value; }
        byte[]? ISaltedEntry.DataEncryptIV { get => dataEncryptIV; set => dataEncryptIV = value; }
        byte[]? ISaltedEntry.PlainRoutingKey { get => plainRoutingKey; set => plainRoutingKey = value; }
        byte[]? ISaltedEntry.DigestedRoutingKey => digestedRoutingKey;
        byte[]? ISaltedEntry.Header => header;
        byte[]? ISaltedEntry.Data => data;

        internal Entry(SaltedHashFreenetStore<T> s)
        {
            this.s = s;
        }

        internal Entry(SaltedHashFreenetStore<T> s, ReadOnlySpan<byte> meta, byte[]? hdBuf) : this(s)
        {
            System.Diagnostics.Debug.Assert(meta.Length == METADATA_LENGTH);
            digestedRoutingKey = meta.Slice(0, 0x20).ToArray();
            dataEncryptIV = meta.Slice(0x20, 0x10).ToArray();
            flag = BinaryPrimitives.ReadInt64BigEndian(meta.Slice(0x30));
            storeSize = BinaryPrimitives.ReadInt64BigEndian(meta.Slice(0x38));
            if ((flag & ENTRY_FLAG_PLAINKEY) != 0) plainRoutingKey = meta.Slice(0x40, 0x20).ToArray();
            generation = BinaryPrimitives.ReadInt32BigEndian(meta.Slice(0x60));
            isEncrypted = true;
            if (hdBuf != null) SetHD(hdBuf);
        }

        /// <summary>Sets the header and data after construction.</summary>
        internal void SetHD(byte[] hdBuf)
        {
            System.Diagnostics.Debug.Assert(hdBuf.Length == s.headerBlockLength + s.dataBlockLength + s.hdPadding);
            System.Diagnostics.Debug.Assert(isEncrypted);
            header = hdBuf.AsSpan(0, s.headerBlockLength).ToArray();
            data = hdBuf.AsSpan(s.headerBlockLength, s.dataBlockLength).ToArray();
        }

        /// <summary>A new entry.</summary>
        internal Entry(SaltedHashFreenetStore<T> s, byte[] plainRoutingKey, byte[] header, byte[] data, bool newBlock, bool wrongStore) : this(s)
        {
            this.plainRoutingKey = plainRoutingKey;
            flag = ENTRY_FLAG_OCCUPIED;
            if (newBlock) flag |= ENTRY_NEW_BLOCK;
            if (wrongStore) flag |= ENTRY_WRONG_STORE;
            storeSize = s.storeSize;
            generation = s.generation;
            // Copies, because Encrypt()/Decrypt() work in place.
            this.header = Java.ArraysCopyOf(header, s.headerBlockLength);
            this.data = Java.ArraysCopyOf(data, s.dataBlockLength);
            if (OPTION_SAVE_PLAINKEY) flag |= ENTRY_FLAG_PLAINKEY;
            isEncrypted = false;
        }

        internal byte[] ToMetaDataBuffer()
        {
            byte[] outBuf = new byte[METADATA_LENGTH];
            s.cipherManager!.Encrypt(this, s.random);
            GetDigestedRoutingKey()!.CopyTo(outBuf, 0);
            dataEncryptIV!.CopyTo(outBuf, 0x20);
            BinaryPrimitives.WriteInt64BigEndian(outBuf.AsSpan(0x30), flag);
            BinaryPrimitives.WriteInt64BigEndian(outBuf.AsSpan(0x38), storeSize);
            if ((flag & ENTRY_FLAG_PLAINKEY) != 0 && plainRoutingKey != null) plainRoutingKey.CopyTo(outBuf, 0x40);
            BinaryPrimitives.WriteInt32BigEndian(outBuf.AsSpan(0x60), generation);
            return outBuf;
        }

        internal byte[]? ToHDBuffer()
        {
            // Must have been encrypted, to have the IV in the metadata.
            System.Diagnostics.Debug.Assert(isEncrypted);
            if (header == null || data == null) return null;
            byte[] outBuf = new byte[s.headerBlockLength + s.dataBlockLength + s.hdPadding];
            header.CopyTo(outBuf, 0);
            data.CopyTo(outBuf, s.headerBlockLength);
            return outBuf;
        }

        internal T? GetStorableBlock(byte[] routingKey, byte[]? fullKey, bool canReadClientCache, bool canReadSlashdotCache, BlockMetadata? meta, DSAPublicKey? knownKey)
        {
            if (IsFree() || header == null || data == null) return null; // this is a free block
            if (!s.cipherManager!.Decrypt(this, routingKey)) return null;
            T block = s.callback.Construct(data, header, routingKey, fullKey, canReadClientCache, canReadSlashdotCache, meta, knownKey);
            // Can't recover from a wrong routing key, as Decrypt() depends on it.
            if (!block.GetRoutingKey().AsSpan().SequenceEqual(routingKey)) return null;
            return block;
        }

        internal long[] GetOffset() => digestedRoutingKey != null
            ? s.GetOffsetFromDigestedKey(digestedRoutingKey, storeSize)
            : s.GetOffsetFromPlainKey(plainRoutingKey!, storeSize);

        internal bool IsFree() => (flag & ENTRY_FLAG_OCCUPIED) == 0;

        public byte[]? GetDigestedRoutingKey()
        {
            if (digestedRoutingKey == null)
            {
                if (plainRoutingKey == null) return null;
                digestedRoutingKey = s.cipherManager!.GetDigestedKey(plainRoutingKey);
            }
            return digestedRoutingKey;
        }

        internal static int GetSlotFilterEntry(byte[] digestedRoutingKey, long flags)
        {
            int value = (digestedRoutingKey[2] & 0xFF) + ((digestedRoutingKey[1] & 0xFF) << 8) + ((digestedRoutingKey[0] & 0xFF) << 16);
            value |= SLOT_CHECKED;
            if ((flags & ENTRY_FLAG_OCCUPIED) != 0) value |= SLOT_OCCUPIED;
            if ((flags & ENTRY_NEW_BLOCK) != 0) value |= SLOT_NEW_BLOCK;
            if ((flags & ENTRY_WRONG_STORE) != 0) value |= SLOT_WRONG_STORE;
            return value;
        }

        internal int GetSlotFilterEntry() => GetSlotFilterEntry(GetDigestedRoutingKey()!, flag);
    }

    public bool SlotCacheLikelyMatch(int value, byte[] digestedRoutingKey)
    {
        if ((value & SLOT_CHECKED) == 0) return false;
        if ((value & SLOT_OCCUPIED) == 0) return false;
        int wanted = (digestedRoutingKey[2] & 0xFF) + ((digestedRoutingKey[1] & 0xFF) << 8) + ((digestedRoutingKey[0] & 0xFF) << 16);
        return wanted == (value & 0xFFFFFF);
    }

    private static long TranslateSlotFlagsToEntryFlags(int cache)
    {
        long ret = 0;
        if ((cache & SLOT_OCCUPIED) != 0) ret |= Entry.ENTRY_FLAG_OCCUPIED;
        if ((cache & SLOT_NEW_BLOCK) != 0) ret |= Entry.ENTRY_NEW_BLOCK;
        if ((cache & SLOT_WRONG_STORE) != 0) ret |= Entry.ENTRY_WRONG_STORE;
        return ret;
    }

    private static bool SlotCacheIsFree(int value) => (value & SLOT_OCCUPIED) == 0;

    private long storeFileOffsetReady = -1;

    /// <summary>Opens (and locks) the store files; true if this is a new datastore.</summary>
    private bool OpenStoreFiles(string dir, string storeName)
    {
        metaFile = Path.Combine(dir, storeName + ".metadata");
        hdFile = Path.Combine(dir, storeName + ".hd");
        bool newStore = !System.IO.File.Exists(metaFile) || !System.IO.File.Exists(hdFile);
        // FileShare.None: an exclusive lock, like Java's FileChannel.lock().
        try
        {
            metaRAF = new FileStream(metaFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.RandomAccess);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException("Could not aquire lock for file " + metaFile, ex);
        }
        try
        {
            hdRAF = new FileStream(hdFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.RandomAccess);
        }
        catch (IOException ex)
        {
            metaRAF.Dispose();
            throw new InvalidOperationException("Could not aquire lock for file " + hdFile, ex);
        }
        return newStore;
    }

    private static void ReadFullyAt(FileStream fs, byte[] buf, long pos)
    {
        int done = 0;
        while (done < buf.Length)
        {
            int n = RandomAccess.Read(fs.SafeFileHandle, buf.AsSpan(done), pos + done);
            if (n <= 0) throw new EOFException();
            done += n;
        }
    }

    /// <summary>
    /// Reads an entry. The caller holds the locks. Returns null only if routingKey is not null and
    /// doesn't match the entry.
    /// </summary>
    private Entry? ReadEntry(long offset, byte[]? digestedRoutingKey, byte[]? routingKey, bool withData)
    {
        if (offset >= int.MaxValue) throw new ArgumentException();
        int cache = 0;
        bool validCache = false;
        bool likelyMatch = false;
        if (digestedRoutingKey != null && !slotFilterDisabled)
        {
            cache = slotFilter!.Get((int)offset);
            validCache = (cache & SLOT_CHECKED) != 0;
            likelyMatch = SlotCacheLikelyMatch(cache, digestedRoutingKey);
            if (USE_SLOT_FILTER && validCache && !likelyMatch) return null;
        }
        if (validCache && logMINOR) Logger.Minor(this, likelyMatch ? "Likely match" : "Unlikely match");
        byte[] mbf = new byte[Entry.METADATA_LENGTH];
        try
        {
            ReadFullyAt(metaRAF, mbf, Entry.METADATA_LENGTH * offset);
        }
        catch (EOFException)
        {
            Logger.Error(this, "Failed to access offset " + offset, new Exception("error"));
            throw;
        }
        var entry = new Entry(this, mbf, null) { curOffset = offset };
        byte[]? slotDigestedRoutingKey = entry.digestedRoutingKey;
        int trueCache = entry.GetSlotFilterEntry();
        if (trueCache != cache && !slotFilterDisabled)
        {
            if (validCache) Logger.Error(this, "Slot cache has changed for slot " + offset + " from " + cache + " to " + trueCache);
            slotFilter!.Put((int)offset, trueCache);
        }
        if (routingKey != null)
        {
            if (entry.IsFree())
            {
                if (validCache && !likelyMatch && !SlotCacheIsFree(cache))
                {
                    Logger.Error(this, "Slot falsely identified as non-free on slot " + offset + " cache was " + cache);
                    Interlocked.Increment(ref bloomFalsePos);
                }
                else if (logMINOR && validCache && !likelyMatch && SlotCacheIsFree(cache))
                {
                    Logger.Minor(this, "True negative!");
                }
                return null;
            }
            if (!digestedRoutingKey.AsSpan().SequenceEqual(slotDigestedRoutingKey))
            {
                if (validCache && likelyMatch)
                {
                    Logger.Normal(this, "False positive from slot cache on slot " + offset + " cache was " + cache);
                    Interlocked.Increment(ref bloomFalsePos);
                }
                else if (logMINOR && validCache && !likelyMatch)
                {
                    Logger.Minor(this, "True negative!");
                }
                return null;
            }
            if (validCache && !likelyMatch)
            {
                Logger.Error(this, "False NEGATIVE from slot cache on slot " + offset + " cache was " + cache);
                Interlocked.Increment(ref bloomFalsePos);
            }
            if (withData)
            {
                entry.SetHD(ReadHD(offset));
                bool decrypted = cipherManager!.Decrypt(entry, routingKey);
                if (!decrypted)
                {
                    if (logMINOR && validCache && likelyMatch) Logger.Minor(this, "True positive but decrypt failed on slot " + offset + " cache was " + cache);
                    return null;
                }
                if (logMINOR && validCache && likelyMatch) Logger.Minor(this, "True positive!");
            }
        }
        return entry;
    }

    /// <summary>Reads header + data from disk.</summary>
    private byte[] ReadHD(long offset)
    {
        byte[] buf = new byte[headerBlockLength + dataBlockLength + hdPadding];
        ReadFullyAt(hdRAF, buf, (long)(headerBlockLength + dataBlockLength + hdPadding) * offset);
        return buf;
    }

    /// <summary>The flags for a slot, from the slot filter if possible (which doesn't hold ENTRY_FLAG_PLAINKEY).</summary>
    private long GetFlag(long offset, bool forceReadEntry)
    {
        if (!forceReadEntry && !slotFilterDisabled && USE_SLOT_FILTER)
        {
            int cache = slotFilter!.Get((int)offset);
            if ((cache & SLOT_CHECKED) != 0) return TranslateSlotFlagsToEntryFlags(cache);
        }
        return ReadEntry(offset, null, null, false)!.flag;
    }

    private bool IsFree(long offset)
    {
        if (!slotFilterDisabled && USE_SLOT_FILTER)
        {
            int cache = slotFilter!.Get((int)offset);
            if ((cache & SLOT_CHECKED) != 0) return SlotCacheIsFree(cache);
        }
        return ReadEntry(offset, null, null, false)!.IsFree();
    }

    private byte[]? GetDigestedKeyFromOffset(long offset) => ReadEntry(offset, null, null, false)!.GetDigestedRoutingKey();

    /// <summary>Writes an entry. The caller holds the locks and has updated the entry's store size.</summary>
    private void WriteEntry(Entry entry, byte[] digestedRoutingKey, long offset)
    {
        if (offset >= int.MaxValue) throw new ArgumentException();
        if (!slotFilterDisabled) slotFilter!.Put((int)offset, Entry.GetSlotFilterEntry(digestedRoutingKey, entry.flag));
        cipherManager!.Encrypt(entry, random);
        RandomAccess.Write(metaRAF.SafeFileHandle, entry.ToMetaDataBuffer(), Entry.METADATA_LENGTH * offset);
        byte[]? bf = entry.ToHDBuffer();
        if (bf != null) RandomAccess.Write(hdRAF.SafeFileHandle, bf, (long)(headerBlockLength + dataBlockLength + hdPadding) * offset);
        entry.curOffset = offset;
    }

    private void FlushAndClose(bool abort)
    {
        Logger.Normal(this, "Flush and closing this store: " + name);
        try
        {
            metaRAF.Flush(true);
            metaRAF.Dispose();
        }
        catch (Exception e)
        {
            Logger.Error(this, "error flusing store", e);
        }
        try
        {
            hdRAF.Flush(true);
            hdRAF.Dispose();
        }
        catch (Exception e)
        {
            Logger.Error(this, "error flusing store", e);
        }
        if (!slotFilterDisabled)
        {
            if (!abort) slotFilter!.Shutdown();
            else slotFilter!.Abort();
        }
    }

    public void SetPreallocate(bool preallocate) => this.preallocate = preallocate;

    /// <summary>Changes the size of the store files.</summary>
    private void SetStoreFileSize(long storeMaxEntries)
    {
        try
        {
            long oldMetaLen = metaRAF.Length;
            long currentHdLen = hdRAF.Length;
            long newMetaLen = Entry.METADATA_LENGTH * storeMaxEntries;
            long newHdLen = (headerBlockLength + dataBlockLength + hdPadding) * storeMaxEntries;
            if (preallocate)
            {
                using var keepalive = new WrapperKeepalive();
                keepalive.Start();
                if (oldMetaLen < newMetaLen) Fallocate.Execute(metaRAF, oldMetaLen, newMetaLen);
                if (currentHdLen < newHdLen) Fallocate.Execute(hdRAF, currentHdLen, newHdLen);
            }
            storeFileOffsetReady = 1 + storeMaxEntries;
            metaRAF.SetLength(newMetaLen);
            hdRAF.SetLength(newHdLen);
        }
        catch (IOException e)
        {
            Logger.Error(this, "error resizing store file", e);
        }
    }

    // ------------- Configuration
    /// <summary>
    /// The config file (big-endian): 0x00 salt (16; encrypted with the master key for the client
    /// cache), 0x10 store size, prevStoreSize, 0x20 estimated key count, generation, flags,
    /// 0x30 bloom K (unused), reserved, 0x40 writes, hits, 0x50 misses, bloomFalsePos.
    /// </summary>
    private readonly string configFile;

    /// <summary>Loads the config file; true if this is a new datastore.</summary>
    private bool LoadConfigFile(byte[]? masterKey)
    {
        System.Diagnostics.Debug.Assert(cipherManager == null); // never load the configuration twice
        if (!System.IO.File.Exists(configFile))
        {
            byte[] newsalt = new byte[0x10];
            random.NextBytes(newsalt);
            byte[] diskSalt = newsalt;
            if (masterKey != null)
            {
                var cipher = new Rijndael(256, 128);
                cipher.Initialize(masterKey);
                diskSalt = new byte[0x10];
                cipher.Encipher(newsalt, diskSalt);
                if (logDEBUG) Logger.Debug(this, "Encrypting with " + HexUtil.BytesToHex(newsalt) + " from " + HexUtil.BytesToHex(diskSalt));
            }
            cipherManager = new CipherManager(newsalt, diskSalt);
            WriteConfigFile();
            return true;
        }
        try
        {
            using var fs = new FileStream(configFile, FileMode.Open, FileAccess.Read);
            var raf = new DataInputStream(fs);
            byte[] salt = new byte[0x10];
            raf.ReadFully(salt);
            byte[] diskSalt = salt;
            if (masterKey != null)
            {
                var cipher = new Rijndael(256, 128);
                cipher.Initialize(masterKey);
                salt = new byte[0x10];
                cipher.Decipher(diskSalt, salt);
                if (logDEBUG) Logger.Debug(this, "Encrypting (new) with " + HexUtil.BytesToHex(salt) + " from " + HexUtil.BytesToHex(diskSalt));
            }
            cipherManager = new CipherManager(salt, diskSalt);
            storeSize = raf.ReadLong();
            if (storeSize <= 0) throw new IOException("Bogus datastore size");
            prevStoreSize = raf.ReadLong();
            keyCount = raf.ReadLong();
            generation = raf.ReadInt();
            flags = raf.ReadInt();
            // FIXME do this consistently; not critical, as a few wrong blocks are handled.
            if ((flags & FLAG_DIRTY) != 0 && ResizablePersistentIntBuffer.GetPersistenceTime() != -1) flags |= FLAG_REBUILD_BLOOM;
            try
            {
                raf.ReadInt(); // bloomFilterK
                raf.ReadInt(); // reserved
                raf.ReadLong(); // reserved
                long w = raf.ReadLong();
                writes = w;
                initialWrites = w;
                Logger.Normal(this, "Set writes to saved value " + w);
                hits = raf.ReadLong();
                initialHits = hits;
                misses = raf.ReadLong();
                initialMisses = misses;
                bloomFalsePos = raf.ReadLong();
                initialBloomFalsePos = bloomFalsePos;
            }
            catch (EOFException)
            {
                // Ignore, back compatibility.
            }
            return false;
        }
        catch (IOException e)
        {
            // Corrupted? Delete it and try again.
            Logger.Error(this, "config file corrupted, trying to create a new store: " + name, e);
            Console.Error.WriteLine("config file corrupted, trying to create a new store: " + name);
            cipherManager = null;
            try
            {
                System.IO.File.Delete(configFile);
                System.IO.File.Delete(Path.Combine(baseDir, name + ".metadata"));
                return LoadConfigFile(masterKey);
            }
            catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException)
            {
                Logger.Error(this, "can't delete config file, please delete the store manually: " + name, e);
                Console.Error.WriteLine("can't delete config file, please delete the store manually: " + name);
                throw e;
            }
        }
    }

    /// <summary>Writes the config file (via a temporary file).</summary>
    private void WriteConfigFile()
    {
        configLock.EnterWriteLock();
        try
        {
            string tempConfig = configFile + ".tmp";
            using (var fs = new FileStream(tempConfig, FileMode.Create, FileAccess.Write))
            {
                var raf = new DataOutputStream(fs);
                raf.Write(cipherManager!.GetDiskSalt());
                raf.WriteLong(storeSize);
                raf.WriteLong(prevStoreSize);
                raf.WriteLong(Interlocked.Read(ref keyCount));
                raf.WriteInt(generation);
                raf.WriteInt(flags);
                raf.WriteInt(0); // bloomFilterK
                raf.WriteInt(0);
                raf.WriteLong(0);
                raf.WriteLong(Interlocked.Read(ref writes));
                raf.WriteLong(Interlocked.Read(ref hits));
                raf.WriteLong(Interlocked.Read(ref misses));
                raf.WriteLong(Interlocked.Read(ref bloomFalsePos));
                raf.Flush();
                fs.Flush(true);
            }
            FileUtil.MoveTo(tempConfig, configFile);
        }
        catch (Exception ioe) when (ioe is IOException or UnauthorizedAccessException)
        {
            Logger.Error(this, "error writing config file for " + name, ioe);
        }
        finally
        {
            configLock.ExitWriteLock();
        }
    }

    // ------------- Store resizing
    private long prevStoreSize;
    /// <summary>Local to this datastore.</summary>
    private readonly object cleanerLock = new();
    /// <summary>Global across all datastores (whatever their block type).</summary>
    private static readonly object cleanerGlobalLock = SaltedHashFreenetStore.CleanerGlobalLock;
    private readonly Cleaner cleanerThread;
    private readonly CleanerStatusUserAlert? cleanerStatusUserAlert;

    private readonly Entry NOT_MODIFIED;

    private interface IBatchProcessor
    {
        void Init();

        /// <summary>Called after reading RESIZE_MEMORY_ENTRIES entries; false to abort.</summary>
        bool Batch(long entriesLeft);

        /// <summary>Called on abort (e.g. node shutdown).</summary>
        void Abort();

        void Finish();

        /// <summary>Null to free the entry, NOT_MODIFIED to keep the old entry.</summary>
        Entry? Process(Entry entry);

        /// <summary>Does this processor want to see free entries?</summary>
        bool WantFreeEntries();
    }

    private sealed class Cleaner
    {
        /// <summary>How often the cleaner runs.</summary>
        private const int CLEANER_PERIOD = 5 * 60 * 1000; // 5 minutes
        internal const int RESIZE_MEMORY_ENTRIES = 128; // temporary memory store size (in # of entries)

        private readonly SaltedHashFreenetStore<T> s;
        private readonly Thread thread;
        internal volatile bool isRebuilding;
        internal volatile bool isResizing;
        internal long entriesLeft;
        internal long entriesTotal;
        private int startedFlag;

        public Cleaner(SaltedHashFreenetStore<T> s)
        {
            this.s = s;
            thread = new Thread(Run) { IsBackground = true, Name = "Store-" + s.name + "-Cleaner", Priority = ThreadPriority.Lowest };
        }

        public void Start()
        {
            if (Interlocked.Exchange(ref startedFlag, 1) == 0) thread.Start();
        }

        public void Interrupt()
        {
            if (startedFlag == 1) thread.Interrupt();
        }

        private void Run()
        {
            try
            {
                RealRun();
            }
            catch (ThreadInterruptedException)
            {
                // Shutting down
            }
            catch (Exception e)
            {
                Logger.Error(this, "Caught " + e + " in store cleaner", e);
            }
        }

        private void RealRun()
        {
            if (!SaltedHashFreenetStore.NO_CLEANER_SLEEP)
            {
                try
                {
                    Thread.Sleep((int)(CLEANER_PERIOD / 2 + CLEANER_PERIOD * s.random.NextDouble()));
                }
                catch (ThreadInterruptedException) { }
            }
            if (s.shutdown) return;
            while (!s.shutdown)
            {
                lock (s.cleanerLock)
                {
                    long _prevStoreSize;
                    s.configLock.EnterReadLock();
                    try
                    {
                        _prevStoreSize = s.prevStoreSize;
                    }
                    finally
                    {
                        s.configLock.ExitReadLock();
                    }
                    if (_prevStoreSize != 0 && Monitor.TryEnter(cleanerGlobalLock))
                    {
                        try
                        {
                            isResizing = true;
                            ResizeStore(_prevStoreSize, true);
                        }
                        finally
                        {
                            isResizing = false;
                            Monitor.Exit(cleanerGlobalLock);
                        }
                    }
                    bool _rebuildBloom;
                    s.configLock.EnterReadLock();
                    try
                    {
                        _rebuildBloom = (s.flags & FLAG_REBUILD_BLOOM) != 0;
                    }
                    finally
                    {
                        s.configLock.ExitReadLock();
                    }
                    if (_rebuildBloom && s.prevStoreSize == 0 && Monitor.TryEnter(cleanerGlobalLock))
                    {
                        try
                        {
                            isRebuilding = true;
                            RebuildBloom(false);
                        }
                        finally
                        {
                            isRebuilding = false;
                            Monitor.Exit(cleanerGlobalLock);
                        }
                    }
                    s.WriteConfigFile();
                    if (s.shutdown) return;
                    try
                    {
                        Monitor.Wait(s.cleanerLock, CLEANER_PERIOD);
                    }
                    catch (ThreadInterruptedException e)
                    {
                        Logger.Debug(this, "interrupted", e);
                    }
                }
            }
        }

        /// <summary>Moves old entries to their new locations and resizes the store.</summary>
        internal void ResizeStore(long _prevStoreSize, bool sleep)
        {
            Logger.Normal(this, "Starting datastore resize");
            Console.WriteLine("Resizing datastore " + s.name);
            BatchProcessEntries(new ResizeProcessor(this, _prevStoreSize), _prevStoreSize, true, sleep);
        }

        private sealed class ResizeProcessor(Cleaner c, long _prevStoreSize) : IBatchProcessor
        {
            private readonly SaltedHashFreenetStore<T> s = c.s;
            private readonly LinkedList<Entry> oldEntryList = new();
            private int i;

            public void Init()
            {
                if (s.storeSize > _prevStoreSize) s.SetStoreFileSize(s.storeSize);
                s.configLock.EnterWriteLock();
                try
                {
                    s.generation++;
                    Interlocked.Exchange(ref s.keyCount, 0);
                }
                finally
                {
                    s.configLock.ExitWriteLock();
                }
                // WrapperManager.signalStarting(): there is no wrapper to tell.
            }

            public Entry? Process(Entry entry)
            {
                int oldGeneration = entry.generation;
                if (oldGeneration != s.generation)
                {
                    entry.generation = s.generation;
                    Interlocked.Increment(ref s.keyCount);
                }
                if (entry.storeSize == s.storeSize)
                {
                    // New size, doesn't have to be relocated.
                    return entry.generation != s.generation ? entry : s.NOT_MODIFIED;
                }
                // Remove from the store, ready for relocation.
                if (oldGeneration == s.generation)
                {
                    // should be impossible
                    Logger.Error(this, "new generation object with wrong storeSize. DigestedRoutingKey=" + HexUtil.BytesToHex(entry.GetDigestedRoutingKey()!) + ", Offset=" + entry.curOffset);
                }
                try
                {
                    entry.SetHD(s.ReadHD(entry.curOffset));
                    oldEntryList.AddLast(entry);
                    if (oldEntryList.Count > RESIZE_MEMORY_ENTRIES) oldEntryList.RemoveFirst();
                }
                catch (IOException e)
                {
                    Logger.Error(this, "error reading entry (offset=" + entry.curOffset + ")", e);
                }
                return null;
            }

            public bool Batch(long entriesLeft)
            {
                if (i++ % 16 == 0) s.WriteConfigFile();
                // Shrink the data file to the current size.
                if (s.storeSize < _prevStoreSize) s.SetStoreFileSize(Math.Max(s.storeSize, entriesLeft));
                // Try to resolve the list.
                for (LinkedListNode<Entry>? node = oldEntryList.First; node != null;)
                {
                    LinkedListNode<Entry>? next = node.Next;
                    if (c.ResolveOldEntry(node.Value)) oldEntryList.Remove(node);
                    node = next;
                }
                return _prevStoreSize == s.prevStoreSize;
            }

            public void Abort() { }

            public void Finish()
            {
                s.configLock.EnterWriteLock();
                try
                {
                    if (_prevStoreSize != s.prevStoreSize) return;
                    s.prevStoreSize = 0;
                    if (!s.slotFilterDisabled)
                    {
                        if (s.slotFilter!.Size() != (int)s.storeSize) s.slotFilter.Resize((int)s.storeSize);
                        else s.slotFilter.ForceWrite();
                    }
                    s.flags &= ~FLAG_REBUILD_BLOOM;
                }
                finally
                {
                    s.configLock.ExitWriteLock();
                }
                lock (s.resizeComplete) Monitor.PulseAll(s.resizeComplete);
                Logger.Normal(this, "Finish resizing (" + s.name + ")");
            }

            public bool WantFreeEntries() => false;
        }

        /// <summary>Rebuilds the slot filter.</summary>
        private void RebuildBloom(bool sleep)
        {
            if (s.slotFilterDisabled) return;
            Logger.Normal(this, "Start rebuilding slot filter (" + s.name + ")");
            BatchProcessEntries(new RebuildProcessor(s), s.storeSize, false, sleep);
        }

        private sealed class RebuildProcessor(SaltedHashFreenetStore<T> s) : IBatchProcessor
        {
            private int i;

            public void Init()
            {
                s.configLock.EnterWriteLock();
                try
                {
                    Interlocked.Exchange(ref s.keyCount, 0);
                }
                finally
                {
                    s.configLock.ExitWriteLock();
                }
            }

            public Entry? Process(Entry entry)
            {
                if (!s.slotFilterDisabled)
                {
                    int cache = entry.GetSlotFilterEntry();
                    try
                    {
                        s.slotFilter!.Put((int)entry.curOffset, cache, true);
                    }
                    catch (IOException e)
                    {
                        Logger.Error(this, "Unable to update slot filter in bloom rebuild: " + e, e);
                    }
                }
                if (!entry.IsFree())
                {
                    Interlocked.Increment(ref s.keyCount);
                    if (entry.generation != s.generation)
                    {
                        entry.generation = s.generation;
                        return entry;
                    }
                }
                return s.NOT_MODIFIED;
            }

            public bool Batch(long entriesLeft)
            {
                if (i++ % 16 == 0) s.WriteConfigFile();
                if (i++ % 1024 == 0 && !s.slotFilterDisabled) s.slotFilter!.ForceWrite();
                return s.prevStoreSize == 0;
            }

            public void Abort() { }

            public void Finish()
            {
                s.slotFilter!.ForceWrite();
                s.configLock.EnterWriteLock();
                try
                {
                    s.flags &= ~FLAG_REBUILD_BLOOM;
                    s.WriteConfigFile();
                }
                finally
                {
                    s.configLock.ExitWriteLock();
                }
                Console.WriteLine(s.name + " cleaner finished successfully.");
                Logger.Normal(this, "Finish rebuilding bloom filter (" + s.name + ")");
            }

            public bool WantFreeEntries() => true;
        }

        private void BatchProcessEntries(IBatchProcessor processor, long storeSize, bool reverse, bool sleep)
        {
            entriesLeft = entriesTotal = storeSize;
            long startOffset, step;
            if (!reverse)
            {
                startOffset = 0;
                step = RESIZE_MEMORY_ENTRIES;
            }
            else
            {
                startOffset = (storeSize - 1) / RESIZE_MEMORY_ENTRIES * RESIZE_MEMORY_ENTRIES;
                step = -RESIZE_MEMORY_ENTRIES;
            }
            int i = 0;
            processor.Init();
            try
            {
                for (long curOffset = startOffset; curOffset >= 0 && curOffset < storeSize; curOffset += step)
                {
                    if (s.shutdown)
                    {
                        processor.Abort();
                        return;
                    }
                    if (i++ % 64 == 0) Console.Error.WriteLine(s.name + " cleaner in progress: " + (entriesTotal - entriesLeft) + "/" + entriesTotal);
                    BatchProcessEntries(curOffset, RESIZE_MEMORY_ENTRIES, processor);
                    entriesLeft = reverse ? curOffset : Math.Max(storeSize - curOffset - RESIZE_MEMORY_ENTRIES, 0);
                    if (!processor.Batch(entriesLeft))
                    {
                        processor.Abort();
                        return;
                    }
                    if (sleep)
                    {
                        try
                        {
                            Thread.Sleep(100);
                        }
                        catch (ThreadInterruptedException)
                        {
                            processor.Abort();
                            return;
                        }
                    }
                }
                processor.Finish();
            }
            catch (Exception e)
            {
                Logger.Error(this, "Caught: " + e + " while shrinking", e);
                processor.Abort();
            }
        }

        /// <summary>Processes a run of slots (offset and length multiples of RESIZE_MEMORY_ENTRIES); false if it could not lock them.</summary>
        private bool BatchProcessEntries(long offset, int length, IBatchProcessor processor)
        {
            bool wantFreeEntries = processor.WantFreeEntries();
            var locked = new object?[length];
            try
            {
                // Acquire all the locks in the region; unlocked in the finally block.
                for (int i = 0; i < length; i++)
                {
                    locked[i] = s.lockManager.LockEntry(offset + i);
                    if (locked[i] == null) return false;
                }
                long startFileOffset = offset * Entry.METADATA_LENGTH;
                byte[] buf = new byte[Entry.METADATA_LENGTH * length];
                int limit = 0;
                try
                {
                    while (limit < buf.Length)
                    {
                        int n = RandomAccess.Read(s.metaRAF.SafeFileHandle, buf.AsSpan(limit), startFileOffset + limit);
                        if (n <= 0) break;
                        limit += n;
                    }
                }
                catch (IOException ioe)
                {
                    if (s.shutdown) return false;
                    Logger.Error(this, "unexpected IOException", ioe);
                }
                bool dirty = false;
                try
                {
                    for (int j = 0; !s.shutdown && limit > j * Entry.METADATA_LENGTH; j++)
                    {
                        int pos = j * Entry.METADATA_LENGTH;
                        if (limit - pos < Entry.METADATA_LENGTH) break; // EOF
                        var entry = new Entry(s, buf.AsSpan(pos, Entry.METADATA_LENGTH), null) { curOffset = offset + j };
                        if (entry.IsFree() && !wantFreeEntries) continue; // not occupied
                        Entry? newEntry = processor.Process(entry);
                        if (newEntry == null)
                        {
                            // free the offset
                            Array.Clear(buf, pos, Entry.METADATA_LENGTH);
                            Interlocked.Decrement(ref s.keyCount);
                            if (!s.slotFilterDisabled)
                            {
                                try
                                {
                                    s.slotFilter!.Put((int)(offset + j), SLOT_CHECKED);
                                }
                                catch (IOException e)
                                {
                                    Logger.Error(this, "Unable to update slot filter: " + e, e);
                                }
                            }
                            dirty = true;
                        }
                        else if (newEntry != s.NOT_MODIFIED)
                        {
                            // write back
                            newEntry.ToMetaDataBuffer().CopyTo(buf, pos);
                            if (!s.slotFilterDisabled)
                            {
                                int newVal = newEntry.GetSlotFilterEntry();
                                if (s.slotFilter!.Get((int)(offset + j)) != newVal)
                                {
                                    try
                                    {
                                        s.slotFilter.Put((int)(offset + j), newVal);
                                    }
                                    catch (IOException e)
                                    {
                                        Logger.Error(this, "Unable to update slot filter: " + e, e);
                                    }
                                }
                            }
                            dirty = true;
                        }
                    }
                }
                finally
                {
                    if (dirty)
                    {
                        try
                        {
                            RandomAccess.Write(s.metaRAF.SafeFileHandle, buf.AsSpan(0, limit), startFileOffset);
                        }
                        catch (IOException ioe)
                        {
                            Logger.Error(this, "unexpected IOException", ioe);
                        }
                    }
                }
                return true;
            }
            finally
            {
                for (int i = 0; i < length; i++)
                    if (locked[i] != null) s.lockManager.UnlockEntry(offset + i, locked[i]);
            }
        }

        /// <summary>Puts an old entry back into the store; true if done.</summary>
        internal bool ResolveOldEntry(Entry entry)
        {
            SortedDictionary<long, object>? lockMap = s.LockDigestedKey(entry.GetDigestedRoutingKey()!, false);
            if (lockMap == null) return false;
            try
            {
                entry.storeSize = s.storeSize;
                long[] offsets = entry.GetOffset();
                // Check for an occupied entry with the same key.
                foreach (long offset in offsets)
                {
                    try
                    {
                        if (!s.IsFree(offset) && s.GetDigestedKeyFromOffset(offset).AsSpan().SequenceEqual(entry.GetDigestedRoutingKey())) return true;
                    }
                    catch (IOException e)
                    {
                        Logger.Debug(this, "IOExcception on resolveOldEntry", e);
                    }
                }
                // Check for a free entry.
                foreach (long offset in offsets)
                {
                    try
                    {
                        if (s.IsFree(offset))
                        {
                            s.WriteEntry(entry, entry.GetDigestedRoutingKey()!, offset);
                            Interlocked.Increment(ref s.keyCount);
                            return true;
                        }
                    }
                    catch (IOException e)
                    {
                        Logger.Debug(this, "IOExcception on resolveOldEntry", e);
                    }
                }
                return false;
            }
            finally
            {
                s.UnlockDigestedKey(entry.GetDigestedRoutingKey()!, false, lockMap);
            }
        }
    }

    private sealed class CleanerStatusUserAlert(SaltedHashFreenetStore<T> s, Cleaner cleaner) : AbstractUserAlert
    {
        private string[] Values() =>
            [s.name, (Interlocked.Read(ref cleaner.entriesTotal) - Interlocked.Read(ref cleaner.entriesLeft)).ToString(), Interlocked.Read(ref cleaner.entriesTotal).ToString()];

        private static readonly string[] Patterns = ["name", "processed", "total"];

        public override string Anchor() => "store-cleaner-" + s.name;

        public override string? DismissButtonText() => NodeL10n.GetBase().GetString("UserAlert.hide");

        public override HTMLNode? GetHTMLText() => new("#", GetText());

        public override short GetPriorityClass() => IUserAlert.ERROR; // So everyone sees it.

        public override string? GetShortText() => cleaner.isResizing
            ? NodeL10n.GetBase().GetString("SaltedHashFreenetStore.shortResizeProgress", Patterns, Values())
            : NodeL10n.GetBase().GetString("SaltedHashFreenetStore.shortRebuildProgress" + (s.slotFilter!.IsNew() ? "New" : ""), Patterns, Values());

        public override string? GetText() => cleaner.isResizing
            ? NodeL10n.GetBase().GetString("SaltedHashFreenetStore.longResizeProgress", Patterns, Values())
            : NodeL10n.GetBase().GetString("SaltedHashFreenetStore.longRebuildProgress" + (s.slotFilter!.IsNew() ? "New" : ""), Patterns, Values());

        public override string? GetTitle() => NodeL10n.GetBase().GetString("SaltedHashFreenetStore.cleanerAlertTitle", ["name"], [s.name]);

        public override bool IsValid() => cleaner.isRebuilding || cleaner.isResizing;

        public override void IsValid(bool validity) { }

        public override void OnDismiss() { }

        public override bool ShouldUnregisterOnDismiss() => true;

        public override bool UserCanDismiss() => false;

        public override bool IsEventNotification() => false;
    }

    public void SetUserAlertManager(UserAlertManager userAlertManager)
    {
        if (cleanerStatusUserAlert != null) userAlertManager.Register(cleanerStatusUserAlert);
    }

    private readonly object resizeComplete = new();

    public void SetMaxKeys(long newStoreSize, bool shrinkNow)
    {
        Logger.Normal(this, "[" + name + "] Resize newStoreSize=" + newStoreSize + ", shinkNow=" + shrinkNow);
        if (newStoreSize > int.MaxValue) // FIXME 64-bit.
            throw new ArgumentException("Store size over MAXINT not supported due to ResizablePersistentIntBuffer limitations.");
        long old;
        configLock.EnterWriteLock();
        try
        {
            if (newStoreSize == storeSize) return;
            if (prevStoreSize != 0)
            {
                Logger.Normal(this, "[" + name + "] resize already in progress, ignore resize request");
                return;
            }
            old = storeSize;
            prevStoreSize = storeSize;
            storeSize = newStoreSize;
            if (!slotFilterDisabled) slotFilter!.Resize((int)Math.Max(storeSize, prevStoreSize));
            WriteConfigFile();
        }
        finally
        {
            configLock.ExitWriteLock();
        }
        if (Monitor.TryEnter(cleanerLock))
        {
            Monitor.Pulse(cleanerLock);
            Monitor.Exit(cleanerLock);
        }
        if (shrinkNow)
        {
            Console.Error.WriteLine("Waiting for resize to complete...");
            while (true)
            {
                lock (resizeComplete)
                {
                    configLock.EnterReadLock();
                    bool done;
                    try
                    {
                        done = prevStoreSize != old;
                    }
                    finally
                    {
                        configLock.ExitReadLock();
                    }
                    if (done) break;
                    Monitor.Wait(resizeComplete, 1000);
                }
            }
            Console.Error.WriteLine("Completed shrink, old size was " + old + " new size was " + newStoreSize + " size is now " + storeSize + " (prev=" + prevStoreSize + ")");
        }
    }

    // ------------- Locking
    internal volatile bool shutdown;
    private readonly LockManager lockManager;
    private readonly ReaderWriterLockSlim configLock = new(LockRecursionPolicy.SupportsRecursion);

    private SortedSet<long> OffsetsFor(byte[] digestedKey, bool usePrevStoreSize)
    {
        // A set prevents duplicate offsets; sorted, to prevent deadlocks.
        var offsets = new SortedSet<long>(GetOffsetFromDigestedKey(digestedKey, storeSize));
        if (usePrevStoreSize && prevStoreSize != 0) offsets.UnionWith(GetOffsetFromDigestedKey(digestedKey, prevStoreSize));
        return offsets;
    }

    /// <summary>Locks all the possible offsets of a key; null (and nothing locked) if any lock failed.</summary>
    private SortedDictionary<long, object>? LockDigestedKey(byte[] digestedKey, bool usePrevStoreSize)
    {
        SortedSet<long> offsets = OffsetsFor(digestedKey, usePrevStoreSize);
        var locked = new SortedDictionary<long, object>();
        foreach (long offset in offsets)
        {
            object? condition = lockManager.LockEntry(offset);
            if (condition == null) break;
            locked[offset] = condition;
        }
        if (locked.Count == offsets.Count) return locked;
        // failed, remove the locks
        foreach (var e in locked) lockManager.UnlockEntry(e.Key, e.Value);
        return null;
    }

    private void UnlockDigestedKey(byte[] digestedKey, bool usePrevStoreSize, SortedDictionary<long, object> lockMap)
    {
        foreach (long offset in OffsetsFor(digestedKey, usePrevStoreSize))
        {
            lockManager.UnlockEntry(offset, lockMap.GetValueOrDefault(offset));
            lockMap.Remove(offset);
        }
    }

    // ------------- Hashing
    private CipherManager? cipherManager;

    /// <summary>Offsets in the hash table for a plain routing key.</summary>
    private long[] GetOffsetFromPlainKey(byte[] plainKey, long size) => GetOffsetFromDigestedKey(cipherManager!.GetDigestedKey(plainKey), size);

    public void Close() => Close(false);

    public void Dispose() => Close();

    public void Close(bool abort)
    {
        if (Interlocked.CompareExchange(ref closeCalled, 1, 0) == 0)
        {
            shutdown = true;
            lockManager.Shutdown();
            lock (cleanerLock)
            {
                Monitor.PulseAll(cleanerLock);
                cleanerThread.Interrupt();
            }
            configLock.EnterWriteLock();
            try
            {
                FlushAndClose(abort);
                flags &= ~FLAG_DIRTY; // clean shutdown
                WriteConfigFile();
            }
            finally
            {
                configLock.ExitWriteLock();
            }
            cipherManager!.Shutdown();
            Logger.Normal(this, "Successfully closed store: " + name);
        }
        else
        {
            Logger.Normal(this, "Store already closed: " + name);
        }
    }

    /// <summary>Offsets in the hash table for a digested routing key: h + 141 i^2 + 13 i, kept unique.</summary>
    private long[] GetOffsetFromDigestedKey(byte[] digestedKey, long size)
    {
        long keyValue = Fields.BytesToLong(digestedKey);
        long[] offsets = new long[OPTION_MAX_PROBE];
        for (int i = 0; i < OPTION_MAX_PROBE; i++)
        {
            offsets[i] = ((keyValue + 141 * (i * i) + 13 * i) & long.MaxValue) % size;
            // Make sure the slots are all unique (important for very small stores, e.g. in tests).
            while (true)
            {
                bool clear = true;
                for (int j = 0; j < i; j++)
                {
                    if (offsets[i] == offsets[j])
                    {
                        offsets[i] = (offsets[i] + 1) % size;
                        clear = false;
                    }
                }
                if (clear || OPTION_MAX_PROBE > size) break;
            }
        }
        return offsets;
    }

    // ------------- Statistics
    private long hits;
    private long misses;
    private long writes;
    private long keyCount;
    private long bloomFalsePos;
    private long initialHits;
    private long initialMisses;
    private long initialWrites;
    private long initialBloomFalsePos;

    public long Hits() => Interlocked.Read(ref hits);
    public long Misses() => Interlocked.Read(ref misses);
    public long Writes() => Interlocked.Read(ref writes);
    public long KeyCount() => Interlocked.Read(ref keyCount);

    public long GetMaxKeys()
    {
        configLock.EnterReadLock();
        try
        {
            return storeSize;
        }
        finally
        {
            configLock.ExitReadLock();
        }
    }

    public long GetBloomFalsePositive() => Interlocked.Read(ref bloomFalsePos);

    public bool ProbablyInStore(byte[] routingKey)
    {
        configLock.EnterReadLock();
        try
        {
            if (slotFilterDisabled) return true;
            byte[] digestedKey = cipherManager!.GetDigestedKey(routingKey);
            long[] offsets = GetOffsetFromDigestedKey(digestedKey, storeSize);
            bool anyNotValid = false;
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1 && prevStoreSize != 0) offsets = GetOffsetFromDigestedKey(digestedKey, prevStoreSize);
                foreach (long offset in offsets)
                {
                    if (offset > int.MaxValue) return true; // FIXME!
                    int cache = slotFilter!.Get((int)offset);
                    if ((cache & SLOT_CHECKED) == 0)
                    {
                        anyNotValid = true;
                        continue;
                    }
                    if (SlotCacheLikelyMatch(cache, digestedKey)) return true;
                }
            }
            return anyNotValid;
        }
        finally
        {
            configLock.ExitReadLock();
        }
    }

    public void Destruct()
    {
        foreach (string f in new[] { metaFile, hdFile, configFile, bloomFile })
        {
            try
            {
                System.IO.File.Delete(f);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public override string ToString() => Atomic.ObjectToString(this) + ":" + name;

    public StoreAccessStats? GetSessionAccessStats() => StoreAccessStats.From(
        () => Hits() - initialHits, () => Misses() - initialMisses, () => GetBloomFalsePositive() - initialBloomFalsePos, () => Writes() - initialWrites);

    public StoreAccessStats? GetTotalAccessStats() => StoreAccessStats.From(Hits, Misses, GetBloomFalsePositive, Writes);

    /// <summary>Testing only! Forces all slot filter entries saying empty/unknown to empty/certain.</summary>
    public void ForceValidEmpty() => slotFilter!.ReplaceAllEntries(0, SLOT_CHECKED);

    public IFreenetStore<T> GetUnderlyingStore() => this;

    /// <summary>Only for testing (crude!)</summary>
    internal void TestingWaitForCleanerDone(int delay, int count)
    {
        for (int i = 0; i < count; i++)
        {
            configLock.EnterReadLock();
            try
            {
                if ((flags & FLAG_REBUILD_BLOOM) == 0) return;
            }
            finally
            {
                configLock.ExitReadLock();
            }
            Thread.Sleep(delay);
        }
        throw new InvalidOperationException("AssertionError");
    }
}
