using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Freenet.Client;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.Mathematics;

namespace Freenet.Support.IO;

/// <summary>
/// File utilities. Converted from freenet.support.io.FileUtil. Java's java.io.File is represented
/// as a path string throughout the C# port.
/// </summary>
public static partial class FileUtil
{
    public const int BUFFER_SIZE = 32 * 1024;

    private static readonly JavaRandom SEED_GENERATOR = MersenneTwister.CreateSynchronized(NodeStarter.GetGlobalSecureRandom().GenerateSeed(32));

    /// <summary>Returns a line reading stream for the content of <paramref name="logfile"/>, skipping to the last <paramref name="byteLimit"/> bytes.</summary>
    public static LineReadingInputStream GetLogTailReader(FileInfo logfile, long byteLimit) => GetLogTailReader(logfile.FullName, byteLimit);

    public static LineReadingInputStream GetLogTailReader(string logfile, long byteLimit)
    {
        long length = new FileInfo(logfile).Length;
        long skip = 0;
        if (length > byteLimit) skip = length - byteLimit;
        FileStream fis = null;
        LineReadingInputStream lis = null;
        try
        {
            fis = new FileStream(logfile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            lis = new LineReadingInputStream(fis);
            if (skip > 0)
            {
                lis.Skip(skip);
                lis.ReadLine(100000, 200, true);
            }
        }
        catch (IOException)
        {
            lis?.Dispose();
            fis?.Dispose();
            throw;
        }
        return lis;
    }

    public enum OperatingSystem
    {
        Unknown, // Special-cased in filename sanitising code.
        MacOS, // OS/X in that it can run scripts.
        Linux,
        FreeBSD,
        GenericUnix,
        Windows,
    }

    public static bool IsWindows(this OperatingSystem os) => os == OperatingSystem.Windows;
    public static bool IsMac(this OperatingSystem os) => os == OperatingSystem.MacOS;
    public static bool IsUnix(this OperatingSystem os) => os is OperatingSystem.MacOS or OperatingSystem.Linux or OperatingSystem.FreeBSD or OperatingSystem.GenericUnix;

    public enum CPUArchitecture
    {
        Unknown,
        X86,
        X86_64,
        PPC_32,
        PPC_64,
        ARM,
        SPARC,
        IA64,
        // .NET-only addition: 64-bit ARM is a first-class .NET target.
        ARM64,
    }

    public static readonly OperatingSystem detectedOS = DetectOperatingSystem();
    public static readonly CPUArchitecture detectedArch = DetectCPUArchitecture();
    private static readonly Encoding fileNameCharset = GetFileEncodingCharset();

    private static volatile bool logMINOR;

    static FileUtil()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(FileUtil))));
    }

    private static OperatingSystem DetectOperatingSystem()
    {
        try
        {
            if (System.OperatingSystem.IsWindows()) return OperatingSystem.Windows;
            if (System.OperatingSystem.IsMacOS()) return OperatingSystem.MacOS;
            if (System.OperatingSystem.IsLinux()) return OperatingSystem.Linux;
            if (System.OperatingSystem.IsFreeBSD()) return OperatingSystem.FreeBSD;
            if (Path.DirectorySeparatorChar == '/') return OperatingSystem.GenericUnix;
            if (Path.DirectorySeparatorChar == '\\') return OperatingSystem.Windows;
            Logger.Error(typeof(FileUtil), "Unknown operating system:" + RuntimeInformation.OSDescription);
        }
        catch (Exception t)
        {
            Logger.Error(typeof(FileUtil), "Operating system detection failed", t);
        }
        return OperatingSystem.Unknown;
    }

    private static CPUArchitecture DetectCPUArchitecture()
    {
        try
        {
            return RuntimeInformation.OSArchitecture switch
            {
                Architecture.X86 => CPUArchitecture.X86,
                Architecture.X64 => CPUArchitecture.X86_64,
                Architecture.Arm => CPUArchitecture.ARM,
                Architecture.Arm64 => CPUArchitecture.ARM64,
                Architecture.Ppc64le => CPUArchitecture.PPC_64,
                _ => CPUArchitecture.Unknown,
            };
        }
        catch (Exception t)
        {
            Logger.Error(typeof(FileUtil), "CPU architecture detection failed", t);
        }
        return CPUArchitecture.Unknown;
    }

    /// <summary>Detects the encoding used for file names (Java's file.encoding). .NET file APIs are Unicode, so this is UTF-8.</summary>
    public static Encoding GetFileEncodingCharset() => Java.Utf8;

    /// <summary>Round up a value to the next multiple of a power of 2.</summary>
    private static long Roundup_2n(long val, int blocksize)
    {
        int mask = blocksize - 1;
        return (val + mask) & ~mask;
    }

    /// <summary>Guesstimate real disk usage for a file with a given filename, of a given length.</summary>
    public static long EstimateUsage(string file, long flen)
    {
        // It's possible that none of these assumptions are accurate for any filesystem; this is
        // intended to be a plausible worst case.
        // Assume 4kB clusters for calculating block usage (NTFS)
        long blockUsage = Roundup_2n(flen, 4096);
        // Assume 512 byte filename entries, with 100 bytes overhead, for filename overhead (NTFS)
        string filename = Path.GetFileName(file);
        int nameLength = 100 + System.Math.Max(Encoding.BigEndianUnicode.GetByteCount(filename) + 2, Java.GetUtf8Bytes(filename).Length);
        long filenameUsage = Roundup_2n(nameLength, 512);
        // Assume 50 bytes per block tree overhead with 1kB blocks (reiser3 worst case)
        long extra = (Roundup_2n(flen, 1024) / 1024) * 50;
        return blockUsage + filenameUsage + extra;
    }

    /// <summary>Is possParent a parent of filename? Checks both the original and canonical forms.</summary>
    public static bool IsParent(string poss, string filename)
    {
        string canon = GetCanonicalFile(poss);
        string canonFile = GetCanonicalFile(filename);
        if (IsParentInner(poss, filename)) return true; // easy case
        if (IsParentInner(poss, canonFile)) return true;
        if (IsParentInner(canon, filename)) return true;
        if (IsParentInner(canon, canonFile)) return true;
        return false;
    }

    private static bool IsParentInner(string possParent, string filename)
    {
        while (true)
        {
            if (PathEquals(filename, possParent)) return true;
            filename = Path.GetDirectoryName(filename);
            if (string.IsNullOrEmpty(filename)) return false;
        }
    }

    private static bool PathEquals(string a, string b)
    {
        a = Path.TrimEndingDirectorySeparator(a);
        b = Path.TrimEndingDirectorySeparator(b);
        return string.Equals(a, b, System.OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>Absolute, canonical form of the path (symlinks resolved where possible; lower-cased on Windows, as in Java).</summary>
    public static string GetCanonicalFile(string file)
    {
        // Having some problems storing File's in db4o ...
        // It would start up, and canonicalise a file with path "/var/lib/freenet-experimental/persistent-temp-24374"
        // to /var/lib/freenet-experimental/var/lib/freenet-experimental/persistent-temp-24374
        // (where /var/lib/freenet-experimental is the current working dir)
        // Regenerating from path worked. So do that here.
        // And yes, it's voodoo.
        string name = file;
        if (Path.PathSeparator == '\\') name = name.ToLowerInvariant(); // (Never true; kept for parity with the Java check.)
        string result;
        try
        {
            result = Path.GetFullPath(name);
            var info = new FileInfo(result);
            var target = info.Exists ? info.ResolveLinkTarget(true) : null;
            if (target != null) result = target.FullName;
        }
        catch (Exception)
        {
            result = Path.GetFullPath(name);
        }
        return result;
    }

    /// <summary>Reads the entire file as UTF-8.</summary>
    public static StringBuilder ReadUTF(string file) => ReadUTF(file, 0);

    /// <summary>Reads the file as UTF-8, starting at the given byte offset.</summary>
    public static StringBuilder ReadUTF(string file, long offset)
    {
        using var fis = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ReadUTF(fis, offset);
    }

    public static StringBuilder ReadUTF(Stream stream) => ReadUTF(stream, 0);

    /// <summary>Reads the stream as UTF-8 after skipping offset bytes. The stream is closed afterwards (as in Java).</summary>
    public static StringBuilder ReadUTF(Stream stream, long offset)
    {
        SkipFully(stream, offset);
        using var reader = new StreamReader(stream, Java.Utf8, false);
        var result = new StringBuilder();
        var buf = new char[4096];
        int length;
        while ((length = reader.Read(buf, 0, buf.Length)) > 0) result.Append(buf, 0, length);
        return result;
    }

    /// <summary>Skip exactly skip bytes, or throw.</summary>
    public static void SkipFully(Stream @is, long skip)
    {
        long skipped = 0;
        var buf = skip > 0 && !@is.CanSeek ? new byte[(int)System.Math.Min(skip, 8192)] : null;
        while (skipped < skip)
        {
            long x;
            if (@is.CanSeek)
            {
                long avail = @is.Length - @is.Position;
                x = System.Math.Min(avail, skip - skipped);
                if (x > 0) @is.Seek(x, SeekOrigin.Current);
            }
            else
            {
                x = @is.Read(buf, 0, (int)System.Math.Min(buf.Length, skip - skipped));
            }
            if (x <= 0) throw new IOException("Unable to skip " + (skip - skipped) + " bytes");
            skipped += x;
        }
    }

    /// <summary>Write input to a temp file in the target's directory, then move it over target.</summary>
    public static bool WriteTo(Stream input, string target)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(target)) ?? ".";
        string file = CreateTempFile("temp", ".tmp", dir);
        if (logMINOR) Logger.Minor(typeof(FileUtil), "Writing to " + file + " to be renamed to " + target);
        // NOTE: the Java code writes to the target directly (a long-standing bug) and then moves the
        // empty temp file over it. Writing to the temp file, as clearly intended, is the fix.
        using (var fos = new FileStream(file, FileMode.Create, FileAccess.Write))
        {
            Copy(input, fos, -1);
        }
        if (!MoveTo(file, target))
        {
            File.Delete(file);
            return false;
        }
        return true;
    }

    [Obsolete("use MoveTo(string, string) or MoveTo(string, string, bool)")]
    public static bool RenameTo(string orig, string dest) => MoveTo(orig, dest);

    /// <summary>Move a file; returns false if dest exists and overwrite is false.</summary>
    public static bool MoveTo(string orig, string dest, bool overwrite)
    {
        if (!overwrite && (File.Exists(dest) || Directory.Exists(dest))) return false;
        return MoveTo(orig, dest);
    }

    /// <summary>Moves a file, overwriting the destination if it exists (atomically where the OS allows).</summary>
    public static bool MoveTo(string orig, string dest)
    {
        try
        {
            if (Directory.Exists(orig)) Directory.Move(orig, dest);
            else File.Move(orig, dest, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Error(typeof(FileUtil), "Could not move " + orig + " to " + dest + ": " + e);
            return false;
        }
        return true;
    }

    /// <summary>Sanitizes the given filename to be valid on the given operating system.</summary>
    /// <param name="extraChars">Additional characters to replace (with a space, or '_'/'-' if space is itself in extraChars).</param>
    public static string SanitizeFileName(string fileName, OperatingSystem targetOS, string extraChars)
    {
        // Filter out any characters which do not exist in the charset.
        string buffer = fileNameCharset.GetString(fileNameCharset.GetBytes(fileName)); // Charset are thread-safe
        var sb = new StringBuilder(fileName.Length + 1);

        switch (targetOS)
        {
            case OperatingSystem.Unknown:
            case OperatingSystem.MacOS:
            case OperatingSystem.Linux:
            case OperatingSystem.FreeBSD:
            case OperatingSystem.GenericUnix:
            case OperatingSystem.Windows:
                break;
            default:
                Logger.Error(typeof(FileUtil), "Unsupported operating system: " + targetOS);
                targetOS = OperatingSystem.Unknown;
                break;
        }

        char def = ' ';
        if (extraChars.IndexOf(' ') != -1)
        {
            def = '_';
            if (extraChars.IndexOf(def) != -1)
            {
                def = '-';
                if (extraChars.IndexOf(def) != -1) throw new ArgumentException("What do you want me to use instead of spaces???");
            }
        }

        foreach (char c in buffer)
        {
            if (extraChars.IndexOf(c) != -1)
            {
                sb.Append(def);
                continue;
            }
            // Control characters and whitespace are converted to space for all OS.
            // We do not check for the file separator character because it is included in each OS list of reserved characters.
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Control || Java.IsWhitespace(c))
            {
                sb.Append(def);
                continue;
            }
            if (targetOS == OperatingSystem.Unknown || targetOS.IsWindows())
            {
                if (StringValidityChecker.IsWindowsReservedPrintableFilenameCharacter(c))
                {
                    sb.Append(def);
                    continue;
                }
            }
            if (targetOS == OperatingSystem.Unknown || targetOS.IsMac())
            {
                if (StringValidityChecker.IsMacOSReservedPrintableFilenameCharacter(c))
                {
                    sb.Append(def);
                    continue;
                }
            }
            if (targetOS == OperatingSystem.Unknown || targetOS.IsUnix())
            {
                if (StringValidityChecker.IsUnixReservedPrintableFilenameCharacter(c))
                {
                    sb.Append(def);
                    continue;
                }
            }
            // Nothing found, we can append the character
            sb.Append(c);
        }

        // In windows, the last character of a filename may not be space or dot. We cut them off
        if (targetOS == OperatingSystem.Unknown || targetOS.IsWindows())
        {
            int lastCharIndex = sb.Length - 1;
            while (lastCharIndex >= 0)
            {
                char lastChar = sb[lastCharIndex];
                if (lastChar == ' ' || lastChar == '.') sb.Remove(lastCharIndex--, 1);
                else break;
            }
        }

        // Now the filename might be one of the reserved filenames in Windows (CON etc.) and we must replace it if it is...
        if (targetOS == OperatingSystem.Unknown || targetOS.IsWindows())
        {
            if (StringValidityChecker.IsWindowsReservedFilename(sb.ToString())) sb.Insert(0, '_');
        }

        if (sb.Length == 0) sb.Append("Invalid filename"); // TODO: L10n

        return sb.ToString().JavaTrim(); // Trim leading and trailing whitespace.
    }

    public static string Sanitize(string fileName) => SanitizeFileName(fileName, detectedOS, "");

    public static string SanitizeFileNameWithExtras(string fileName, string extraChars) => SanitizeFileName(fileName, detectedOS, extraChars);

    /// <summary>Sanitize a filename and force an extension matching the MIME type.</summary>
    public static string Sanitize(string filename, string mimeType)
    {
        filename = Sanitize(filename);
        if (mimeType == null) return filename;
        return DefaultMIMETypes.ForceExtension(filename, mimeType);
    }

    /// <summary>Find the length of an input stream by reading it to the end.</summary>
    public static long FindLength(Stream source)
    {
        long length = 0;
        var buffer = new byte[BUFFER_SIZE];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0) length += read;
        return length;
    }

    /// <summary>Copies length bytes from source to destination (-1 = until end of stream).</summary>
    /// <exception cref="EOFException">If the stream ends before length bytes were copied.</exception>
    public static void Copy(Stream source, Stream destination, long length)
    {
        long remaining = length == -1 ? long.MaxValue : length;
        var buffer = new byte[(int)System.Math.Min(remaining, BUFFER_SIZE)];
        int read;
        while (remaining > 0 && (read = source.Read(buffer, 0, (int)System.Math.Min(remaining, BUFFER_SIZE))) > 0)
        {
            destination.Write(buffer, 0, read);
            remaining -= read;
        }
        if (remaining > 0 && length != -1) throw new EOFException("stream reached eof");
    }

    /// <summary>Delete everything in a directory (overwriting files with random data first), and the directory itself.</summary>
    public static bool SecureDeleteAll(string wd)
    {
        if (!Directory.Exists(wd))
        {
            Console.Error.WriteLine("DELETING FILE " + wd);
            try
            {
                SecureDelete(wd);
            }
            catch (IOException e)
            {
                Logger.Error(typeof(FileUtil), "Could not delete file: " + wd, e);
                return false;
            }
        }
        else
        {
            bool success = true;
            foreach (string subfile in Directory.EnumerateFileSystemEntries(wd)) success &= SecureDeleteAll(subfile);
            try { Directory.Delete(wd); }
            catch (Exception) { Logger.Error(typeof(FileUtil), "Could not delete directory: " + wd); }
            return success;
        }
        return true;
    }

    /// <summary>Delete everything in a directory, and the directory itself. Only works on writable files.</summary>
    public static bool RemoveAll(string wd)
    {
        if (!Directory.Exists(wd))
        {
            Console.Error.WriteLine("DELETING FILE " + wd);
            try { File.Delete(wd); }
            catch (Exception) { }
            if (File.Exists(wd))
            {
                Logger.Error(typeof(FileUtil), "Could not delete file: " + wd);
                return false;
            }
        }
        else
        {
            bool success = true;
            foreach (string subfile in Directory.EnumerateFileSystemEntries(wd)) success &= RemoveAll(subfile);
            try { Directory.Delete(wd); }
            catch (Exception) { Logger.Error(typeof(FileUtil), "Could not delete directory: " + wd); }
            return success;
        }
        return true;
    }

    /// <summary>Overwrite the file with random data, flush to disk, then delete it.</summary>
    public static void SecureDelete(string file)
    {
        // FIXME somebody who understands these things should have a look at this...
        if (!File.Exists(file)) return;
        long size = new FileInfo(file).Length;
        if (size > 0)
        {
            Console.WriteLine("Securely deleting " + file + " which is of length " + size + " bytes...");
            try
            {
                using var raf = new FileStream(file, FileMode.Open, FileAccess.ReadWrite);
                raf.Seek(0, SeekOrigin.Begin);
                Fill(raf, size);
                raf.Flush(flushToDisk: true);
            }
            catch (IOException)
            {
                // Ignore; delete below.
            }
        }
        try { File.Delete(file); }
        catch (Exception) { }
        if (File.Exists(file))
        {
            Logger.Error(typeof(FileUtil), "Could not securely delete file: " + file);
            throw new IOException("Unable to delete file " + file);
        }
    }

    [Obsolete]
    public static void SecureDelete(string file, JavaRandom random) => SecureDelete(file);

    /// <summary>Set owner-only read/write permissions.</summary>
    public static bool SetOwnerRW(string f) => SetOwnerPerm(f, true, true, false);

    /// <summary>Set owner-only read/write/execute permissions.</summary>
    public static bool SetOwnerRWX(string f) => SetOwnerPerm(f, true, true, true);

    /// <summary>
    /// Set permissions so only the owner has the given rights. On Unix this sets the mode bits; on
    /// Windows (no POSIX modes) only the read-only attribute can be expressed, as in Java.
    /// </summary>
    public static bool SetOwnerPerm(string f, bool r, bool w, bool x)
    {
        try
        {
            if (System.OperatingSystem.IsWindows())
            {
                var attrs = File.GetAttributes(f);
                attrs = w ? attrs & ~FileAttributes.ReadOnly : attrs | FileAttributes.ReadOnly;
                File.SetAttributes(f, attrs);
                return true;
            }
            UnixFileMode mode = UnixFileMode.None;
            if (r) mode |= UnixFileMode.UserRead;
            if (w) mode |= UnixFileMode.UserWrite;
            if (x) mode |= UnixFileMode.UserExecute;
            File.SetUnixFileMode(f, mode);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Are two paths the same file? Compares canonical forms.</summary>
    public static bool Equals(string a, string b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == b) return true;
        return PathEquals(GetCanonicalFile(a), GetCanonicalFile(b));
    }

    /// <summary>Create a temporary file in the given directory (current directory if null). Returns its path.</summary>
    public static string CreateTempFile(string prefix, string suffix, string directory)
    {
        directory ??= ".";
        if (prefix.Length < 3) prefix += "-TMP"; // File.createTempFile requires the prefix to have at least length 3
        suffix ??= ".tmp";
        for (int attempt = 0; ; attempt++)
        {
            // Java uses a random long; keep the same shape of name.
            long n = RandomNumberGenerator.GetInt32(int.MaxValue) * (long)int.MaxValue + RandomNumberGenerator.GetInt32(int.MaxValue);
            string path = Path.Combine(directory, prefix + n.ToString(CultureInfo.InvariantCulture) + suffix);
            try
            {
                using (new FileStream(path, FileMode.CreateNew, FileAccess.Write)) { }
                return path;
            }
            catch (IOException) when (File.Exists(path) && attempt < 100)
            {
                // name collision; retry
            }
        }
    }

    /// <summary>Copy a file, replacing the target and copying attributes where possible.</summary>
    public static bool CopyFile(string copyFrom, string copyTo)
    {
        try
        {
            File.Copy(copyFrom, copyTo, overwrite: true);
            try
            {
                File.SetLastWriteTimeUtc(copyTo, File.GetLastWriteTimeUtc(copyFrom));
                File.SetAttributes(copyTo, File.GetAttributes(copyFrom));
            }
            catch (Exception) { /* best effort, like COPY_ATTRIBUTES */ }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine("Unable to copy from " + copyFrom + " to " + copyTo);
            return false;
        }
    }

    /// <summary>Write hard to identify random data to the OutputStream. Does not drain the global secure random number generator.</summary>
    public static void Fill(Stream os, long length)
    {
        var seed = new byte[16];
        SEED_GENERATOR.NextBytes(seed);
        WriteRandomBytes(os, MersenneTwister.CreateUnsynchronized(seed), length);
    }

    [Obsolete]
    public static void Fill(Stream os, JavaRandom random, long length) => WriteRandomBytes(os, random, length);

    private static void WriteRandomBytes(Stream os, JavaRandom random, long length)
    {
        var buffer = new byte[(int)System.Math.Min(length, BUFFER_SIZE)];
        long remaining = length;
        while (remaining > 0)
        {
            random.NextBytes(buffer);
            int writeLength = (int)System.Math.Min(remaining, BUFFER_SIZE);
            os.Write(buffer, 0, writeLength);
            remaining -= writeLength;
        }
    }

    /// <summary>Compare two streams for size bytes, in constant time per block.</summary>
    public static bool EqualStreams(Stream a, Stream b, long size)
    {
        var aBuffer = new byte[BUFFER_SIZE];
        var bBuffer = new byte[BUFFER_SIZE];
        var aIn = new DataInputStream(a, leaveOpen: true);
        var bIn = new DataInputStream(b, leaveOpen: true);
        long checkedBytes = 0;
        while (checkedBytes < size)
        {
            int toRead = (int)System.Math.Min(BUFFER_SIZE, size - checkedBytes);
            aIn.ReadFully(aBuffer, 0, toRead);
            bIn.ReadFully(bBuffer, 0, toRead);
            if (!CryptographicOperations.FixedTimeEquals(aBuffer, bBuffer)) return false;
            checkedBytes += toRead;
        }
        return true;
    }
}
