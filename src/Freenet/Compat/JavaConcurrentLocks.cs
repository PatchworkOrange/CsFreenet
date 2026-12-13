using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

namespace Freenet.Compat;

/// <summary>java.util.concurrent.CountDownLatch.</summary>
public sealed class CountDownLatch
{
    private long count;

    public CountDownLatch(int count)
    {
        if (count < 0) throw new ArgumentException("count < 0");
        this.count = count;
    }

    public void CountDown()
    {
        lock (this)
        {
            if (count == 0) return;
            if (--count == 0) Monitor.PulseAll(this);
        }
    }

    public long GetCount()
    {
        lock (this) return count;
    }

    public void Await()
    {
        lock (this)
            while (count > 0) Monitor.Wait(this);
    }

    /// <summary>True if the count reached zero, false on timeout.</summary>
    public bool Await(long timeout, TimeUnit unit)
    {
        long deadline = Environment.TickCount64 + unit.ToMillis(timeout);
        lock (this)
        {
            while (count > 0)
            {
                long left = deadline - Environment.TickCount64;
                if (left <= 0) return false;
                Monitor.Wait(this, (int)Math.Min(int.MaxValue, left));
            }
            return true;
        }
    }
}

/// <summary>java.util.concurrent.locks.Lock.</summary>
public interface ILock
{
    void Lock();

    void Unlock();

    bool TryLock();

    ICondition NewCondition();
}

/// <summary>java.util.concurrent.locks.Condition (of a write lock).</summary>
public interface ICondition
{
    void Await();

    /// <summary>False if the time elapsed before a signal.</summary>
    bool Await(long time, TimeUnit unit);

    long AwaitNanos(long nanos);

    void Signal();

    void SignalAll();
}

/// <summary>java.util.concurrent.locks.ReadWriteLock.</summary>
public interface IReadWriteLock
{
    ILock ReadLock();

    ILock WriteLock();
}

/// <summary>
/// java.util.concurrent.locks.ReentrantReadWriteLock (non-fair): many readers or one writer; both
/// reentrant; the writer may also take the read lock. Conditions belong to the write lock.
/// </summary>
public sealed class ReentrantReadWriteLock : IReadWriteLock
{
    private readonly object sync = new();
    private readonly Dictionary<int, int> readHolds = new();
    private int readers;
    private Thread? writer;
    private int writeHolds;
    private readonly ReadLockImpl readLock;
    private readonly WriteLockImpl writeLock;

    public ReentrantReadWriteLock()
    {
        readLock = new ReadLockImpl(this);
        writeLock = new WriteLockImpl(this);
    }

    public ILock ReadLock() => readLock;

    public ILock WriteLock() => writeLock;

    public bool IsWriteLockedByCurrentThread()
    {
        lock (sync) return writer == Thread.CurrentThread;
    }

    private void AcquireRead()
    {
        lock (sync)
        {
            int id = Environment.CurrentManagedThreadId;
            while (writer != null && writer != Thread.CurrentThread) Monitor.Wait(sync);
            readHolds[id] = readHolds.GetValueOrDefault(id) + 1;
            readers++;
        }
    }

    private void ReleaseRead()
    {
        lock (sync)
        {
            int id = Environment.CurrentManagedThreadId;
            int h = readHolds.GetValueOrDefault(id);
            if (h == 0) throw new SynchronizationLockException("read lock not held");
            if (h == 1) readHolds.Remove(id); else readHolds[id] = h - 1;
            readers--;
            if (readers == 0) Monitor.PulseAll(sync);
        }
    }

    private bool CanWrite()
    {
        if (writer == Thread.CurrentThread) return true;
        if (writer != null) return false;
        // Java does not allow upgrading a read lock to the write lock (it deadlocks); refuse loudly
        if (readHolds.ContainsKey(Environment.CurrentManagedThreadId))
            throw new SynchronizationLockException("cannot take the write lock while holding the read lock");
        return readers == 0;
    }

    private void AcquireWrite()
    {
        lock (sync)
        {
            while (!CanWrite()) Monitor.Wait(sync);
            writer = Thread.CurrentThread;
            writeHolds++;
        }
    }

    private bool TryAcquireWrite()
    {
        lock (sync)
        {
            if (writer != null && writer != Thread.CurrentThread) return false;
            if (writer == null && readers > 0) return false;
            writer = Thread.CurrentThread;
            writeHolds++;
            return true;
        }
    }

