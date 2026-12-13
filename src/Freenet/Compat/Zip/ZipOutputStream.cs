using System.IO.Compression;

namespace Freenet.Compat.Zip;

/// <summary>java.util.zip.ZipEntry (name and time only).</summary>
public sealed class ZipEntry(string name)
{
    public string Name { get; } = name;
    public long Time { get; private set; } = Java.CurrentTimeMillis();

    public void SetTime(long millis) => Time = millis;

    public string GetName() => Name;
}

/// <summary>
/// java.util.zip.ZipOutputStream on System.IO.Compression. NOT byte-identical to Java's output
/// (headers, extra fields and deflate output differ); fred only builds ZIP containers when asked
/// for ARCHIVE_TYPE.ZIP, and its own site inserters always use TAR.
/// </summary>
public sealed class ZipOutputStream : Stream
{
    private readonly ZipArchive archive;
    private Stream? current;

    public ZipOutputStream(Stream os)
    {
        archive = new ZipArchive(os, ZipArchiveMode.Create, leaveOpen: false);
    }

    public void PutNextEntry(ZipEntry e)
    {
        CloseEntry();
        var entry = archive.CreateEntry(e.Name, CompressionLevel.Optimal);
        // DOS times start in 1980; Java writes times before that as 1980-01-01 too.
        var t = DateTimeOffset.FromUnixTimeMilliseconds(Math.Max(e.Time, 315532800000L));
        entry.LastWriteTime = t;
        current = entry.Open();
    }

    public void CloseEntry()
    {
        current?.Dispose();
        current = null;
    }

    public override void Write(byte[] buffer, int offset, int count) =>
        (current ?? throw new IOException("no current ZIP entry")).Write(buffer, offset, count);

    public override void Close()
    {
        CloseEntry();
        archive.Dispose();
        base.Close();
    }

    public override void Flush() { }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
