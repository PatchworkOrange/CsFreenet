using System.Globalization;
using System.Reflection;
using System.Text;

namespace Freenet.Compat;

/// <summary>java.io.PrintWriter over a TextWriter.</summary>
public class PrintWriter : TextWriter
{
    private readonly TextWriter w;

    public PrintWriter(TextWriter w) => this.w = w;

    public PrintWriter(Stream s) : this(new StreamWriter(s, new UTF8Encoding(false))) { }

    public override Encoding Encoding => w.Encoding;

    public override void Write(char value) => w.Write(value);

    public override void Write(string? value) => w.Write(value);

    public void Print(object? o) => w.Write(JavaString.ValueOf(o));

    public void Print(string? s) => w.Write(s ?? "null");

    public void Println() => w.Write('\n');

    public void Println(object? o) => w.Write(JavaString.ValueOf(o) + "\n");

    public void Println(string? s) => w.Write((s ?? "null") + "\n");

    public override void Flush() => w.Flush();

    public override void Close()
    {
        w.Flush();
        w.Close();
    }
}

/// <summary>java.util.Locale constants as .NET cultures.</summary>
public static class Locale
{
    public static readonly CultureInfo US = CultureInfo.GetCultureInfo("en-US");
    public static readonly CultureInfo ENGLISH = CultureInfo.GetCultureInfo("en");
    public static readonly CultureInfo UK = CultureInfo.GetCultureInfo("en-GB");
    public static readonly CultureInfo ROOT = CultureInfo.InvariantCulture;

    public static CultureInfo GetDefault() => CultureInfo.CurrentCulture;
}

/// <summary>java.text.DecimalFormatSymbols: only the locale is kept.</summary>
public sealed class DecimalFormatSymbols
{
    public CultureInfo Culture { get; }

    public DecimalFormatSymbols(CultureInfo culture) => Culture = culture;
}

/// <summary>java.util.StringJoiner.</summary>
public sealed class StringJoiner
{
    private readonly string delimiter, prefix, suffix;
    private readonly List<string> parts = new();
    private string? emptyValue;

    public StringJoiner(string delimiter) : this(delimiter, "", "") { }

    public StringJoiner(string delimiter, string prefix, string suffix)
    {
        this.delimiter = delimiter;
        this.prefix = prefix;
        this.suffix = suffix;
    }

    public StringJoiner Add(string? s)
    {
        parts.Add(s ?? "null");
        return this;
    }

    public StringJoiner JAdd(string? s) => Add(s);

    public StringJoiner SetEmptyValue(string s)
    {
        emptyValue = s;
        return this;
    }

    public int Length() => ToString().Length;

    public override string ToString() =>
        parts.Count == 0 && emptyValue != null ? emptyValue : prefix + string.Join(delimiter, parts) + suffix;
}

/// <summary>java.util.NoSuchElementException.</summary>
public class NoSuchElementException : InvalidOperationException
{
    public NoSuchElementException() { }

    public NoSuchElementException(string? message) : base(message) { }
}

/// <summary>javax.naming.SizeLimitExceededException (fred uses it for oversized HTTP form parts).</summary>
public class SizeLimitExceededException : Exception
{
    public SizeLimitExceededException() { }

    public SizeLimitExceededException(string? message) : base(message) { }
}

/// <summary>javax.naming.OperationNotSupportedException.</summary>
public class OperationNotSupportedException : NotSupportedException
{
    public OperationNotSupportedException() { }

    public OperationNotSupportedException(string? message) : base(message) { }
}

/// <summary>java.text.ParseException: a FormatException carrying the error offset.</summary>
public class JavaParseException : FormatException
{
    private readonly int errorOffset;

    public JavaParseException(string? message, int errorOffset) : base(message) => this.errorOffset = errorOffset;

    public int GetErrorOffset() => errorOffset;
}

/// <summary>
/// Class.getResource / getResourceAsStream / ClassLoader over the assembly's embedded resources,
/// which are named by their path under Resources (e.g. "freenet/clients/http/staticfiles/...").
/// A relative name is resolved against the class's package, derived from its namespace.
/// </summary>
public static class JavaResources
{
    private static readonly Assembly Asm = typeof(JavaResources).Assembly;
    private static readonly HashSet<string> Names = new(Asm.GetManifestResourceNames());

    public static string Resolve(Type t, string name)
    {
        if (name.StartsWith('/')) return name[1..];
        string ns = t.Namespace ?? "";
        return ns.ToLowerInvariant().Replace('.', '/') + "/" + name;
    }

