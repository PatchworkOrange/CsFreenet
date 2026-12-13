namespace Freenet.Compat;

/// <summary>
/// java.io.FilterInputStream: forwards everything to the wrapped stream. Note that a .NET Read()
/// returning 0 means end of stream where Java's read() returned -1.
/// </summary>
public class FilterInputStream : Stream
{
    protected Stream @in;

    public FilterInputStream(Stream @in)
    {
        this.@in = @in;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => @in.Read(buffer, offset, count);
    public override int ReadByte() => @in.ReadByte();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <summary>InputStream.skip(): reads and discards up to n bytes; returns the number skipped.</summary>
    public virtual long Skip(long n)
    {
        if (n <= 0) return 0;
        var buf = new byte[(int)System.Math.Min(n, 8192)];
        long remaining = n;
        while (remaining > 0)
        {
            int r = Read(buf, 0, (int)System.Math.Min(buf.Length, remaining));
            if (r <= 0) break;
            remaining -= r;
        }
        return n - remaining;
    }

    /// <summary>InputStream.available(): 0 unless the stream can tell.</summary>
    public virtual int Available() => @in switch
    {
        FilterInputStream f => f.Available(),
        { CanSeek: true } => (int)System.Math.Min(int.MaxValue, System.Math.Max(0, @in.Length - @in.Position)),
        _ => 0,
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing) @in?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>java.io.FilterOutputStream: forwards everything to the wrapped stream; closing flushes then closes it.</summary>
public class FilterOutputStream : Stream
{
    protected Stream @out;

    public FilterOutputStream(Stream @out)
    {
        this.@out = @out;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => @out.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => @out.Write(buffer, offset, count);
    public override void WriteByte(byte value) => @out.WriteByte(value);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { Flush(); } catch (ObjectDisposedException) { }
            @out?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// java.io.BufferedInputStream's mark/reset: bytes read after Mark() are remembered (up to the read
/// limit) and replayed after Reset(). Reads are passed straight through otherwise, so the data seen by
/// the caller is identical to the wrapped stream.
/// </summary>
public class BufferedInputStream : FilterInputStream
{
    private byte[]? marked;     // bytes recorded since Mark()
    private int markedCount;
    private int markLimit;
    private byte[]? replay;     // bytes to replay after Reset()
    private int replayPos, replayCount;

    public BufferedInputStream(Stream @in) : base(@in) { }

    public BufferedInputStream(Stream @in, int size) : base(@in) { }

    public void Mark(int readLimit)
    {
        // Bytes still pending replay become the start of the new mark.
        int pending = replay != null ? replayCount - replayPos : 0;
        markLimit = System.Math.Max(readLimit, pending);
        marked = new byte[System.Math.Max(markLimit, 16)];
        markedCount = 0;
        if (pending > 0)
        {
            Array.Copy(replay!, replayPos, marked, 0, pending);
            replay = (byte[])marked.Clone();
            replayPos = 0;
            replayCount = pending;
        }
        else
        {
            replay = null;
        }
    }

    public void Reset()
    {
        if (marked == null) throw new IOException("Resetting to invalid mark");
        int pending = replay != null ? replayCount - replayPos : 0;
        var buf = new byte[markedCount + pending];
        Array.Copy(marked, 0, buf, 0, markedCount);
        if (pending > 0) Array.Copy(replay!, replayPos, buf, markedCount, pending);
        replay = buf;
        replayPos = 0;
        replayCount = buf.Length;
        markedCount = 0;
    }

    public bool MarkSupported() => true;

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count == 0) return 0;
        int n;
        if (replay != null && replayPos < replayCount)
        {
            n = System.Math.Min(count, replayCount - replayPos);
            Array.Copy(replay, replayPos, buffer, offset, n);
            replayPos += n;
        }
        else
        {
            n = @in.Read(buffer, offset, count);
        }
        Record(buffer, offset, n);
        return n;
    }

    public override int ReadByte()
    {
        var one = new byte[1];
        return Read(one, 0, 1) == 1 ? one[0] : -1;
    }

    public override int Available() =>
        (replay != null ? replayCount - replayPos : 0) + base.Available();

    private void Record(byte[] buffer, int offset, int n)
    {
        if (marked == null || n <= 0) return;
        if (markedCount + n > markLimit)
        {
            marked = null;  // mark invalidated, as in Java once readlimit is exceeded
            return;
        }
        if (markedCount + n > marked.Length) Array.Resize(ref marked, System.Math.Max(marked.Length * 2, markedCount + n));
        Array.Copy(buffer, offset, marked, markedCount, n);
        markedCount += n;
    }
}
