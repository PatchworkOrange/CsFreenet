using System.Globalization;
using System.Text;

namespace Freenet.Compat;

/// <summary>A java.net.URISyntaxException.</summary>
public class URISyntaxException : Exception
{
    public readonly string input;
    public readonly int index;
    private readonly string reason;

    public URISyntaxException(string input, string reason, int index = -1)
        : base(index > -1 ? reason + " at index " + index + ": " + input : reason + ": " + input)
    {
        this.input = input;
        this.reason = reason;
        this.index = index;
    }

    public string GetReason() => reason;

    public string GetInput() => input;

    public int GetIndex() => index;
}

/// <summary>
/// A port of java.net.URI (RFC 2396 with the RFC 2732 IPv6 extension and Java's documented
/// deviations). The content filter resolves, normalizes and relativizes links with it, so its
/// parsing, component decoding and resolution rules must be exactly java.net.URI's, not
/// System.Uri's (which follows RFC 3986, unescapes, and canonicalizes differently).
/// </summary>
public sealed class JavaURI : IEquatable<JavaURI>
{
    // Components of all URIs: [<scheme>:]<scheme-specific-part>[#<fragment>]
    private string? scheme;
    private string? fragment;
    // Hierarchical URI components: [//<authority>]<path>[?<query>]
    private string? authority;
    // Server-based authority: [<userInfo>@]<host>[:<port>]
    private string? userInfo;
    private string? host;
    private int port = -1;
    // Remaining components of hierarchical URIs
    private string? path; // null ==> opaque
    private string? query;
    // The remaining fields may be computed on demand
    private string? schemeSpecificPart;
    private string? decodedUserInfo, decodedAuthority, decodedPath, decodedQuery, decodedFragment, decodedSchemeSpecificPart;
    private string? @string;

    private JavaURI() { }

    /// <exception cref="URISyntaxException"/>
    public JavaURI(string str) => new Parser(this, str).Parse(false);

    /// <exception cref="URISyntaxException"/>
    public JavaURI(string? scheme, string? userInfo, string? host, int port, string? path, string? query, string? fragment)
    {
        string s = ToString(scheme, null, null, userInfo, host, port, path, query, fragment);
        CheckPath(s, scheme, path);
        new Parser(this, s).Parse(true);
    }

    /// <exception cref="URISyntaxException"/>
    public JavaURI(string? scheme, string? authority, string? path, string? query, string? fragment)
    {
        string s = ToString(scheme, null, authority, null, null, -1, path, query, fragment);
        CheckPath(s, scheme, path);
        new Parser(this, s).Parse(false);
    }

    /// <exception cref="URISyntaxException"/>
    public JavaURI(string? scheme, string? host, string? path, string? fragment) : this(scheme, null, host, -1, path, null, fragment) { }

    /// <exception cref="URISyntaxException"/>
    public JavaURI(string? scheme, string? ssp, string? fragment) =>
        new Parser(this, ToString(scheme, ssp, null, null, null, -1, null, null, fragment)).Parse(false);

    public static JavaURI Create(string str)
    {
        try
        {
            return new JavaURI(str);
        }
        catch (URISyntaxException x)
        {
            throw new ArgumentException(x.Message, x);
        }
    }

    // -- Operations --

    public JavaURI Normalize() => Normalize(this);

    /// <exception cref="URISyntaxException"/>
    public JavaURI Resolve(JavaURI uri) => Resolve(this, uri);

    public JavaURI Resolve(string str) => Resolve(Create(str));

    public JavaURI Relativize(JavaURI uri) => Relativize(this, uri);

    // -- Component access --

    public string? GetScheme() => scheme;

    public bool IsAbsolute() => scheme != null;

    public bool IsOpaque() => path == null;

    public string GetRawSchemeSpecificPart()
    {
        string? part = schemeSpecificPart;
        if (part != null) return part;
        string? s = @string;
        if (s != null)
        {
            // if string is defined, components will have been parsed
            int start = 0;
            int end = s.Length;
            if (scheme != null) start = scheme.Length + 1;
            if (fragment != null) end -= fragment.Length + 1;
            part = path != null && path.Length == end - start ? path : s.Substring(start, end - start);
        }
        else
        {
            var sb = new StringBuilder();
            AppendSchemeSpecificPart(sb, null, GetAuthority(), GetUserInfo(), host, port, GetPath(), GetQuery());
            part = sb.ToString();
        }
        return schemeSpecificPart = part;
    }

    public string GetSchemeSpecificPart() => decodedSchemeSpecificPart ??= Decode(GetRawSchemeSpecificPart())!;

    public string? GetRawAuthority() => authority;

    public string? GetAuthority() => decodedAuthority ??= Decode(authority);

    public string? GetRawUserInfo() => userInfo;

    public string? GetUserInfo() => decodedUserInfo ??= Decode(userInfo);

    public string? GetHost() => host;

    public int GetPort() => port;

    public string? GetRawPath() => path;

    public string? GetPath() => decodedPath ??= Decode(path);

    public string? GetRawQuery() => query;

    public string? GetQuery() => decodedQuery ??= Decode(query);

    public string? GetRawFragment() => fragment;

    public string? GetFragment() => decodedFragment ??= Decode(fragment);

    // -- Equality, comparison, hash code, toString --

    public override bool Equals(object? ob) => ob is JavaURI that && Equals(that);

    public bool Equals(JavaURI? that)
    {
        if (that is null) return false;
        if (ReferenceEquals(this, that)) return true;
        if (IsOpaque() != that.IsOpaque()) return false;
        if (!EqualIgnoringCase(scheme, that.scheme)) return false;
        if (!Equal(fragment, that.fragment)) return false;
        if (IsOpaque()) return Equal(schemeSpecificPart ?? GetRawSchemeSpecificPart(), that.GetRawSchemeSpecificPart());
        if (!Equal(path, that.path)) return false;
        if (!Equal(query, that.query)) return false;
        // Authorities
        if (ReferenceEquals(authority, that.authority)) return true;
        if (host != null)
        {
            // Server-based
            if (!Equal(userInfo, that.userInfo)) return false;
            if (!EqualIgnoringCase(host, that.host)) return false;
            if (port != that.port) return false;
        }
        else if (authority != null)
        {
            // Registry-based
            if (!Equal(authority, that.authority)) return false;
        }
        else if (!ReferenceEquals(authority, that.authority)) return false;
        return true;
    }