    private bool TryAcquireRead()
    {
        lock (sync)
        {
            if (writer != null && writer != Thread.CurrentThread) return false;
            int id = Environment.CurrentManagedThreadId;
            readHolds[id] = readHolds.GetValueOrDefault(id) + 1;
            readers++;
            return true;
        }
    }

    private void ReleaseWrite()
    {
        lock (sync)
        {
            if (writer != Thread.CurrentThread) throw new SynchronizationLockException("write lock not held");
            if (--writeHolds == 0)
            {
                writer = null;
                Monitor.PulseAll(sync);
            }
        }
    }

    private sealed class ReadLockImpl(ReentrantReadWriteLock o) : ILock
    {
        public void Lock() => o.AcquireRead();
        public void Unlock() => o.ReleaseRead();
        public bool TryLock() => o.TryAcquireRead();
        public ICondition NewCondition() => throw new NotSupportedException("read locks have no conditions (as in Java)");
    }

    private sealed class WriteLockImpl(ReentrantReadWriteLock o) : ILock
    {
        public void Lock() => o.AcquireWrite();
        public void Unlock() => o.ReleaseWrite();
        public bool TryLock() => o.TryAcquireWrite();
        public ICondition NewCondition() => new ConditionImpl(o);
    }

    /// <summary>Await fully releases the write lock, waits for a signal, then reacquires it.</summary>
    private sealed class ConditionImpl(ReentrantReadWriteLock o) : ICondition
    {
        private long signals;  // generation counter: a signal wakes waiters registered before it
        private int waiters;

        public void Await() => AwaitMillis(long.MaxValue);

        public bool Await(long time, TimeUnit unit) => AwaitMillis(unit.ToMillis(time)) > 0;

        public long AwaitNanos(long nanos)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            AwaitMillis(Math.Max(0, nanos / 1_000_000));
            long elapsed = (long)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds * 1_000_000;
            return nanos - elapsed;
        }

        /// <summary>Returns the time left (&lt;= 0 on timeout).</summary>
        private long AwaitMillis(long millis)
        {
            int holds;
            lock (o.sync)
            {
                if (o.writer != Thread.CurrentThread) throw new SynchronizationLockException("write lock not held");
                holds = o.writeHolds;
                o.writeHolds = 0;
                o.writer = null;
                Monitor.PulseAll(o.sync);
            }
            long left = millis;
            lock (this)
            {
                long gen = signals;
                waiters++;
                long deadline = millis == long.MaxValue ? long.MaxValue : Environment.TickCount64 + millis;
                try
                {
                    while (signals == gen)
                    {
                        left = deadline == long.MaxValue ? long.MaxValue : deadline - Environment.TickCount64;
                        if (left <= 0) break;
                        Monitor.Wait(this, (int)Math.Min(int.MaxValue, left));
                    }
                    if (signals != gen && left <= 0) left = 1;
                }
                finally { waiters--; }
            }
            lock (o.sync)
            {
                while (!o.CanWrite()) Monitor.Wait(o.sync);
                o.writer = Thread.CurrentThread;
                o.writeHolds = holds;
            }
            return left;
        }

        public void Signal() => SignalAll(); // spurious wake-ups are allowed by Java's contract

        public void SignalAll()
        {
            lock (this)
            {
                signals++;
                Monitor.PulseAll(this);
            }
        }
    }
}

/// <summary>java.io.Closeable.</summary>
public interface ICloseable
{
    void Close();
}

/// <summary>java.util.UUID (random and name-based; text form as Java's toString).</summary>
public sealed class UUID : IComparable<UUID>
{
    private readonly long msb, lsb;

    public UUID(long mostSigBits, long leastSigBits)
    {
        msb = mostSigBits;
        lsb = leastSigBits;
    }

    private static UUID FromBytes(byte[] d)
    {
        long m = 0, l = 0;
        for (int i = 0; i < 8; i++) m = (m << 8) | d[i];
        for (int i = 8; i < 16; i++) l = (l << 8) | d[i];
        return new UUID(m, l);
    }

    /// <summary>Version 4 (random), from a CSPRNG as Java's SecureRandom.</summary>
    public static UUID RandomUUID()
    {
        byte[] d = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        d[6] = (byte)((d[6] & 0x0f) | 0x40);
        d[8] = (byte)((d[8] & 0x3f) | 0x80);
        return FromBytes(d);
    }

