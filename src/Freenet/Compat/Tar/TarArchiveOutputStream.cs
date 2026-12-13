namespace Freenet.Compat.Tar;

/// <summary>
/// The part of commons-compress 1.4.1's TarArchiveEntry that fred uses (bundled in freenet-ext).
/// Site containers are tar files whose bytes go into a CHK, so the header layout must be the same.
/// </summary>
public sealed class TarArchiveEntry
{
    public const int DEFAULT_FILE_MODE = 0x81A4;   // 0100644
    public const int DEFAULT_DIR_MODE = 0x41ED;    // 040755
    public const byte LF_NORMAL = (byte)'0';
    public const byte LF_DIR = (byte)'5';
    public const byte LF_GNUTYPE_LONGNAME = (byte)'L';
    internal const string MAGIC_POSIX = "ustar\0";
    internal const string VERSION_POSIX = "00";
    internal const string MAGIC_GNU = "ustar ";
    internal const string VERSION_GNU_SPACE = " \0";

    private readonly string name;
    private readonly int mode;
    private readonly byte linkFlag;
    private long modTime;   // seconds
    private long size;
    private readonly string magic = MAGIC_POSIX;
    private readonly string version = VERSION_POSIX;

    public TarArchiveEntry(string name)
    {
        name = NormalizeFileName(name);
        bool isDir = name.EndsWith('/');
        this.name = name;
        mode = isDir ? DEFAULT_DIR_MODE : DEFAULT_FILE_MODE;
        linkFlag = isDir ? LF_DIR : LF_NORMAL;
        modTime = Java.CurrentTimeMillis() / 1000;
    }

    public TarArchiveEntry(string name, byte linkFlag) : this(name)
    {
        this.linkFlag = linkFlag;
        if (linkFlag == LF_GNUTYPE_LONGNAME)
        {
            magic = MAGIC_GNU;
            version = VERSION_GNU_SPACE;
        }
    }

    public string GetName() => name;

    public long GetSize() => size;

    public void SetSize(long size)
    {
        if (size < 0) throw new ArgumentException("Size is out of range: " + size);
        this.size = size;
    }

    /// <summary>Java's setModTime(long millis).</summary>
    public void SetModTime(long millis) => modTime = millis / 1000;

    public long GetModTimeSeconds() => modTime;

    public bool IsDirectory() => name.EndsWith('/');

    internal int Mode => mode;

    private static string NormalizeFileName(string fileName)
    {
        if (OperatingSystem.IsWindows() && fileName.Length > 2)
        {
            char ch1 = fileName[0], ch2 = fileName[1];
            if (ch2 == ':' && ((ch1 >= 'a' && ch1 <= 'z') || (ch1 >= 'A' && ch1 <= 'Z'))) fileName = fileName.Substring(2);
        }
        fileName = fileName.Replace(Path.DirectorySeparatorChar, '/');
        while (fileName.StartsWith('/')) fileName = fileName.Substring(1);
        return fileName;
    }

    internal void WriteEntryHeader(byte[] outbuf)
    {
        int offset = 0;
        offset = TarUtils.FormatNameBytes(name, outbuf, offset, 100);
        offset = WriteField(mode, outbuf, offset, 8);
        offset = WriteField(0, outbuf, offset, 8);       // uid
        offset = WriteField(0, outbuf, offset, 8);       // gid
        offset = WriteField(size, outbuf, offset, 12);
        offset = WriteField(modTime, outbuf, offset, 12);
        int csOffset = offset;
        for (int c = 0; c < 8; ++c) outbuf[offset++] = (byte)' ';
        outbuf[offset++] = linkFlag;
        offset = TarUtils.FormatNameBytes("", outbuf, offset, 100);   // link name
        offset = TarUtils.FormatAsciiBytes(magic, outbuf, offset, 6);
        offset = TarUtils.FormatAsciiBytes(version, outbuf, offset, 2);
        offset = TarUtils.FormatNameBytes("", outbuf, offset, 32);    // user name
        offset = TarUtils.FormatNameBytes("", outbuf, offset, 32);    // group name
        offset = WriteField(0, outbuf, offset, 8);       // dev major
        offset = WriteField(0, outbuf, offset, 8);       // dev minor
        while (offset < outbuf.Length) outbuf[offset++] = 0;
        long chk = 0;
        foreach (byte b in outbuf) chk += b;
        TarUtils.FormatCheckSumOctalBytes(chk, outbuf, csOffset, 8);
    }

