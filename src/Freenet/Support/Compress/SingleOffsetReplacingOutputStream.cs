using Freenet.Compat;

namespace Freenet.Support.Compress;

/// <summary>
/// A filter stream that replaces a single byte at a specific offset when being written to. Used
/// to force the operating system byte in a gzip header. Not thread-safe.
/// </summary>
public class SingleOffsetReplacingOutputStream : FilterOutputStream
{
    private readonly int replacementOffset;
    private readonly byte replacementValue;
    private int currentOffset;

    public SingleOffsetReplacingOutputStream(Stream outputStream, int replacementOffset, int replacementValue) : base(outputStream)
    {
        this.replacementOffset = replacementOffset;
        this.replacementValue = (byte)replacementValue;
    }

    public override void WriteByte(byte b)
    {
        @out.WriteByte(currentOffset == replacementOffset ? replacementValue : b);
        currentOffset++;
    }

    public override void Write(byte[] buffer, int offset, int length)
    {
        if (currentOffset <= replacementOffset && currentOffset + length > replacementOffset)
        {
            int before = replacementOffset - currentOffset;
            @out.Write(buffer, offset, before);
            @out.WriteByte(replacementValue);
            @out.Write(buffer, offset + before + 1, length - before - 1);
        }
        else
        {
            @out.Write(buffer, offset, length);
        }
        currentOffset += length;
    }
}