    public override int GetHashCode()
    {
        int h = HashIgnoringCase(0, scheme);
        h = Hash(h, fragment);
        if (IsOpaque()) h = Hash(h, GetRawSchemeSpecificPart());
        else
        {
            h = Hash(h, path);
            h = Hash(h, query);
            if (host != null)
            {
                h = Hash(h, userInfo);
                h = HashIgnoringCase(h, host);
                h += 1949 * port;
            }
            else h = Hash(h, authority);
        }
        return h;
    }

    public override string ToString()
    {
        DefineString();
        return @string!;
    }

    public string ToASCIIString() => Encode(ToString());

    public static bool operator ==(JavaURI? a, JavaURI? b) => a is null ? b is null : a.Equals(b);

    public static bool operator !=(JavaURI? a, JavaURI? b) => !(a == b);

    // -- Utility methods for string-field comparison and hashing --

    private static int ToLower(char c) => c >= 'A' && c <= 'Z' ? c + ('a' - 'A') : c;

    private static int ToUpper(char c) => c >= 'a' && c <= 'z' ? c - ('a' - 'A') : c;

    /// <summary>US-ASCII only; percent-escapes compare case-insensitively.</summary>
    private static bool Equal(string? s, string? t)
    {
        if (ReferenceEquals(s, t)) return true;
        if (s == null || t == null) return false;
        if (s.Length != t.Length) return false;
        if (s.IndexOf('%') < 0) return s == t;
        int n = s.Length;
        for (int i = 0; i < n;)
        {
            char c = s[i];
            char d = t[i];
            if (c != '%')
            {
                if (c != d) return false;
                i++;
                continue;
            }
            if (d != '%') return false;
            i++;
            if (ToLower(s[i]) != ToLower(t[i])) return false;
            i++;
            if (ToLower(s[i]) != ToLower(t[i])) return false;
            i++;
        }
        return true;
    }

    /// <summary>US-ASCII only.</summary>
    private static bool EqualIgnoringCase(string? s, string? t)
    {
        if (ReferenceEquals(s, t)) return true;
        if (s == null || t == null) return false;
        int n = s.Length;
        if (t.Length != n) return false;
        for (int i = 0; i < n; i++)
            if (ToLower(s[i]) != ToLower(t[i])) return false;
        return true;
    }

    private static int Hash(int hash, string? s)
    {
        if (s == null) return hash;
        return s.IndexOf('%') < 0 ? hash * 127 + JavaStringHash(s) : NormalizedHash(hash, s);
    }

    private static int JavaStringHash(string s)
    {
        int h = 0;
        foreach (char c in s) h = 31 * h + c;
        return h;
    }

    private static int NormalizedHash(int hash, string s)
    {
        int h = 0;
        for (int index = 0; index < s.Length; index++)
        {
            char ch = s[index];
            h = 31 * h + ch;
            if (ch == '%')
            {
                // Process the next two encoded characters
                for (int i = index + 1; i < index + 3 && i < s.Length; i++) h = 31 * h + ToUpper(s[i]);
                index += 2;
            }
        }
        return hash * 127 + h;
    }

    private static int HashIgnoringCase(int hash, string? s)
    {
        if (s == null) return hash;
        int h = hash;
        foreach (char c in s) h = 31 * h + ToLower(c);
        return h;
    }

    // -- String construction --

    private static void CheckPath(string s, string? scheme, string? path)
    {
        if (scheme != null && !string.IsNullOrEmpty(path) && path[0] != '/')
            throw new URISyntaxException(s, "Relative path in absolute URI");
    }

    private static void AppendAuthority(StringBuilder sb, string? authority, string? userInfo, string? host, int port)
    {
        if (host != null)
        {
            sb.Append("//");
            if (userInfo != null)
            {
                sb.Append(Quote(userInfo, L_USERINFO, H_USERINFO));
                sb.Append('@');
            }
            bool needBrackets = host.Contains(':') && !host.StartsWith('[') && !host.EndsWith(']');
            if (needBrackets) sb.Append('[');
            sb.Append(host);
            if (needBrackets) sb.Append(']');
            if (port != -1)
            {
                sb.Append(':');
                sb.Append(port.ToString(CultureInfo.InvariantCulture));
            }
        }
        else if (authority != null)
        {
            sb.Append("//");
            if (authority.StartsWith('['))
            {
                // authority should (but may not) contain an embedded IPv6 address
                int end = authority.IndexOf(']');
                string doquote = authority, dontquote = "";
                if (end != -1 && authority.Contains(':'))
                {
                    // the authority contains an IPv6 address
                    if (end == authority.Length)
                    {
                        dontquote = authority;
                        doquote = "";
                    }
                    else
                    {
                        dontquote = authority[..(end + 1)];
                        doquote = authority[(end + 1)..];
                    }
                }
                sb.Append(dontquote);
                sb.Append(Quote(doquote, L_REG_NAME | L_SERVER, H_REG_NAME | H_SERVER));
            }
            else sb.Append(Quote(authority, L_REG_NAME | L_SERVER, H_REG_NAME | H_SERVER));
        }
    }

