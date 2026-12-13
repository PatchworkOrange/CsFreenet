namespace Freenet.Compat;

/// <summary>
/// java.io.PipedInputStream: the reading end of a pipe with a circular buffer (default 1024 bytes).
/// Reads block until data is written; returns end of stream once the writer is closed and the
/// buffer drained.
/// </summary>
public class PipedInputStream : Stream
{
    internal const int DEFAULT_PIPE_SIZE = 1024;

    private readonly object sync = new();
    private readonly byte[] buffer;
    private int inPos = -1; // next write position, -1 = empty
    private int outPos;
    internal bool connected;
    private bool closedByWriter;
    private volatile bool closedByReader;

    public PipedInputStream() : this(DEFAULT_PIPE_SIZE) { }

    public PipedInputStream(int pipeSize)
    {
        if (pipeSize <= 0) throw new ArgumentException("Pipe Size <= 0");
        buffer = new byte[pipeSize];
    }

    public PipedInputStream(PipedOutputStream src) : this(src, DEFAULT_PIPE_SIZE) { }

    public PipedInputStream(PipedOutputStream src, int pipeSize) : this(pipeSize)
    {
        src.Connect(this);
    }

    public void Connect(PipedOutputStream src) => src.Connect(this);

    internal void Receive(byte[] b, int off, int len)
    {
        lock (sync)
        {
            while (len > 0)
            {
                CheckStateForReceive();
                while (inPos == outPos)
                {
                    // Buffer full
                    Monitor.PulseAll(sync);
                    Monitor.Wait(sync, 1000);
                    CheckStateForReceive();
                }
                if (inPos < 0)
                {
                    inPos = 0;
                    outPos = 0;
                }
                int space = inPos >= outPos ? buffer.Length - inPos : outPos - inPos;
                int n = System.Math.Min(space, len);
                Array.Copy(b, off, buffer, inPos, n);
                inPos += n;
                if (inPos >= buffer.Length) inPos = 0;
                off += n;
                len -= n;
                Monitor.PulseAll(sync);
            }
        }
    }

    private void CheckStateForReceive()
    {
        if (!connected) throw new IOException("Pipe not connected");
        if (closedByWriter || closedByReader) throw new IOException("Pipe closed");
    }

    internal void ReceivedLast()
    {
        lock (sync)
        {
            closedByWriter = true;
            Monitor.PulseAll(sync);
        }
    }

    public override int ReadByte()
    {
        var b = new byte[1];
        return Read(b, 0, 1) == 0 ? -1 : b[0];
    }

    public override int Read(byte[] b, int off, int len)
    {
        if (len == 0) return 0;
        lock (sync)
        {
            if (!connected) throw new IOException("Pipe not connected");
            if (closedByReader) throw new IOException("Pipe closed");
            while (inPos < 0)
            {
                if (closedByWriter) return 0;
                Monitor.PulseAll(sync);
                Monitor.Wait(sync, 1000);
            }
            int total = 0;
            while (len > 0 && inPos >= 0)
            {
                int avail = inPos > outPos ? inPos - outPos : buffer.Length - outPos;
                int n = System.Math.Min(avail, len);
                Array.Copy(buffer, outPos, b, off, n);
                outPos += n;
                off += n;
                len -= n;
                total += n;
                if (outPos >= buffer.Length) outPos = 0;
                if (inPos == outPos) inPos = -1;
            }
            Monitor.PulseAll(sync);
            return total;
        }
    }

    public int Available()
    {
        lock (sync)
        {
            if (inPos < 0) return 0;
            if (inPos == outPos) return buffer.Length;
            if (inPos > outPos) return inPos - outPos;
            return inPos + buffer.Length - outPos;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (sync)
            {
                closedByReader = true;
                inPos = -1;
                Monitor.PulseAll(sync);
            }
        }
        base.Dispose(disposing);
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>java.io.PipedOutputStream: the writing end of a pipe.</summary>
public class PipedOutputStream : Stream
{
    private PipedInputStream? sink;
    private bool closed;

    public PipedOutputStream() { }

    public PipedOutputStream(PipedInputStream snk)
    {
        Connect(snk);
    }

    public void Connect(PipedInputStream snk)
    {
        ArgumentNullException.ThrowIfNull(snk);
        lock (this)
        {
            if (sink != null || snk.connected) throw new IOException("Already connected");
            sink = snk;
            snk.connected = true;
        }
    }

    public override void Write(byte[] b, int off, int len)
    {
        if (closed) throw new IOException("Pipe closed");
        if (sink == null) throw new IOException("Pipe not connected");
        if (len == 0) return;
        sink.Receive(b, off, len);
    }

    public override void WriteByte(byte value) => Write([value], 0, 1);

    public override void Flush() { }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            sink?.ReceivedLast();
        }
        base.Dispose(disposing);
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