    /// <summary>Version 3 (MD5 of the bytes), as Java's nameUUIDFromBytes.</summary>
    public static UUID NameUUIDFromBytes(byte[] name)
    {
        byte[] d = System.Security.Cryptography.MD5.HashData(name);
        d[6] = (byte)((d[6] & 0x0f) | 0x30);
        d[8] = (byte)((d[8] & 0x3f) | 0x80);
        return FromBytes(d);
    }

    public static UUID FromString(string s)
    {
        string[] c = s.Split('-');
        if (c.Length != 5) throw new ArgumentException("Invalid UUID string: " + s);
        long m = (Convert.ToInt64(c[0], 16) << 32) | (Convert.ToInt64(c[1], 16) << 16) | Convert.ToInt64(c[2], 16);
        long l = (Convert.ToInt64(c[3], 16) << 48) | Convert.ToInt64(c[4], 16);
        return new UUID(m, l);
    }

    public long GetMostSignificantBits() => msb;

    public long GetLeastSignificantBits() => lsb;

    public override string ToString()
    {
        static string Hex(long v, int digits) => ((ulong)v).ToString("x16")[(16 - digits)..];
        return Hex(msb >> 32, 8) + "-" + Hex(msb >> 16, 4) + "-" + Hex(msb, 4) + "-" + Hex(lsb >> 48, 4) + "-" + Hex(lsb, 12);
    }

    public override bool Equals(object? o) => o is UUID u && u.msb == msb && u.lsb == lsb;

    public override int GetHashCode()
    {
        long h = msb ^ lsb;
        return (int)(h >> 32) ^ (int)h;
    }

    public int CompareTo(UUID? o) => msb != o!.msb ? msb.CompareTo(o.msb) : lsb.CompareTo(o.lsb);
}

/// <summary>
/// java.lang.ref.WeakReference with a ReferenceQueue: .NET does not notify when a target is
/// collected, so the queue finds cleared references by checking the ones registered with it.
/// </summary>
public class JavaWeakReference<T> where T : class
{
    private readonly WeakReference<T> r;

    public JavaWeakReference(T referent, ReferenceQueue<T>? q = null)
    {
        r = new WeakReference<T>(referent);
        q?.Register(this);
    }

    public T? Get() => r.TryGetTarget(out var t) ? t : null;

    public void Clear() => r.SetTarget(null!);
}

/// <summary>java.lang.ref.ReferenceQueue: poll()/remove() return references whose target has been collected.</summary>
public sealed class ReferenceQueue<T> where T : class
{
    private readonly List<JavaWeakReference<T>> live = new();

    internal void Register(JavaWeakReference<T> r)
    {
        lock (live) live.Add(r);
    }

    public JavaWeakReference<T>? Poll()
    {
        lock (live)
        {
            for (int i = 0; i < live.Count; i++)
            {
                if (live[i].Get() == null)
                {
                    var r = live[i];
                    live.RemoveAt(i);
                    return r;
                }
            }
        }
        return null;
    }

    /// <summary>Blocks until a reference is cleared (checking every second, after a GC has had a chance to run).</summary>
    public JavaWeakReference<T> Remove()
    {
        while (true)
        {
            var r = Poll();
            if (r != null) return r;
            Thread.Sleep(1000);
        }
    }

    public JavaWeakReference<T>? Remove(long timeoutMillis)
    {
        long deadline = Environment.TickCount64 + timeoutMillis;
        while (true)
        {
            var r = Poll();
            if (r != null || (timeoutMillis > 0 && Environment.TickCount64 >= deadline)) return r;
            Thread.Sleep((int)Math.Min(1000, Math.Max(1, deadline - Environment.TickCount64)));
        }
    }
}

/// <summary>java.net.Socket methods on .NET sockets (the FCP and web servers use them).</summary>
public static class JavaSocketExtensions
{
    private static readonly ConditionalWeakTable<Socket, NetworkStream> streams = new();

    private static NetworkStream StreamOf(Socket s) => streams.GetValue(s, x => new NetworkStream(x, true));

    public static Stream GetInputStream(this Socket s) => StreamOf(s);

    public static Stream GetOutputStream(this Socket s) => StreamOf(s);

