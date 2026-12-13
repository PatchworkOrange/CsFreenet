using System.Text;
using Freenet.Compat.Tar;
using Xunit;

namespace Freenet.Compat.Tests;

/// <summary>
/// The tar layout of commons-compress 1.4.1 (fred's site containers): the field encodings below
/// are what its TarUtils produces.
/// </summary>
public class TarArchiveOutputStreamTest
{
    private static string Field(byte[] b, int off, int len) => Encoding.ASCII.GetString(b, off, len);

    [Fact]
    public void HeaderLayout()
    {
        var ms = new MemoryStream();
        var tar = new TarArchiveOutputStream(ms);
        tar.SetLongFileMode(TarArchiveOutputStream.LONGFILE_GNU);
        var e = new TarArchiveEntry("index.html");
        e.SetModTime(0);
        e.SetSize(5);
        tar.PutArchiveEntry(e);
        tar.Write(Encoding.ASCII.GetBytes("hello"), 0, 5);
        tar.CloseArchiveEntry();
        tar.Close();
        byte[] b = ms.ToArray();
        Assert.Equal(10240, b.Length);   // one 20-record block
        Assert.Equal("index.html", Field(b, 0, 10));
        Assert.Equal(0, b[10]);
        Assert.Equal("0100644 ", Field(b, 100, 8));   // mode
        Assert.Equal("0000000 ", Field(b, 108, 8));   // uid
        Assert.Equal("0000000 ", Field(b, 116, 8));   // gid
        Assert.Equal("00000000005 ", Field(b, 124, 12));
        Assert.Equal("00000000000 ", Field(b, 136, 12));
        Assert.Equal((byte)'0', b[156]);
        Assert.Equal("ustar\0", Field(b, 257, 6));
        Assert.Equal("00", Field(b, 263, 2));
        Assert.Equal("0000000 ", Field(b, 329, 8));   // dev major
        // checksum: six octal digits, NUL, space; the sum treats the checksum field as spaces
        long sum = 0;
        for (int i = 0; i < 512; i++) sum += (i >= 148 && i < 156) ? ' ' : b[i];
        Assert.Equal(Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ", Field(b, 148, 8));
        Assert.Equal("hello", Field(b, 512, 5));
        Assert.True(b.Skip(517).All(x => x == 0));
    }

    [Fact]
    public void LongNamesUseGnuLongLink()
    {
        var ms = new MemoryStream();
        var tar = new TarArchiveOutputStream(ms);
        tar.SetLongFileMode(TarArchiveOutputStream.LONGFILE_GNU);
        string name = new string('a', 120) + ".html";
        var e = new TarArchiveEntry(name);
        e.SetSize(0);
        tar.PutArchiveEntry(e);
        tar.CloseArchiveEntry();
        tar.Close();
        byte[] b = ms.ToArray();
        Assert.Equal("././@LongLink", Field(b, 0, 13));
        Assert.Equal((byte)'L', b[156]);
        Assert.Equal("ustar ", Field(b, 257, 6));
        Assert.Equal(" \0", Field(b, 263, 2));
        Assert.Equal(Convert.ToString(name.Length + 1, 8).PadLeft(11, '0') + " ", Field(b, 124, 12));
        Assert.Equal(name, Field(b, 512, name.Length));
        Assert.Equal(0, b[512 + name.Length]);
        // then the real header, its name cut to 100 bytes
        Assert.Equal(name.Substring(0, 100), Field(b, 1024, 100));
    }

    [Fact]
    public void ReadableByDotNetTarReader()
    {
        var ms = new MemoryStream();
        var tar = new TarArchiveOutputStream(ms);
        var e = new TarArchiveEntry("dir/file.txt");
        e.SetSize(3);
        tar.PutArchiveEntry(e);
        tar.Write([1, 2, 3], 0, 3);
        tar.CloseArchiveEntry();
        tar.Finish();
        var r = new System.Formats.Tar.TarReader(new MemoryStream(ms.ToArray()));
        var entry = r.GetNextEntry()!;
        Assert.Equal("dir/file.txt", entry.Name);
        Assert.Equal(3, entry.Length);
    }
}
