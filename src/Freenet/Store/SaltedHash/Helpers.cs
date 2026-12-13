using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Node;
using Freenet.Support;
using Rijndael = Freenet.Crypt.Ciphers.Rijndael;
using SHA256 = Freenet.Crypt.SHA256;

namespace Freenet.Store.SaltedHash;

/// <summary>Per-slot locks for the salted hash store.</summary>
public class LockManager
{
    private static bool logDEBUG;
    private volatile bool shutdown;
    private readonly object entryLock = new();
    private readonly Dictionary<long, object> lockMap = new();

    internal LockManager()
    {
        logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, this);
    }

    /// <summary>Locks a slot; returns the lock token, or null on shutdown.</summary>
    internal object? LockEntry(long offset)
    {
        if (logDEBUG) Logger.Debug(this, "try locking " + offset, new Exception());
        object token;
        lock (entryLock)
        {
            while (true)
            {
                if (shutdown) return null;
                if (!lockMap.ContainsKey(offset)) break;
                Monitor.Wait(entryLock, 10000); // 10s, to check for shutdown
            }
            token = new object();
            lockMap[offset] = token;
        }
        if (logDEBUG) Logger.Debug(this, "locked " + offset, new Exception());
        return token;
    }

    internal void UnlockEntry(long offset, object? token)
    {
        if (logDEBUG) Logger.Debug(this, "unlocking " + offset, new Exception("debug"));
        lock (entryLock)
        {
            lockMap.Remove(offset, out object? cond);
            System.Diagnostics.Debug.Assert(cond == token);
            Monitor.PulseAll(entryLock);
        }
    }

    /// <summary>Stops new locks and waits for the held ones to be released.</summary>
    internal void Shutdown()
    {
        shutdown = true;
        lock (entryLock)
        {
            Monitor.PulseAll(entryLock);
            while (lockMap.Count != 0) Monitor.Wait(entryLock);
        }
    }
}

/// <summary>Salted key digests and the per-entry encryption of the salted hash store.</summary>
public class CipherManager
{
    /// <summary>The salt (0x10 bytes), and the salt as stored on disk (encrypted with the master key, for the client cache).</summary>
    private readonly byte[] salt;
    private readonly byte[] diskSalt;

    /// <summary>A small cache of digested routing keys.</summary>
    private readonly LinkedDictionaryCache digestRoutingKeyCache = new(128);

    internal CipherManager(byte[] salt, byte[] diskSalt)
    {
        System.Diagnostics.Debug.Assert(salt.Length == 0x10);
        this.salt = salt;
        this.diskSalt = diskSalt;
    }

    internal byte[] GetDiskSalt() => diskSalt;

    /// <summary>SHA-256(plain key + salt).</summary>
    internal byte[] GetDigestedKey(byte[] plainKey)
    {
        var key = new ByteArrayWrapper(plainKey);
        lock (digestRoutingKeyCache)
        {
            byte[]? dk = digestRoutingKeyCache.Get(key);
            if (dk != null) return dk;
        }
        MessageDigest digest = SHA256.GetMessageDigest();
        digest.Update(plainKey);
        digest.Update(salt);
        byte[] hashedRoutingKey = digest.Digest();
        System.Diagnostics.Debug.Assert(hashedRoutingKey.Length == 0x20);
        lock (digestRoutingKeyCache) digestRoutingKeyCache.Put(key, hashedRoutingKey);
        return hashedRoutingKey;
    }

    internal void Encrypt(ISaltedEntry entry, JavaRandom random)
    {
        if (entry.IsEncrypted) return;
        entry.DataEncryptIV = new byte[16];
        random.NextBytes(entry.DataEncryptIV);
        PCFBMode cipher = MakeCipher(entry.DataEncryptIV, entry.PlainRoutingKey!);
        cipher.BlockEncipher(entry.Header!, 0, entry.Header!.Length);
        cipher.BlockEncipher(entry.Data!, 0, entry.Data!.Length);
        entry.GetDigestedRoutingKey();
        entry.IsEncrypted = true;
    }

    /// <summary>Decrypts the entry if it is for this routing key; false if it isn't.</summary>
    internal bool Decrypt(ISaltedEntry entry, byte[] routingKey)
    {
        if (!entry.IsEncrypted)
        {
            // Already decrypted
            return entry.PlainRoutingKey.AsSpan().SequenceEqual(routingKey);
        }
        if (entry.PlainRoutingKey != null)
        {
            // we knew the key
            if (!entry.PlainRoutingKey.AsSpan().SequenceEqual(routingKey)) return false;
        }
        else if (!entry.DigestedRoutingKey.AsSpan().SequenceEqual(GetDigestedKey(routingKey)))
        {
            // we do not know the plain key, and the digest doesn't match
            return false;
        }
        entry.PlainRoutingKey = routingKey;
        PCFBMode cipher = MakeCipher(entry.DataEncryptIV!, entry.PlainRoutingKey);
        cipher.BlockDecipher(entry.Header!, 0, entry.Header!.Length);
        cipher.BlockDecipher(entry.Data!, 0, entry.Data!.Length);
        entry.IsEncrypted = false;
        return true;
    }