    private static void AppendSchemeSpecificPart(StringBuilder sb, string? opaquePart, string? authority, string? userInfo, string? host, int port, string? path, string? query)
    {
        if (opaquePart != null)
        {
            // check if SSP begins with an IPv6 address because we must not quote a literal IPv6 address
            if (opaquePart.StartsWith("//["))
            {
                int end = opaquePart.IndexOf(']');
                if (end != -1 && opaquePart.Contains(':'))
                {
                    string doquote, dontquote;
                    if (end == opaquePart.Length)
                    {
                        dontquote = opaquePart;
                        doquote = "";
                    }
                    else
                    {
                        dontquote = opaquePart[..(end + 1)];
                        doquote = opaquePart[(end + 1)..];
                    }
                    sb.Append(dontquote);
                    sb.Append(Quote(doquote, L_URIC, H_URIC));
                }
            }
            else sb.Append(Quote(opaquePart, L_URIC, H_URIC));
        }
        else
        {
            AppendAuthority(sb, authority, userInfo, host, port);
            if (path != null) sb.Append(Quote(path, L_PATH, H_PATH));
            if (query != null)
            {
                sb.Append('?');
                sb.Append(Quote(query, L_URIC, H_URIC));
            }
        }
    }

    private static void AppendFragment(StringBuilder sb, string? fragment)
    {
        if (fragment != null)
        {
            sb.Append('#');
            sb.Append(Quote(fragment, L_URIC, H_URIC));
        }
    }

    private static string ToString(string? scheme, string? opaquePart, string? authority, string? userInfo, string? host, int port, string? path, string? query, string? fragment)
    {
        var sb = new StringBuilder();
        if (scheme != null)
        {
            sb.Append(scheme);
            sb.Append(':');
        }
        AppendSchemeSpecificPart(sb, opaquePart, authority, userInfo, host, port, path, query);
        AppendFragment(sb, fragment);
        return sb.ToString();
    }

    private void DefineString()
    {
        if (@string != null) return;
        var sb = new StringBuilder();
        if (scheme != null)
        {
            sb.Append(scheme);
            sb.Append(':');
        }
        if (IsOpaque()) sb.Append(schemeSpecificPart);
        else
        {
            if (host != null)
            {
                sb.Append("//");
                if (userInfo != null)
                {
                    sb.Append(userInfo);
                    sb.Append('@');
                }
                bool needBrackets = host.Contains(':') && !host.StartsWith('[') && !host.EndsWith(']');
                if (needBrackets) sb.Append('[');
                sb.Append(host);
                if (needBrackets) sb.Append(']');
                if (port != -1)
                {
                    sb.Append(':');
                    sb.Append(port.ToString(CultureInfo.InvariantCulture));
                }
            }
            else if (authority != null)
            {
                sb.Append("//");
                sb.Append(authority);
            }
            if (path != null) sb.Append(path);
            if (query != null)
            {
                sb.Append('?');
                sb.Append(query);
            }
        }
        if (fragment != null)
        {
            sb.Append('#');
            sb.Append(fragment);
        }
        @string = sb.ToString();
    }

    // -- Normalization, resolution, and relativization --

    /// <summary>RFC2396 5.2 (6).</summary>
    private static string ResolvePath(string @base, string child, bool absolute)
    {
        int i = @base.LastIndexOf('/');
        int cn = child.Length;
        string path = "";
        if (cn == 0)
        {
            // 5.2 (6a)
            if (i >= 0) path = @base[..(i + 1)];
        }
        else
        {
            var sb = new StringBuilder(@base.Length + cn);
            // 5.2 (6a)
            if (i >= 0) sb.Append(@base, 0, i + 1);
            // 5.2 (6b)
            sb.Append(child);
            path = sb.ToString();
        }
        // 5.2 (6c-f)
        // 5.2 (6g): If the result is absolute but the path begins with "../", then we simply leave the path as-is
        return Normalize(path);
    }

    /// <summary>RFC2396 5.2.</summary>
    private static JavaURI Resolve(JavaURI @base, JavaURI child)
    {
        if (child.IsOpaque() || @base.IsOpaque()) return child;
        // 5.2 (2): Reference to current document (lone fragment)
        if (child.scheme == null && child.authority == null && child.path!.Length == 0 && child.fragment != null && child.query == null)
        {
            if (@base.fragment != null && child.fragment == @base.fragment) return @base;
            return new JavaURI
            {
                scheme = @base.scheme,
                authority = @base.authority,
                userInfo = @base.userInfo,
                host = @base.host,
                port = @base.port,
                path = @base.path,
                fragment = child.fragment,
                query = @base.query,
            };
        }
        // 5.2 (3): Child is absolute
        if (child.scheme != null) return child;
        var ru = new JavaURI { scheme = @base.scheme, query = child.query, fragment = child.fragment };
        // 5.2 (4): Authority
        if (child.authority == null)
        {
            ru.authority = @base.authority;
            ru.host = @base.host;
            ru.userInfo = @base.userInfo;
            ru.port = @base.port;
            string cp = child.path!;
            if (cp.Length > 0 && cp[0] == '/') ru.path = child.path; // 5.2 (5): Child path is absolute
            else ru.path = ResolvePath(@base.path!, cp, @base.IsAbsolute()); // 5.2 (6): Resolve relative path
        }
        else
        {
            ru.authority = child.authority;
            ru.host = child.host;
            ru.userInfo = child.userInfo;
            ru.port = child.port;
            ru.path = child.path;
        }
        // 5.2 (7): Recombine (nothing to do here)
        return ru;
    }

    private static JavaURI Normalize(JavaURI u)
    {
        if (u.IsOpaque() || string.IsNullOrEmpty(u.path)) return u;
        string np = Normalize(u.path);
        if (ReferenceEquals(np, u.path)) return u;
        return new JavaURI
        {
            scheme = u.scheme,
            fragment = u.fragment,
            authority = u.authority,
            userInfo = u.userInfo,
            host = u.host,
            port = u.port,
            path = np,
            query = u.query,
        };
    }

    private static JavaURI Relativize(JavaURI @base, JavaURI child)
    {
        if (child.IsOpaque() || @base.IsOpaque()) return child;
        if (!EqualIgnoringCase(@base.scheme, child.scheme) || !Equal(@base.authority, child.authority)) return child;
        string bp = Normalize(@base.path!);
        string cp = Normalize(child.path!);
        if (bp != cp)
        {
            if (!bp.EndsWith('/')) bp += "/";
            if (!cp.StartsWith(bp, StringComparison.Ordinal)) return child;
        }
        return new JavaURI { path = cp[bp.Length..], query = child.query, fragment = child.fragment };
    }