    private static int WriteField(long value, byte[] outbuf, int offset, int length)
    {
        if (value < 0 || value >= (1L << (3 * (length - 1))))
            return TarUtils.FormatLongOctalBytes(0, outbuf, offset, length);
        return TarUtils.FormatLongOctalBytes(value, outbuf, offset, length);
    }
}

internal static class TarUtils
{
    public static int FormatNameBytes(string name, byte[] buf, int offset, int length)
    {
        int len = name.Length;
        byte[] b = JavaURI.JavaUtf8(name);
        while (b.Length > length && len > 0) b = JavaURI.JavaUtf8(name.Substring(0, --len));
        Array.Copy(b, 0, buf, offset, b.Length);
        for (int i = b.Length; i < length; ++i) buf[offset + i] = 0;
        return offset + length;
    }

    public static int FormatAsciiBytes(string s, byte[] buf, int offset, int length)
    {
        int i = 0;
        for (; i < length && i < s.Length; i++) buf[offset + i] = (byte)s[i];
        for (; i < length; i++) buf[offset + i] = 0;
        return offset + length;
    }

    public static int FormatLongOctalBytes(long value, byte[] buf, int offset, int length)
    {
        int idx = length - 1;
        FormatUnsignedOctalString(value, buf, offset, idx);
        buf[offset + idx] = (byte)' ';
        return offset + length;
    }

    public static void FormatUnsignedOctalString(long value, byte[] buffer, int offset, int length)
    {
        int remaining = length - 1;
        if (value == 0)
        {
            buffer[offset + remaining--] = (byte)'0';
        }
        else
        {
            long val = value;
            for (; remaining >= 0 && val != 0; --remaining)
            {
                buffer[offset + remaining] = (byte)('0' + (val & 7));
                val = (long)((ulong)val >> 3);
            }
            if (val != 0) throw new ArgumentException(value + " will not fit in octal number buffer of length " + length);
        }
        for (; remaining >= 0; --remaining) buffer[offset + remaining] = (byte)'0';
    }

    public static int FormatCheckSumOctalBytes(long value, byte[] buf, int offset, int length)
    {
        int idx = length - 2;
        FormatUnsignedOctalString(value, buf, offset, idx);
        buf[offset + idx++] = 0;
        buf[offset + idx] = (byte)' ';
        return offset + length;
    }
}

/// <summary>
/// commons-compress 1.4.1's TarArchiveOutputStream with its defaults (512-byte records, 10240-byte
/// blocks, the last block padded with zeros) and GNU long names, as fred's ContainerInserter uses it.
/// </summary>
public sealed class TarArchiveOutputStream : Stream
{
    public const int LONGFILE_ERROR = 0;
    public const int LONGFILE_TRUNCATE = 1;
    public const int LONGFILE_GNU = 2;
    private const int RECORD = 512;
    private const int BLOCK = RECORD * 20;
    private const long MAXSIZE = 0x1FFFFFFFFL;   // 077777777777

    private readonly Stream @out;
    private readonly byte[] blockBuffer = new byte[BLOCK];
    private int currRecIdx;
    private readonly byte[] recordBuf = new byte[RECORD];
    private readonly byte[] assemBuf = new byte[RECORD];
    private int assemLen;
    private long currSize, currBytes;
    private string? currName;
    private int longFileMode = LONGFILE_ERROR;
    private bool closed, haveUnclosedEntry, finished;

    public TarArchiveOutputStream(Stream os)
    {
        @out = os;
    }

    public void SetLongFileMode(int mode) => longFileMode = mode;