    public static bool Exists(string absoluteName) => Names.Contains(absoluteName);

    /// <summary>
    /// The modification time of the resources (Java uses the jar's mtime): the assembly file's,
    /// or the process start time if the assembly has no file (single-file publish).
    /// </summary>
    public static long ResourcesMTimeMillis()
    {
        string loc = Asm.Location;
        DateTime t = !string.IsNullOrEmpty(loc) && File.Exists(loc)
            ? File.GetLastWriteTimeUtc(loc)
            : System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
        return new DateTimeOffset(t, TimeSpan.Zero).ToUnixTimeMilliseconds() / 1000 * 1000;
    }

    /// <summary>Class.getResource: a "resource:" URL, or null if there is no such resource.</summary>
    public static URL? GetResource(this Type t, string name)
    {
        string abs = Resolve(t, name);
        return Exists(abs) ? new URL("resource:///" + abs) : null;
    }

    public static Stream? GetResourceAsStream(this Type t, string name) => Open(Resolve(t, name));

    public static ClassLoader GetClassLoader(this Type t) => ClassLoader.Instance;

    internal static Stream? Open(string absoluteName) => Exists(absoluteName) ? Asm.GetManifestResourceStream(absoluteName) : null;
}

/// <summary>java.lang.ClassLoader: resource lookups by absolute name.</summary>
public sealed class ClassLoader
{
    public static readonly ClassLoader Instance = new();

    public static ClassLoader GetSystemClassLoader() => Instance;

    public Stream? GetResourceAsStream(string name) => JavaResources.Open(name.TrimStart('/'));

    public URL? GetResource(string name)
    {
        string abs = name.TrimStart('/');
        return JavaResources.Exists(abs) ? new URL("resource:///" + abs) : null;
    }
}

/// <summary>Misc java.lang / java.io members used by the web interface.</summary>
public static class JavaWebExtensions
{
    /// <summary>Throwable.printStackTrace(PrintWriter).</summary>
    public static void PrintStackTrace(this Exception e, TextWriter w) => w.Write(e + "\n");

    /// <summary>Throwable.getCause().</summary>
    public static Exception? GetCause(this Exception e) => e.InnerException;

    /// <summary>String.compareToIgnoreCase: compares char by char after upper- then lower-casing.</summary>
    public static int CompareToIgnoreCase(this string a, string b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            char c1 = a[i], c2 = b[i];
            if (c1 == c2) continue;
            c1 = char.ToUpperInvariant(c1);
            c2 = char.ToUpperInvariant(c2);
            if (c1 == c2) continue;
            c1 = char.ToLowerInvariant(c1);
            c2 = char.ToLowerInvariant(c2);
            if (c1 != c2) return c1 - c2;
        }
        return a.Length - b.Length;
    }

    /// <summary>String.getBytes(Charset).</summary>
    public static byte[] GetBytes(this string s, Encoding e) => e.GetBytes(s);

    /// <summary>StringBuilder.setCharAt.</summary>
    public static void SetCharAt(this StringBuilder sb, int index, char c) => sb[index] = c;

    /// <summary>InputStream.available(): bytes readable without blocking (an estimate, as in Java).</summary>
    public static int Available(this Stream s)
    {
        if (s is System.Net.Sockets.NetworkStream ns) return ns.Socket.Available;
        if (s.CanSeek) return (int)Math.Min(int.MaxValue, Math.Max(0, s.Length - s.Position));
        return 0;
    }

    /// <summary>OutputStream.write(int): writes the low byte.</summary>
    public static void Write(this Stream s, int b) => s.WriteByte((byte)b);

    /// <summary>File.getCanonicalPath.</summary>
    public static string GetCanonicalPath(this FileSystemInfo f)
    {
        string full = System.IO.Path.GetFullPath(f.FullName);
        try
        {
            var target = f is DirectoryInfo d ? d.ResolveLinkTarget(true) : new FileInfo(full).ResolveLinkTarget(true);
            if (target != null) full = target.FullName;
        }
        catch (IOException) { }
        return full.Length > 1 ? full.TrimEnd(System.IO.Path.DirectorySeparatorChar) : full;
    }

    /// <summary>File.getCanonicalFile.</summary>
    public static FileInfo GetCanonicalFile(this FileSystemInfo f) => new(GetCanonicalPath(f));

    /// <summary>Enum.compareTo for converted enums: by ordinal.</summary>
    public static int JCompareTo<T>(this T a, T b) where T : JavaEnum<T> => a.CompareTo(b);
}