    // -- Path normalization --

    /// <summary>Returns -1 if the path is already normal, otherwise the number of segments.</summary>
    private static int NeedsNormalization(string path)
    {
        bool normal = true;
        int ns = 0;
        int end = path.Length - 1;
        int p = 0;
        // Skip initial slashes
        while (p <= end)
        {
            if (path[p] != '/') break;
            p++;
        }
        if (p > 1) normal = false;
        // Scan segments
        while (p <= end)
        {
            // Looking at "." or ".." ?
            if (path[p] == '.' && (p == end || path[p + 1] == '/' || (path[p + 1] == '.' && (p + 1 == end || path[p + 2] == '/'))))
                normal = false;
            ns++;
            // Find beginning of next segment
            while (p <= end)
            {
                if (path[p++] != '/') continue;
                // Skip redundant slashes
                while (p <= end)
                {
                    if (path[p] != '/') break;
                    normal = false;
                    p++;
                }
                break;
            }
        }
        return normal ? -1 : ns;
    }

    private static void Split(char[] path, int[] segs)
    {
        int end = path.Length - 1;
        int p = 0;
        int i = 0;
        // Skip initial slashes
        while (p <= end)
        {
            if (path[p] != '/') break;
            path[p] = '\0';
            p++;
        }
        while (p <= end)
        {
            // Note start of segment
            segs[i++] = p++;
            // Find beginning of next segment
            while (p <= end)
            {
                if (path[p++] != '/') continue;
                path[p - 1] = '\0';
                // Skip redundant slashes
                while (p <= end)
                {
                    if (path[p] != '/') break;
                    path[p++] = '\0';
                }
                break;
            }
        }
        if (i != segs.Length) throw new InvalidOperationException("ASSERT");
    }

    private static int Join(char[] path, int[] segs)
    {
        int ns = segs.Length;
        int end = path.Length - 1;
        int p = 0;
        // Restore initial slash for absolute paths
        if (path[p] == '\0') path[p++] = '/';
        for (int i = 0; i < ns; i++)
        {
            int q = segs[i];
            if (q == -1) continue; // Ignore this segment
            if (p == q)
            {
                // We're already at this segment, so just skip to its end
                while (p <= end && path[p] != '\0') p++;
                if (p <= end) path[p++] = '/'; // Preserve trailing slash
            }
            else if (p < q)
            {
                // Copy q down to p
                while (q <= end && path[q] != '\0') path[p++] = path[q++];
                if (q <= end) path[p++] = '/'; // Preserve trailing slash
            }
            else throw new InvalidOperationException("ASSERT");
        }
        return p;
    }

    private static void RemoveDots(char[] path, int[] segs)
    {
        int ns = segs.Length;
        int end = path.Length - 1;
        for (int i = 0; i < ns; i++)
        {
            int dots = 0; // Number of dots found (0, 1, or 2)
            // Find next occurrence of "." or ".."
            do
            {
                int p = segs[i];
                if (path[p] == '.')
                {
                    if (p == end)
                    {
                        dots = 1;
                        break;
                    }
                    if (path[p + 1] == '\0')
                    {
                        dots = 1;
                        break;
                    }
                    if (path[p + 1] == '.' && (p + 1 == end || path[p + 2] == '\0'))
                    {
                        dots = 2;
                        break;
                    }
                }
                i++;
            } while (i < ns);
            if (i > ns || dots == 0) break;
            if (dots == 1) segs[i] = -1; // Remove this occurrence of "."
            else
            {
                // If there is a preceding non-".." segment, remove both that segment and this
                // occurrence of ".."; otherwise, leave this ".." segment as-is.
                int j;
                for (j = i - 1; j >= 0; j--)
                    if (segs[j] != -1) break;
                if (j >= 0)
                {
                    int q = segs[j];
                    if (!(path[q] == '.' && path[q + 1] == '.' && path[q + 2] == '\0'))
                    {
                        segs[i] = -1;
                        segs[j] = -1;
                    }
                }
            }
        }
    }

    private static void MaybeAddLeadingDot(char[] path, int[] segs)
    {
        if (path[0] == '\0') return; // The path is absolute
        int ns = segs.Length;
        int f = 0; // Index of first segment
        while (f < ns)
        {
            if (segs[f] >= 0) break;
            f++;
        }
        // The path is empty, or else the original first segment survived
        if (f >= ns || f == 0) return;
        int p = segs[f];
        while (p < path.Length && path[p] != ':' && path[p] != '\0') p++;
        if (p >= path.Length || path[p] == '\0') return; // No colon in first segment
        // At this point we know that the first segment is unused, hence we can insert a "." segment at that position
        path[0] = '.';
        path[1] = '\0';
        segs[0] = 0;
    }

    /// <summary>Normalize the given path string. Returns the same string instance if it is already normal.</summary>
    private static string Normalize(string ps)
    {
        int ns = NeedsNormalization(ps);
        if (ns < 0) return ps;
        char[] path = ps.ToCharArray();
        int[] segs = new int[ns];
        Split(path, segs);
        RemoveDots(path, segs);
        MaybeAddLeadingDot(path, segs);
        string s = new(path, 0, Join(path, segs));
        return s == ps ? ps : s;
    }

    // -- Character classes for parsing --

    private static long LowMask(string chars)
    {
        long m = 0;
        foreach (char c in chars)
            if (c < 64) m |= 1L << c;
        return m;
    }

    private static long HighMask(string chars)
    {
        long m = 0;
        foreach (char c in chars)
            if (c >= 64 && c < 128) m |= 1L << (c - 64);
        return m;
    }

    private static long LowMask(char first, char last)
    {
        long m = 0;
        int f = Math.Max(Math.Min((int)first, 63), 0);
        int l = Math.Max(Math.Min((int)last, 63), 0);
        for (int i = f; i <= l; i++) m |= 1L << i;
        return m;
    }