    /// <summary>Rijndael-256 PCFB keyed with the routing key; IV = salt + entry IV.</summary>
    internal PCFBMode MakeCipher(byte[] iv, byte[] key)
    {
        byte[] iv2 = new byte[0x20]; // 256 bits
        Array.Copy(salt, 0, iv2, 0, 0x10);
        Array.Copy(iv, 0, iv2, 0x10, 0x10);
        var aes = new Rijndael(256, 256);
        aes.Initialize(key);
        return PCFBMode.Create(aes, iv2);
    }

    public void Shutdown()
    {
        MasterKeys.Clear(salt);
        MasterKeys.Clear(diskSalt);
    }

    /// <summary>Java's LinkedHashMap with removeEldestEntry (insertion order, bounded).</summary>
    private sealed class LinkedDictionaryCache(int max)
    {
        private readonly Dictionary<ByteArrayWrapper, byte[]> map = new();
        private readonly Queue<ByteArrayWrapper> order = new();

        public byte[]? Get(ByteArrayWrapper k) => map.GetValueOrDefault(k);

        public void Put(ByteArrayWrapper k, byte[] v)
        {
            if (!map.ContainsKey(k)) order.Enqueue(k);
            map[k] = v;
            while (map.Count > max) map.Remove(order.Dequeue());
        }
    }
}

/// <summary>What CipherManager needs from a store entry.</summary>
internal interface ISaltedEntry
{
    bool IsEncrypted { get; set; }
    byte[]? DataEncryptIV { get; set; }
    byte[]? PlainRoutingKey { get; set; }
    byte[]? DigestedRoutingKey { get; }
    byte[]? Header { get; }
    byte[]? Data { get; }
    byte[]? GetDigestedRoutingKey();
}

/// <summary>
/// An int array kept in memory and written to a file periodically (the slot filter). Same file
/// format as Java (Fields.intsToBytes).
/// </summary>
public class ResizablePersistentIntBuffer
{
    private readonly string filename;
    private readonly FileStream raf;
    private readonly bool isNew;
    private int size;
    private int[] buffer;
    private readonly ReaderWriterLockSlim rwLock = new(LockRecursionPolicy.SupportsRecursion);

    /// <summary>
    /// 5 minutes by default: disk I/O kills disks and annoys users. Anything other than -1 risks
    /// losing recent changes on an unclean shutdown, which the store recovers from transparently.
    /// </summary>
    public const int DEFAULT_PERSISTENCE_TIME = 300000;

    private static int globalPersistenceTime = DEFAULT_PERSISTENCE_TIME;
    private static readonly object staticLock = new();
    private ITicker? ticker;
    private bool dirty;
    private bool scheduled;
    private bool writing;
    private bool closed;
    private readonly IRunnable writer;

    public static void SetPersistenceTime(int val)
    {
        lock (staticLock) globalPersistenceTime = val;
    }

    public static int GetPersistenceTime()
    {
        lock (staticLock) return globalPersistenceTime;
    }

