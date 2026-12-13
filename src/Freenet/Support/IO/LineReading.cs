using Freenet.Compat;

namespace Freenet.Support.IO;

/// <summary>Converted from freenet.support.io.LineReader.</summary>
public interface ILineReader
{
    /// <summary>Read a \n or \r\n terminated line of UTF-8 or ISO-8859-1.</summary>
    /// <param name="maxLength">The maximum length of a line. If a line is longer than this, we throw <see cref="TooLongException"/>.</param>
    /// <param name="bufferSize">The initial size of the read buffer.</param>
    /// <param name="utf">If true, read as UTF-8, if false, read as ISO-8859-1.</param>
    /// <returns>The line, or null at end of stream.</returns>
    string ReadLine(int maxLength, int bufferSize, bool utf);
}

/// <summary>Converted from freenet.support.io.Readers: adapters producing ILineReaders.</summary>
public static class Readers
{
    /// <summary>A LineReader backed by a TextReader (ReadLine handles \n, \r and \r\n like BufferedReader).</summary>
    public static ILineReader FromBufferedReader(TextReader br) => new DelegateLineReader((_, _, _) => br.ReadLine());

    /// <summary>A LineReader that returns the given lines in order, then null.</summary>
    public static ILineReader FromStringArray(string[] lines)
    {
        int currentLine = -1;
        return new DelegateLineReader((_, _, _) => ++currentLine < lines.Length ? lines[currentLine] : null);
    }

    private sealed class DelegateLineReader : ILineReader
    {
        private readonly Func<int, int, bool, string> f;
        public DelegateLineReader(Func<int, int, bool, string> f) => this.f = f;
        public string ReadLine(int maxLength, int bufferSize, bool utf) => f(maxLength, bufferSize, utf);
    }
}

/// <summary>Converted from freenet.support.io.TooLongException: a line exceeded the maximum length.</summary>
public class TooLongException : IOException
{
    public TooLongException(string s) : base(s) { }
}

/// <summary>
/// A filter stream which can read lines. Converted from freenet.support.io.LineReadingInputStream.
/// When the underlying stream is seekable, it reads in blocks and seeks back (Java used mark/reset);
/// otherwise it reads byte by byte so it never consumes past the line terminator.
/// </summary>
public class LineReadingInputStream : Stream, ILineReader
{
    protected readonly Stream @in;

    public LineReadingInputStream(Stream @in)
    {
        this.@in = @in;
    }

    public override bool CanRead => true;
    public override bool CanSeek => @in.CanSeek;
    public override bool CanWrite => false;
    public override long Length => @in.Length;
    public override long Position { get => @in.Position; set => @in.Position = value; }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => @in.Read(buffer, offset, count);
    public override int ReadByte() => @in.ReadByte();
    public override long Seek(long offset, SeekOrigin origin) => @in.Seek(offset, origin);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <summary>InputStream.skip(): skips up to n bytes, returning how many were skipped.</summary>
    public long Skip(long n)
    {
        if (n <= 0) return 0;
        if (@in.CanSeek)
        {
            long remaining = @in.Length - @in.Position;
            long s = System.Math.Min(n, remaining);
            @in.Seek(s, SeekOrigin.Current);
            return s;
        }
        var buf = new byte[(int)System.Math.Min(n, 8192)];
        long total = 0;
        while (total < n)
        {
            int r = @in.Read(buf, 0, (int)System.Math.Min(buf.Length, n - total));
            if (r <= 0) break;
            total += r;
        }
        return total;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) @in.Dispose();
        base.Dispose(disposing);
    }

    private static string Decode(byte[] buf, int len, bool utf) =>
        utf ? Java.Utf8.GetString(buf, 0, len) : Java.Latin1.GetString(buf, 0, len);

    /// <inheritdoc />
    public virtual string ReadLine(int maxLength, int bufferSize, bool utf)
    {
        if (maxLength < 1) return null;
        if (maxLength <= bufferSize) bufferSize = maxLength + 1; // Buffer too big, shrink it (add 1 for the optional \r)
        if (!@in.CanSeek) return ReadLineWithoutMarking(maxLength, bufferSize, utf);
        var buf = new byte[System.Math.Max(System.Math.Min(128, maxLength), System.Math.Min(1024, bufferSize))];
        int ctr = 0;
        long mark = @in.Position; // in case we have both a \r and a \n
        while (true)
        {
            int x = @in.Read(buf, ctr, buf.Length - ctr);
            if (x <= 0)
            {
                if (ctr == 0) return null;
                return Decode(buf, ctr, utf);
            }
            // REDFLAG this is definitely safe with the above charsets, it may not be safe with some wierd ones.
            int end = ctr + x;
            for (; ctr < end; ctr++)
            {
                if (buf[ctr] == '\n')
                {
                    string toReturn = "";
                    if (ctr != 0)
                    {
                        bool removeCR = buf[ctr - 1] == '\r';
                        toReturn = Decode(buf, removeCR ? ctr - 1 : ctr, utf);
                    }
                    @in.Position = mark + ctr + 1;
                    return toReturn;
                }
                if (ctr >= maxLength)
                    throw new TooLongException("We reached maxLength=" + maxLength + " parsing\n " + HexUtil.BytesToHex(buf, 0, ctr) + "\n" + Decode(buf, ctr, utf));
            }
            if (buf.Length < maxLength + 2 && buf.Length - ctr < bufferSize)
            {
                var newBuf = new byte[System.Math.Min(buf.Length * 2, maxLength + 2)];
                Array.Copy(buf, 0, newBuf, 0, ctr);
                buf = newBuf;
            }
        }
    }

    protected string ReadLineWithoutMarking(int maxLength, int bufferSize, bool utf)
    {
        if (maxLength < bufferSize) bufferSize = maxLength + 1; // Buffer too big, shrink it (add 1 for the optional \r)
        var buf = new byte[System.Math.Max(System.Math.Min(128, maxLength), System.Math.Min(1024, bufferSize))];
        int ctr = 0;
        while (true)
        {
            int x = @in.ReadByte();
            if (x == -1)
            {
                if (ctr == 0) return null;
                return Decode(buf, ctr, utf);
            }
            // REDFLAG this is definitely safe with the above charsets, it may not be safe with some wierd ones.
            if (x == '\n')
            {
                if (ctr == 0) return "";
                if (buf[ctr - 1] == '\r') ctr--;
                return Decode(buf, ctr, utf);
            }
            if (ctr >= maxLength)
                throw new TooLongException("We reached maxLength=" + maxLength + " parsing\n " + HexUtil.BytesToHex(buf, 0, ctr) + "\n" + Decode(buf, ctr, utf));
            if (ctr >= buf.Length) Array.Resize(ref buf, System.Math.Min(buf.Length * 2, maxLength));
            buf[ctr++] = (byte)x;
        }
    }
}

/// <summary>Thrown when an object cannot be resumed after a restart. Converted from freenet.support.io.ResumeFailedException.</summary>
public class ResumeFailedException : Exception
{
    public ResumeFailedException(string message) : base(message) { }
    public ResumeFailedException(Exception e) : base(e.ToString(), e) { }
}