    private static long HighMask(char first, char last)
    {
        long m = 0;
        int f = Math.Max(Math.Min(first - 64, 63), 0);
        int l = Math.Max(Math.Min(last - 64, 63), 0);
        for (int i = f; i <= l; i++) m |= 1L << i;
        return m;
    }

    private static bool Match(char c, long lowMask, long highMask)
    {
        if (c == 0) return false; // 0 doesn't have a slot in the mask. So, it never matches.
        if (c < 64) return ((1L << c) & lowMask) != 0;
        if (c < 128) return ((1L << (c - 64)) & highMask) != 0;
        return false;
    }

    private static readonly long L_DIGIT = LowMask('0', '9');
    private const long H_DIGIT = 0L;
    private const long L_UPALPHA = 0L;
    private static readonly long H_UPALPHA = HighMask('A', 'Z');
    private const long L_LOWALPHA = 0L;
    private static readonly long H_LOWALPHA = HighMask('a', 'z');
    private const long L_ALPHA = L_LOWALPHA | L_UPALPHA;
    private static readonly long H_ALPHA = H_LOWALPHA | H_UPALPHA;
    private static readonly long L_ALPHANUM = L_DIGIT | L_ALPHA;
    private static readonly long H_ALPHANUM = H_DIGIT | H_ALPHA;
    private static readonly long L_HEX = L_DIGIT;
    private static readonly long H_HEX = HighMask('A', 'F') | HighMask('a', 'f');
    private static readonly long L_MARK = LowMask("-_.!~*'()");
    private static readonly long H_MARK = HighMask("-_.!~*'()");
    private static readonly long L_UNRESERVED = L_ALPHANUM | L_MARK;
    private static readonly long H_UNRESERVED = H_ALPHANUM | H_MARK;
    private static readonly long L_RESERVED = LowMask(";/?:@&=+$,[]");
    private static readonly long H_RESERVED = HighMask(";/?:@&=+$,[]");
    // The zero'th bit is used to indicate that escape pairs and non-US-ASCII characters are allowed.
    private const long L_ESCAPED = 1L;
    private const long H_ESCAPED = 0L;
    private static readonly long L_URIC = L_RESERVED | L_UNRESERVED | L_ESCAPED;
    private static readonly long H_URIC = H_RESERVED | H_UNRESERVED | H_ESCAPED;
    private static readonly long L_PCHAR = L_UNRESERVED | L_ESCAPED | LowMask(":@&=+$,");
    private static readonly long H_PCHAR = H_UNRESERVED | H_ESCAPED | HighMask(":@&=+$,");
    private static readonly long L_PATH = L_PCHAR | LowMask(";/");
    private static readonly long H_PATH = H_PCHAR | HighMask(";/");
    private static readonly long L_DASH = LowMask("-");
    private static readonly long H_DASH = HighMask("-");
    private static readonly long L_DOT = LowMask(".");
    private static readonly long H_DOT = HighMask(".");
    private static readonly long L_USERINFO = L_UNRESERVED | L_ESCAPED | LowMask(";:&=+$,");
    private static readonly long H_USERINFO = H_UNRESERVED | H_ESCAPED | HighMask(";:&=+$,");
    private static readonly long L_REG_NAME = L_UNRESERVED | L_ESCAPED | LowMask("$,;:@&=+");
    private static readonly long H_REG_NAME = H_UNRESERVED | H_ESCAPED | HighMask("$,;:@&=+");
    private static readonly long L_SERVER = L_USERINFO | L_ALPHANUM | L_DASH | LowMask(".:@[]");
    private static readonly long H_SERVER = H_USERINFO | H_ALPHANUM | H_DASH | HighMask(".:@[]");
    private static readonly long L_SERVER_PERCENT = L_SERVER | LowMask("%");
    private static readonly long H_SERVER_PERCENT = H_SERVER | HighMask("%");
    private static readonly long L_SCHEME = L_ALPHA | L_DIGIT | LowMask("+-.");
    private static readonly long H_SCHEME = H_ALPHA | H_DIGIT | HighMask("+-.");

    // -- Escaping and encoding --

    private static readonly char[] hexDigits = "0123456789ABCDEF".ToCharArray();

    private static void AppendEscape(StringBuilder sb, byte b)
    {
        sb.Append('%');
        sb.Append(hexDigits[(b >> 4) & 0x0f]);
        sb.Append(hexDigits[b & 0x0f]);
    }

    private static void AppendEncoded(StringBuilder sb, char c)
    {
        foreach (byte b in JavaUtf8(c.ToString()))
        {
            if (b >= 0x80) AppendEscape(sb, b);
            else sb.Append((char)b);
        }
    }