    public static void ShutdownInput(this Socket s)
    {
        try { s.Shutdown(SocketShutdown.Receive); }
        catch (SocketException e) { throw new JavaSocketException(e.Message, e); }
        catch (ObjectDisposedException e) { throw new JavaSocketException("Socket is closed", e); }
    }

    public static void ShutdownOutput(this Socket s)
    {
        try { s.Shutdown(SocketShutdown.Send); }
        catch (SocketException e) { throw new JavaSocketException(e.Message, e); }
        catch (ObjectDisposedException e) { throw new JavaSocketException("Socket is closed", e); }
    }

    public static InetAddress? GetInetAddress(this Socket s) => s.RemoteEndPoint is IPEndPoint ep ? InetAddress.FromIPAddress(ep.Address) : null;

    public static InetAddress? GetLocalAddress(this Socket s) => s.LocalEndPoint is IPEndPoint ep ? InetAddress.FromIPAddress(ep.Address) : null;

    /// <summary>getRemoteSocketAddress(), printed as Java does ("/1.2.3.4:5678").</summary>
    public static string GetRemoteSocketAddress(this Socket s) => s.RemoteEndPoint is IPEndPoint ep ? "/" + ep.Address + ":" + ep.Port : "null";

    public static int GetPort(this Socket s) => s.RemoteEndPoint is IPEndPoint ep ? ep.Port : 0;

    public static int GetLocalPort(this Socket s) => s.LocalEndPoint is IPEndPoint ep ? ep.Port : -1;

    public static void SetSoTimeout(this Socket s, int millis) => s.ReceiveTimeout = millis;

    public static bool IsClosed(this Socket s) => !s.Connected && s.SafeHandle.IsClosed;
}

/// <summary>java.net.URL, for fetching a document (FCP AddPeer with a URL, the updater).</summary>
public sealed class URL
{
    private readonly Uri uri;

    public URL(string spec)
    {
        if (!Uri.TryCreate(spec, UriKind.Absolute, out var u)) throw new MalformedURLException("no protocol: " + spec);
        uri = u;
    }

    public string GetProtocol() => uri.Scheme;

    public string GetHost() => uri.Host;

    public int GetPort() => uri.IsDefaultPort ? -1 : uri.Port;

    public string GetPath() => uri.AbsolutePath;

    public URLConnection OpenConnection() => new(uri);

    public Stream OpenStream() => OpenConnection().GetInputStream();

    public override string ToString() => uri.OriginalString;
}

/// <summary>java.net.URLConnection (HTTP(S) and file URLs).</summary>
public sealed class URLConnection
{
    private static readonly System.Net.Http.HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly Uri uri;
    private string? contentType;
    private Stream? stream;

    internal URLConnection(Uri uri) => this.uri = uri;

    private void Connect()
    {
        if (stream != null) return;
        if (uri.IsFile)
        {
            stream = File.OpenRead(uri.LocalPath);
            return;
        }
        var resp = http.GetAsync(uri, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode) throw new IOException("Server returned HTTP response code: " + (int)resp.StatusCode + " for URL: " + uri);
        contentType = resp.Content.Headers.ContentType?.ToString();
        stream = resp.Content.ReadAsStream();
    }

    public Stream GetInputStream()
    {
        Connect();
        return stream!;
    }

    public string? GetContentType()
    {
        Connect();
        return contentType;
    }
}

/// <summary>
/// java.lang.ref.SoftReference. The JVM keeps soft referents until memory runs short; .NET has
/// no such reference kind, so this keeps a strong reference while the process is not under
/// memory pressure and drops it after a full GC that finds the memory load high.
/// </summary>
public class SoftReference<T> where T : class
{
    private T? strong;
    private readonly WeakReference<T> weak;
    private int gen2Seen;

    public SoftReference(T referent)
    {
        strong = referent;
        weak = new WeakReference<T>(referent);
        gen2Seen = GC.CollectionCount(2);
    }

    public T? Get()
    {
        if (strong != null && GC.CollectionCount(2) != gen2Seen)
        {
            gen2Seen = GC.CollectionCount(2);
            var info = GC.GetGCMemoryInfo();
            if (info.HighMemoryLoadThresholdBytes > 0 && info.MemoryLoadBytes >= info.HighMemoryLoadThresholdBytes)
                strong = null;
        }
        if (strong != null) return strong;
        return weak.TryGetTarget(out var t) ? t : null;
    }

    public void Clear()
    {
        strong = null;
        weak.SetTarget(null!);
    }
}
