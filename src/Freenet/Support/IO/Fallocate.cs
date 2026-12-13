using System.Runtime.InteropServices;

namespace Freenet.Support.IO;

/// <summary>
/// Preallocates file space: fallocate() on Linux, posix_fallocate() on other POSIX systems, or
/// filling with zeros (on Windows, writing one byte at the end, as files there are not sparse).
/// </summary>
public static partial class Fallocate
{
    [LibraryImport("libc", SetLastError = true)]
    private static partial int fallocate(int fd, int mode, long offset, long length);

    [LibraryImport("libc")]
    private static partial int posix_fallocate(int fd, long offset, long length);

    /// <summary>Extends the file to newLength, allocating the space from offset.</summary>
    public static void Execute(FileStream fs, long offset, long newLength)
    {
        if (offset < 0 || offset > newLength) throw new ArgumentException();
        int errno = 0;
        bool unsupported = true;
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            try
            {
                int fd = (int)fs.SafeFileHandle.DangerousGetHandle();
                if (fd > 2)
                {
                    if (OperatingSystem.IsLinux())
                    {
                        int r = fallocate(fd, 0, offset, newLength - offset);
                        errno = r == 0 ? 0 : Marshal.GetLastPInvokeError();
                    }
                    else
                    {
                        errno = posix_fallocate(fd, offset, newLength - offset);
                    }
                    unsupported = false;
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                unsupported = true;
            }
        }
        if (unsupported || errno != 0)
        {
            // Only log if the OS supports fallocate() but it failed.
            if (errno != 0) Logger.Normal(typeof(Fallocate), "fallocate() failed; using legacy method; errno=" + errno);
            LegacyFill(fs, newLength, offset);
        }
    }

    private static void LegacyFill(FileStream fs, long newLength, long offset)
    {
        if (newLength == 0) return;
        if (OperatingSystem.IsWindows())
        {
            // Windows does not create sparse files by default, so just write a byte at the end.
            RandomAccess.Write(fs.SafeFileHandle, new byte[1], newLength - 1);
            return;
        }
        byte[] b = new byte[4096 * 1024];
        while (offset < newLength)
        {
            int n = (int)Math.Min(b.Length, newLength - offset);
            RandomAccess.Write(fs.SafeFileHandle, b.AsSpan(0, n), offset);
            offset += n;
        }
    }
}