    /// <summary>UTF-8 the way Java's String.getBytes / Charset.encode does it: unpaired surrogates become '?'.</summary>
    internal static byte[] JavaUtf8(string s)
    {
        var bytes = new List<byte>(s.Length * 3);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            int cp;
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                cp = char.ConvertToUtf32(c, s[i + 1]);
                i++;
            }
            else if (char.IsSurrogate(c))
            {
                bytes.Add((byte)'?');
                continue;
            }
            else cp = c;
            if (cp < 0x80) bytes.Add((byte)cp);
            else if (cp < 0x800)
            {
                bytes.Add((byte)(0xC0 | (cp >> 6)));
                bytes.Add((byte)(0x80 | (cp & 0x3F)));
            }
            else if (cp < 0x10000)
            {
                bytes.Add((byte)(0xE0 | (cp >> 12)));
                bytes.Add((byte)(0x80 | ((cp >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (cp & 0x3F)));
            }
            else
            {
                bytes.Add((byte)(0xF0 | (cp >> 18)));
                bytes.Add((byte)(0x80 | ((cp >> 12) & 0x3F)));
                bytes.Add((byte)(0x80 | ((cp >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (cp & 0x3F)));
            }
        }
        return bytes.ToArray();
    }

    /// <summary>java.lang.Character.isSpaceChar.</summary>
    internal static bool IsSpaceChar(char c)
    {
        UnicodeCategory cat = char.GetUnicodeCategory(c);
        return cat == UnicodeCategory.SpaceSeparator || cat == UnicodeCategory.LineSeparator || cat == UnicodeCategory.ParagraphSeparator;
    }

    /// <summary>java.lang.Character.isISOControl.</summary>
    internal static bool IsISOControl(char c) => c <= 0x1F || (c >= 0x7F && c <= 0x9F);

    /// <summary>Quote any characters in s that are not permitted by the given mask pair.</summary>
    private static string Quote(string s, long lowMask, long highMask)
    {
        StringBuilder? sb = null;
        bool allowNonASCII = (lowMask & L_ESCAPED) != 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < '\u0080')
            {
                if (!Match(c, lowMask, highMask))
                {
                    if (sb == null)
                    {
                        sb = new StringBuilder();
                        sb.Append(s, 0, i);
                    }
                    AppendEscape(sb, (byte)c);
                }
                else sb?.Append(c);
            }
            else if (allowNonASCII && (IsSpaceChar(c) || IsISOControl(c)))
            {
                if (sb == null)
                {
                    sb = new StringBuilder();
                    sb.Append(s, 0, i);
                }
                AppendEncoded(sb, c);
            }
            else sb?.Append(c);
        }
        return sb == null ? s : sb.ToString();
    }

    /// <summary>Encode non-US-ASCII characters (after NFC normalization) as escaped UTF-8 octets.</summary>
    private static string Encode(string s)
    {
        int n = s.Length;
        if (n == 0) return s;
        // First check whether we actually need to encode
        for (int i = 0; ;)
        {
            if (s[i] >= '\u0080') break;
            if (++i >= n) return s;
        }
        string ns;
        try
        {
            ns = s.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            ns = s; // unpaired surrogates: Java's Normalizer passes them through
        }
        var sb = new StringBuilder();
        foreach (byte b in JavaUtf8(ns))
        {
            if (b >= 0x80) AppendEscape(sb, b);
            else sb.Append((char)b);
        }
        return sb.ToString();
    }

    private static int DecodeHex(char c)
    {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        throw new InvalidOperationException("ASSERT");
    }

    private static byte DecodeHex(char c1, char c2) => (byte)(((DecodeHex(c1) & 0xf) << 4) | (DecodeHex(c2) & 0xf));

    private static readonly Encoding Utf8Replacing = new UTF8Encoding(false, false);

    /// <summary>Evaluates all escapes in s, decoding as UTF-8 with replacement; escapes inside [...] are left alone.</summary>
    private static string? Decode(string? s)
    {
        if (s == null) return s;
        int n = s.Length;
        if (n == 0) return s;
        if (s.IndexOf('%') < 0) return s;
        var sb = new StringBuilder(n);
        var bb = new List<byte>(n);
        char c = s[0];
        bool betweenBrackets = false;
        for (int i = 0; i < n;)
        {
            if (c == '[') betweenBrackets = true;
            else if (betweenBrackets && c == ']') betweenBrackets = false;
            if (c != '%' || betweenBrackets)
            {
                sb.Append(c);
                if (++i >= n) break;
                c = s[i];
                continue;
            }
            bb.Clear();
            for (; ; )
            {
                bb.Add(DecodeHex(s[++i], s[++i]));
                if (++i >= n) break;
                c = s[i];
                if (c != '%') break;
            }
            sb.Append(Utf8Replacing.GetString(bb.ToArray()));
        }
        return sb.ToString();
    }

    // -- Parsing --

    private sealed class Parser(JavaURI uri, string input)
    {
        private bool requireServerAuthority;
        private int ipv6byteCount;

        // -- Methods for throwing URISyntaxException in various ways --

        private void Fail(string reason) => throw new URISyntaxException(input, reason);

        private void Fail(string reason, int p) => throw new URISyntaxException(input, reason, p);

        private void FailExpecting(string expected, int p) => Fail("Expected " + expected, p);

        // -- Simple access to the input string --

        private bool At(int start, int end, char c) => start < end && input[start] == c;

        private bool At(int start, int end, string s)
        {
            int p = start;
            int sn = s.Length;
            if (sn > end - p) return false;
            int i = 0;
            while (i < sn)
            {
                if (input[p++] != s[i]) break;
                i++;
            }
            return i == sn;
        }

        // -- Scanning --

        private int Scan(int start, int end, char c) => start < end && input[start] == c ? start + 1 : start;

        /// <summary>Scan forward, stopping at the first char in stop; returns -1 on a char in err.</summary>
        private int Scan(int start, int end, string err, string stop)
        {
            int p = start;
            while (p < end)
            {
                char c = input[p];
                if (err.IndexOf(c) >= 0) return -1;
                if (stop.IndexOf(c) >= 0) break;
                p++;
            }
            return p;
        }

        private int ScanEscape(int start, int n, char first)
        {
            int p = start;
            char c = first;
            if (c == '%')
            {
                // Process escape pair
                if (p + 3 <= n && Match(input[p + 1], L_HEX, H_HEX) && Match(input[p + 2], L_HEX, H_HEX)) return p + 3;
                Fail("Malformed escape pair", p);
            }
            else if (c > 128 && !IsSpaceChar(c) && !IsISOControl(c))
            {
                // Allow unescaped but visible non-US-ASCII chars
                return p + 1;
            }
            return p;
        }

        private int Scan(int start, int n, long lowMask, long highMask)
        {
            int p = start;
            while (p < n)
            {
                char c = input[p];
                if (Match(c, lowMask, highMask))
                {
                    p++;
                    continue;
                }
                if ((lowMask & L_ESCAPED) != 0)
                {
                    int q = ScanEscape(p, n, c);
                    if (q > p)
                    {
                        p = q;
                        continue;
                    }
                }
                break;
            }
            return p;
        }