    public ResizablePersistentIntBuffer(string f, int size)
    {
        filename = f;
        isNew = !System.IO.File.Exists(f);
        raf = new FileStream(f, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        this.size = size;
        buffer = new int[size];
        long expectedLength = (long)size * 4;
        long realLength = raf.Length;
        if (realLength > expectedLength) raf.SetLength(expectedLength);
        ReadBuffer((int)Math.Min(size, realLength / 4));
        if (realLength < expectedLength) raf.SetLength(expectedLength);
        writer = new Runnable(WriterRun);
    }

    public void Fill(int value) => Array.Fill(buffer, value);

    private void ReadBuffer(int count)
    {
        raf.Seek(0, SeekOrigin.Begin);
        byte[] buf = new byte[32768];
        int read = 0;
        while (read < count)
        {
            int toRead = Math.Min(buf.Length, (count - read) * 4);
            raf.ReadExactly(buf, 0, toRead);
            int[] data = Fields.BytesToInts(buf, 0, toRead);
            Array.Copy(data, 0, buffer, read, data.Length);
            read += data.Length;
        }
    }

    public void Start(ITicker ticker)
    {
        lock (this)
        {
            this.ticker = ticker;
            if (dirty)
            {
                int persistenceTime = GetPersistenceTime();
                Logger.Normal(this, "Scheduling write of slot cache " + this + " in " + persistenceTime);
                ticker.QueueTimedJob(writer, persistenceTime);
                scheduled = true;
            }
        }
    }

    public int Get(int offset)
    {
        rwLock.EnterReadLock();
        try
        {
            if (closed) throw new InvalidOperationException("Already shut down");
            return buffer[offset];
        }
        finally
        {
            rwLock.ExitReadLock();
        }
    }

    public void Put(int offset, int value) => Put(offset, value, false);

    public void Put(int offset, int value, bool noWrite)
    {
        rwLock.EnterReadLock(); // Only resize needs the write lock, because it creates a new buffer.
        try
        {
            if (closed) throw new InvalidOperationException("Already shut down");
            int persistenceTime = GetPersistenceTime();
            buffer[offset] = value;
            if (persistenceTime == -1 && !noWrite)
            {
                lock (raf) RandomAccess.Write(raf.SafeFileHandle, Fields.IntToBytes(value), (long)offset * 4);
            }
            else if (persistenceTime > 0)
            {
                lock (this)
                {
                    dirty = true;
                    if (ticker != null)
                    {
                        if (!scheduled)
                        {
                            Logger.Normal(this, "Scheduling write of slot cache " + this + " in " + persistenceTime);
                            ticker.QueueTimedJob(writer, persistenceTime);
                            scheduled = true;
                        }
                    }
                    else
                    {
                        Logger.Normal(this, "Will scheduling write of slot cache after startup: " + this + " in " + persistenceTime);
                    }
                }
            }
            else
            {
                lock (this) dirty = true;
            }
        }
        finally
        {
            rwLock.ExitReadLock();
        }
    }

    private void WriterRun()
    {
        Logger.Normal(this, "Writing slot cache " + this);
        rwLock.EnterReadLock(); // Protect buffer.
        try
        {
            lock (this)
            {
                if (writing || !dirty || closed)
                {
                    scheduled = false;
                    return;
                }
                scheduled = false;
                dirty = false;
                writing = true;
            }
            try
            {
                WriteBuffer();
            }
            catch (IOException e)
            {
                Logger.Error(this, "Write failed during shutdown: " + e + " on " + filename, e);
            }
            finally
            {
                lock (this)
                {
                    writing = false;
                    Monitor.PulseAll(this);
                }
            }
        }
        finally
        {
            rwLock.ExitReadLock();
        }
        Logger.Normal(this, "Written slot cache " + this);
    }

    public void Shutdown()
    {
        rwLock.EnterWriteLock();
        try
        {
            lock (this)
            {
                if (closed) return;
                closed = true;
                if (writing)
                {
                    while (writing) Monitor.Wait(this);
                    if (!dirty) return;
                }
                writing = true;
            }
            try
            {
                Logger.Normal(this, "Writing slot cache on shutdown: " + this);
                WriteBuffer();
            }
            catch (IOException e)
            {
                Logger.Error(this, "Write failed during shutdown: " + e + " on " + filename, e);
            }
            lock (this) writing = false;
            raf.Dispose();
        }
        finally
        {
            rwLock.ExitWriteLock();
        }
    }

    public void Abort()
    {
        rwLock.EnterWriteLock();
        try
        {
            lock (this)
            {
                if (closed) return;
                closed = true;
            }
            raf.Dispose();
        }
        finally
        {
            rwLock.ExitWriteLock();
        }
    }

    private void WriteBuffer()
    {
        lock (raf)
        {
            raf.Seek(0, SeekOrigin.Begin);
            int written = 0;
            while (written < size)
            {
                int toWrite = Math.Min(32768, size - written);
                raf.Write(Fields.IntsToBytes(buffer, written, toWrite));
                written += toWrite;
            }
            raf.Flush();
        }
    }

    public void Resize(int newSize)
    {
        rwLock.EnterWriteLock();
        try
        {
            if (size == newSize) return;
            Logger.Normal(this, "Resizing cache from " + size + " slots to " + newSize);
            size = newSize;
            Array.Resize(ref buffer, newSize);
            try
            {
                raf.SetLength((long)newSize * 4);
                WriteBuffer();
            }
            catch (IOException e)
            {
                Logger.Error(this, "Failed to change size or write during resize on " + filename + " : " + e, e);
            }
        }
        finally
        {
            rwLock.ExitWriteLock();
        }
    }

    public void ForceWrite()
    {
        Logger.Normal(this, "Force write slot cache: " + this);
        rwLock.EnterReadLock();
        try
        {
            lock (this)
            {
                if (closed) return;
                dirty = false;
                if (writing)
                {
                    while (writing) Monitor.Wait(this);
                    if (!dirty) return;
                }
                writing = true;
            }
            try
            {
                WriteBuffer();
            }
            catch (IOException e)
            {
                Logger.Error(this, "Write failed during shutdown: " + e + " on " + filename, e);
            }
            finally
            {
                lock (this)
                {
                    writing = false;
                    Monitor.PulseAll(this);
                }
            }
        }
        finally
        {
            rwLock.ExitReadLock();
        }
    }

    public bool IsNew() => isNew;

    public override string ToString() => filename;

    /// <summary>Testing only! Hence no lock.</summary>
    public void ReplaceAllEntries(int key, int value)
    {
        for (int i = 0; i < buffer.Length; i++)
            if (buffer[i] == key) buffer[i] = value;
    }

    public int Size() => size;
}