    public void PutArchiveEntry(TarArchiveEntry entry)
    {
        if (finished) throw new IOException("Stream has already been finished");
        string entryName = entry.GetName();
        byte[] nameBytes = JavaURI.JavaUtf8(entryName);
        if (nameBytes.Length >= 100)
        {
            if (longFileMode == LONGFILE_GNU)
            {
                var longLinkEntry = new TarArchiveEntry("././@LongLink", TarArchiveEntry.LF_GNUTYPE_LONGNAME);
                longLinkEntry.SetSize(nameBytes.Length + 1);
                PutArchiveEntry(longLinkEntry);
                Write(nameBytes, 0, nameBytes.Length);
                Write([0], 0, 1);
                CloseArchiveEntry();
            }
            else if (longFileMode != LONGFILE_TRUNCATE)
            {
                throw new InvalidOperationException("file name '" + entryName + "' is too long ( > 100 bytes)");
            }
        }
        FailForBigNumber("entry size", entry.GetSize(), MAXSIZE);
        FailForBigNumber("last modification time", entry.GetModTimeSeconds(), MAXSIZE);
        entry.WriteEntryHeader(recordBuf);
        WriteRecord(recordBuf, 0);
        currBytes = 0;
        currSize = entry.IsDirectory() ? 0 : entry.GetSize();
        currName = entryName;
        haveUnclosedEntry = true;
    }

    private static void FailForBigNumber(string field, long value, long maxValue)
    {
        if (value < 0 || value > maxValue)
            throw new InvalidOperationException(field + " '" + value + "' is too big ( > " + maxValue + " )");
    }

    public void CloseArchiveEntry()
    {
        if (finished) throw new IOException("Stream has already been finished");
        if (!haveUnclosedEntry) throw new IOException("No current entry to close");
        if (assemLen > 0)
        {
            for (int i = assemLen; i < assemBuf.Length; ++i) assemBuf[i] = 0;
            WriteRecord(assemBuf, 0);
            currBytes += assemLen;
            assemLen = 0;
        }
        if (currBytes < currSize)
            throw new IOException("entry '" + currName + "' closed at '" + currBytes + "' before the '" + currSize + "' bytes specified in the header were written");
        haveUnclosedEntry = false;
    }

    public override void Write(byte[] wBuf, int wOffset, int numToWrite)
    {
        if (currBytes + numToWrite > currSize)
            throw new IOException("request to write '" + numToWrite + "' bytes exceeds size in header of '" + currSize + "' bytes for entry '" + currName + "'");
        if (assemLen > 0)
        {
            if (assemLen + numToWrite >= RECORD)
            {
                int aLen = RECORD - assemLen;
                Array.Copy(assemBuf, 0, recordBuf, 0, assemLen);
                Array.Copy(wBuf, wOffset, recordBuf, assemLen, aLen);
                WriteRecord(recordBuf, 0);
                currBytes += RECORD;
                wOffset += aLen;
                numToWrite -= aLen;
                assemLen = 0;
            }
            else
            {
                Array.Copy(wBuf, wOffset, assemBuf, assemLen, numToWrite);
                assemLen += numToWrite;
                numToWrite = 0;
            }
        }
        while (numToWrite > 0)
        {
            if (numToWrite < RECORD)
            {
                Array.Copy(wBuf, wOffset, assemBuf, assemLen, numToWrite);
                assemLen += numToWrite;
                break;
            }
            WriteRecord(wBuf, wOffset);
            currBytes += RECORD;
            numToWrite -= RECORD;
            wOffset += RECORD;
        }
    }

    private void WriteRecord(byte[] buf, int offset)
    {
        if (currRecIdx >= BLOCK / RECORD) WriteBlock();
        Array.Copy(buf, offset, blockBuffer, currRecIdx * RECORD, RECORD);
        currRecIdx++;
    }

    private void WriteBlock()
    {
        @out.Write(blockBuffer, 0, BLOCK);
        @out.Flush();
        currRecIdx = 0;
        Array.Clear(blockBuffer);
    }

    public void Finish()
    {
        if (finished) throw new IOException("This archive has already been finished");
        if (haveUnclosedEntry) throw new IOException("This archives contains unclosed entries.");
        Array.Clear(recordBuf);
        WriteRecord(recordBuf, 0);
        WriteRecord(recordBuf, 0);
        if (currRecIdx > 0) WriteBlock();
        finished = true;
    }

    public override void Close()
    {
        if (!finished) Finish();
        if (!closed)
        {
            if (currRecIdx > 0) WriteBlock();
            @out.Close();
            closed = true;
        }
        base.Close();
    }

    public override void Flush() => @out.Flush();
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