        private void CheckChars(int start, int end, long lowMask, long highMask, string what)
        {
            int p = Scan(start, end, lowMask, highMask);
            if (p < end) Fail("Illegal character in " + what, p);
        }

        private void CheckChar(int p, long lowMask, long highMask, string what) => CheckChars(p, p + 1, lowMask, highMask, what);

        // -- Parsing --

        internal void Parse(bool rsa)
        {
            requireServerAuthority = rsa;
            int n = input.Length;
            int p = Scan(0, n, "/?#", ":");
            if (p >= 0 && At(p, n, ':'))
            {
                if (p == 0) FailExpecting("scheme name", 0);
                CheckChar(0, L_ALPHA, H_ALPHA, "scheme name");
                CheckChars(1, p, L_SCHEME, H_SCHEME, "scheme name");
                uri.scheme = input[..p];
                p++; // Skip ':'
                if (At(p, n, '/')) p = ParseHierarchical(p, n);
                else
                {
                    // opaque; need to create the schemeSpecificPart
                    int q = Scan(p, n, "", "#");
                    if (q <= p) FailExpecting("scheme-specific part", p);
                    CheckChars(p, q, L_URIC, H_URIC, "opaque part");
                    uri.schemeSpecificPart = input[p..q];
                    p = q;
                }
            }
            else p = ParseHierarchical(0, n);
            if (At(p, n, '#'))
            {
                CheckChars(p + 1, n, L_URIC, H_URIC, "fragment");
                uri.fragment = input[(p + 1)..n];
                p = n;
            }
            if (p < n) Fail("end of URI", p);
            uri.@string = input;
        }

        private int ParseHierarchical(int start, int n)
        {
            int p = start;
            if (At(p, n, '/') && At(p + 1, n, '/'))
            {
                p += 2;
                int q2 = Scan(p, n, "", "/?#");
                if (q2 > p) p = ParseAuthority(p, q2);
                else if (q2 < n)
                {
                    // DEVIATION: Allow empty authority prior to non-empty path, query component or fragment identifier
                }
                else FailExpecting("authority", p);
            }
            int q = Scan(p, n, "", "?#"); // DEVIATION: May be empty
            CheckChars(p, q, L_PATH, H_PATH, "path");
            uri.path = input[p..q];
            p = q;
            if (At(p, n, '?'))
            {
                p++;
                q = Scan(p, n, "", "#");
                CheckChars(p, q, L_URIC, H_URIC, "query");
                uri.query = input[p..q];
                p = q;
            }
            return p;
        }

        private int ParseAuthority(int start, int n)
        {
            int p = start;
            int q = p;
            URISyntaxException? ex = null;
            bool serverChars;
            bool regChars;
            if (input.IndexOf(']', p, n - p) >= 0)
                // contains a literal IPv6 address, therefore % is allowed
                serverChars = Scan(p, n, L_SERVER_PERCENT, H_SERVER_PERCENT) == n;
            else serverChars = Scan(p, n, L_SERVER, H_SERVER) == n;
            regChars = Scan(p, n, L_REG_NAME, H_REG_NAME) == n;
            if (regChars && !serverChars)
            {
                // Must be a registry-based authority
                uri.authority = input[p..n];
                return n;
            }
            if (serverChars)
            {
                // Might be (probably is) a server-based authority, so attempt to parse it as such.
                // If the attempt fails, try to treat it as a registry-based authority.
                try
                {
                    q = ParseServer(p, n);
                    if (q < n) FailExpecting("end of authority", q);
                    uri.authority = input[p..n];
                }
                catch (URISyntaxException x)
                {
                    // Undo results of failed parse
                    uri.userInfo = null;
                    uri.host = null;
                    uri.port = -1;
                    if (requireServerAuthority) throw;
                    // Save the exception in case it doesn't parse as a registry either
                    ex = x;
                    q = p;
                }
            }
            if (q < n)
            {
                if (regChars) uri.authority = input[p..n]; // Registry-based authority
                else if (ex != null) throw ex; // Re-throw exception; it was probably due to a malformed IPv6 address
                else Fail("Illegal character in authority", q);
            }
            return n;
        }

        private int ParseServer(int start, int n)
        {
            int p = start;
            int q;
            // userinfo
            q = Scan(p, n, "/?#", "@");
            if (q >= p && At(q, n, '@'))
            {
                CheckChars(p, q, L_USERINFO, H_USERINFO, "user info");
                uri.userInfo = input[p..q];
                p = q + 1; // Skip '@'
            }
            // hostname, IPv4 address, or IPv6 address
            if (At(p, n, '['))
            {
                // DEVIATION from RFC2396: Support IPv6 addresses, per RFC2732
                p++;
                q = Scan(p, n, "/?#", "]");
                if (q > p && At(q, n, ']'))
                {
                    // look for a "%" scope id
                    int r = Scan(p, q, "", "%");
                    if (r > p)
                    {
                        ParseIPv6Reference(p, r);
                        if (r + 1 == q) Fail("scope id expected");
                        CheckChars(r + 1, q, L_ALPHANUM, H_ALPHANUM, "scope id");
                    }
                    else ParseIPv6Reference(p, q);
                    uri.host = input[(p - 1)..(q + 1)];
                    p = q + 1;
                }
                else FailExpecting("closing bracket for IPv6 address", q);
            }
            else
            {
                q = ParseIPv4Address(p, n);
                if (q <= p) q = ParseHostname(p, n);
                p = q;
            }
            // port
            if (At(p, n, ':'))
            {
                p++;
                q = Scan(p, n, "", "/");
                if (q > p)
                {
                    CheckChars(p, q, L_DIGIT, H_DIGIT, "port number");
                    if (!int.TryParse(input.AsSpan(p, q - p), NumberStyles.None, CultureInfo.InvariantCulture, out int port))
                        Fail("Malformed port number", p);
                    uri.port = port;
                    p = q;
                }
            }
            if (p < n) FailExpecting("port number", p);
            return p;
        }

