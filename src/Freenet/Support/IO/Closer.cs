namespace Freenet.Support.IO;

/// <summary>
/// Closes things, logging rather than throwing on failure. Converted from freenet.support.io.Closer.
/// Deprecated in Java in favour of try-with-resources; prefer <c>using</c> in C#.
/// </summary>
[Obsolete("Use 'using' statements instead.")]
public static class Closer
{
    /// <summary>Closes the given stream/reader/writer/zip file (any IDisposable), ignoring null.</summary>
    public static void Close(IDisposable closable)
    {
        if (closable == null) return;
        try
        {
            closable.Dispose();
        }
        catch (IOException e)
        {
            Logger.Error(typeof(Closer), "Error during close() on " + closable, e);
        }
    }
}

/// <summary>Converted from freenet.support.io.RandomAccessFileOutputStream: a write-only view of a RandomAccessFile (FileStream).</summary>
public class RandomAccessFileOutputStream : Stream
{
    internal readonly FileStream raf;

    public RandomAccessFileOutputStream(FileStream raf)
    {
        this.raf = raf;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => raf.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void WriteByte(byte value) => raf.WriteByte(value);
    public override void Write(byte[] buf, int offset, int length) => raf.Write(buf, offset, length);

    protected override void Dispose(bool disposing)
    {
        if (disposing) raf.Dispose();
        base.Dispose(disposing);
    }
}