        /// <summary>Scan a string of decimal digits whose value fits in a byte.</summary>
        private int ScanByte(int start, int n)
        {
            int p = start;
            int q = Scan(p, n, L_DIGIT, H_DIGIT);
            if (q <= p) return q;
            // java Integer.parseInt: too many digits overflows (NumberFormatException)
            if (!int.TryParse(input.AsSpan(p, q - p), NumberStyles.None, CultureInfo.InvariantCulture, out int v)) throw new FormatException();
            if (v > 255) return p;
            return q;
        }

        /// <summary>Scan an IPv4 address. Returns -1 if it isn't one; fails if it is malformed.</summary>
        private int ScanIPv4Address(int start, int n, bool strict)
        {
            int p = start;
            int q;
            int m = Scan(p, n, L_DIGIT | L_DOT, H_DIGIT | H_DOT);
            if (m <= p || (strict && m != n)) return -1;
            for (; ; )
            {
                // Per RFC2732: At most three digits per byte. Further constraint: Each element fits in a byte
                if ((q = ScanByte(p, m)) <= p) break;
                p = q;
                if ((q = Scan(p, m, '.')) <= p) break;
                p = q;
                if ((q = ScanByte(p, m)) <= p) break;
                p = q;
                if ((q = Scan(p, m, '.')) <= p) break;
                p = q;
                if ((q = ScanByte(p, m)) <= p) break;
                p = q;
                if ((q = Scan(p, m, '.')) <= p) break;
                p = q;
                if ((q = ScanByte(p, m)) <= p) break;
                p = q;
                if (q < m) break;
                return q;
            }
            Fail("Malformed IPv4 address", q);
            return -1;
        }

        private int TakeIPv4Address(int start, int n, string expected)
        {
            int p = ScanIPv4Address(start, n, true);
            if (p <= start) FailExpecting(expected, start);
            return p;
        }

        private int ParseIPv4Address(int start, int n)
        {
            int p;
            try
            {
                p = ScanIPv4Address(start, n, false);
            }
            catch (URISyntaxException)
            {
                return -1;
            }
            catch (FormatException)
            {
                return -1;
            }
            if (p > start && p < n)
            {
                // IPv4 address is followed by something - check that it's a ":" as this is the only
                // valid character to follow an address.
                if (input[p] != ':') p = -1;
            }
            if (p > start) uri.host = input[start..p];
            return p;
        }

        private int ParseHostname(int start, int n)
        {
            int p = start;
            int q;
            int l = -1; // Start of last parsed label
            do
            {
                // domainlabel = alphanum [ *( alphanum | "-" ) alphanum ]
                q = Scan(p, n, L_ALPHANUM, H_ALPHANUM);
                if (q <= p) break;
                l = p;
                p = q;
                q = Scan(p, n, L_ALPHANUM | L_DASH, H_ALPHANUM | H_DASH);
                if (q > p)
                {
                    if (input[q - 1] == '-') Fail("Illegal character in hostname", q - 1);
                    p = q;
                }
                q = Scan(p, n, '.');
                if (q <= p) break;
                p = q;
            } while (p < n);
            if (p < n && !At(p, n, ':')) Fail("Illegal character in hostname", p);
            if (l < 0) FailExpecting("hostname", start);
            // for a fully qualified hostname check that the rightmost label starts with an alpha character.
            if (l > start && !Match(input[l], L_ALPHA, H_ALPHA)) Fail("Illegal character in hostname", l);
            uri.host = input[start..p];
            return p;
        }

        // IPv6 address parsing, from RFC2373: IPv6 Addressing Architecture

        private int ParseIPv6Reference(int start, int n)
        {
            int p = start;
            int q;
            bool compressedZeros = false;
            q = ScanHexSeq(p, n);
            if (q > p)
            {
                p = q;
                if (At(p, n, "::"))
                {
                    compressedZeros = true;
                    p = ScanHexPost(p + 2, n);
                }
                else if (At(p, n, ':'))
                {
                    p = TakeIPv4Address(p + 1, n, "IPv4 address");
                    ipv6byteCount += 4;
                }
            }
            else if (At(p, n, "::"))
            {
                compressedZeros = true;
                p = ScanHexPost(p + 2, n);
            }
            if (p < n) Fail("Malformed IPv6 address", start);
            if (ipv6byteCount > 16) Fail("IPv6 address too long", start);
            if (!compressedZeros && ipv6byteCount < 16) Fail("IPv6 address too short", start);
            if (compressedZeros && ipv6byteCount == 16) Fail("Malformed IPv6 address", start);
            return p;
        }

        private int ScanHexPost(int start, int n)
        {
            int p = start;
            int q;
            if (p == n) return p;
            q = ScanHexSeq(p, n);
            if (q > p)
            {
                p = q;
                if (At(p, n, ':'))
                {
                    p++;
                    p = TakeIPv4Address(p, n, "hex digits or IPv4 address");
                    ipv6byteCount += 4;
                }
            }
            else
            {
                p = TakeIPv4Address(p, n, "hex digits or IPv4 address");
                ipv6byteCount += 4;
            }
            return p;
        }

        private int ScanHexSeq(int start, int n)
        {
            int p = start;
            int q;
            q = Scan(p, n, L_HEX, H_HEX);
            if (q <= p) return -1;
            if (At(q, n, '.')) return -1; // Beginning of IPv4 address
            if (q > p + 4) Fail("IPv6 hexadecimal digit sequence too long", p);
            ipv6byteCount += 2;
            p = q;
            while (p < n)
            {
                if (!At(p, n, ':')) break;
                if (At(p + 1, n, ':')) break; // "::"
                p++;
                q = Scan(p, n, L_HEX, H_HEX);
                if (q <= p) FailExpecting("digits for an IPv6 address", p);
                if (At(q, n, '.'))
                {
                    // Beginning of IPv4 address
                    p--;
                    break;
                }
                if (q > p + 4) Fail("IPv6 hexadecimal digit sequence too long", p);
                ipv6byteCount += 2;
                p = q;
            }
            return p;
        }
    }
}
