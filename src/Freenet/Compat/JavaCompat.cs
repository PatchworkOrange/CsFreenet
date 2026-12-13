using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Freenet.Compat;

/// <summary>
/// Java String / StringBuilder / collection methods with Java's exact semantics, for code ported
/// mostly mechanically (the content filters) where .NET's look-alikes differ: culture-sensitive
/// IndexOf/StartsWith, Trim's whitespace set, Substring's (start, length), Split keeping trailing
/// empties and capture groups, and Map.get throwing on a missing key.
/// </summary>
public static class JavaStringExtensions
{
    public static char JCharAt(this string s, int i) => s[i];

    public static char JCharAt(this StringBuilder s, int i) => s[i];

    public static string JSubstring(this string s, int begin) => s.Substring(begin);

    /// <summary>String.substring(begin, end).</summary>
    public static string JSubstring(this string s, int begin, int end)
    {
        if (begin < 0 || end > s.Length || begin > end) throw new ArgumentOutOfRangeException(nameof(begin), "begin " + begin + ", end " + end + ", length " + s.Length);
        return s.Substring(begin, end - begin);
    }

    public static string JSubstring(this StringBuilder s, int begin) => s.ToString(begin, s.Length - begin);

    public static string JSubstring(this StringBuilder s, int begin, int end) => s.ToString(begin, end - begin);

    public static bool JEquals(this object a, object? b) => a.Equals(b);

    public static bool JEqualsIgnoreCase(this string a, string? b)
    {
        if (b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
        {
            char c1 = a[i], c2 = b[i];
            if (c1 == c2) continue;
            char u1 = char.ToUpperInvariant(c1), u2 = char.ToUpperInvariant(c2);
            if (u1 == u2) continue;
            if (char.ToLowerInvariant(u1) == char.ToLowerInvariant(u2)) continue;
            return false;
        }
        return true;
    }

    public static string JToLowerCase(this string s) => s.ToLowerInvariant();

    public static string JToUpperCase(this string s) => s.ToUpperInvariant();

    private static readonly char[] TrimChars = Enumerable.Range(0, 0x21).Select(i => (char)i).ToArray();

    /// <summary>String.trim(): removes chars &lt;= U+0020.</summary>
    public static string JTrim(this string s) => s.Trim(TrimChars);

    public static int JIndexOf(this string s, char c) => s.IndexOf(c);

    public static int JIndexOf(this string s, char c, int from)
    {
        if (from < 0) from = 0;
        if (from >= s.Length) return -1;
        return s.IndexOf(c, from);
    }

    public static int JIndexOf(this string s, string t) => s.IndexOf(t, StringComparison.Ordinal);

    public static int JIndexOf(this string s, string t, int from)
    {
        if (from < 0) from = 0;
        if (from > s.Length) return t.Length == 0 ? s.Length : -1;
        return s.IndexOf(t, from, StringComparison.Ordinal);
    }

    public static int JIndexOf(this StringBuilder s, string t) => s.ToString().IndexOf(t, StringComparison.Ordinal);

    public static int JLastIndexOf(this string s, char c) => s.LastIndexOf(c);

    public static int JLastIndexOf(this string s, char c, int from)
    {
        if (from < 0) return -1;
        if (from >= s.Length) from = s.Length - 1;
        return s.LastIndexOf(c, from);
    }

    public static int JLastIndexOf(this string s, string t) => s.LastIndexOf(t, StringComparison.Ordinal);

    public static bool JStartsWith(this string s, string prefix) => s.StartsWith(prefix, StringComparison.Ordinal);

    public static bool JStartsWith(this string s, string prefix, int offset) =>
        offset >= 0 && offset <= s.Length - prefix.Length && string.CompareOrdinal(s, offset, prefix, 0, prefix.Length) == 0;

    public static bool JEndsWith(this string s, string suffix) => s.EndsWith(suffix, StringComparison.Ordinal);

    public static bool JContains(this string s, string t) => s.Contains(t, StringComparison.Ordinal);

    public static bool JContains(this string s, char c) => s.Contains(c);

    public static bool JIsEmpty(this string s) => s.Length == 0;

    public static bool JIsEmpty(this StringBuilder s) => s.Length == 0;

    public static string JReplace(this string s, char a, char b) => s.Replace(a, b);

    public static string JReplace(this string s, string a, string b) => s.Replace(a, b, StringComparison.Ordinal);

    public static int JCompareTo(this string a, string b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i]) return a[i] - b[i];
        return a.Length - b.Length;
    }

    public static int JCodePointAt(this string s, int i) => char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? char.ConvertToUtf32(s[i], s[i + 1]) : s[i];

    public static void JSetLength(this StringBuilder sb, int n)
    {
        if (n > sb.Length) sb.Append('\0', n - sb.Length);
        else sb.Length = n;
    }

    public static StringBuilder JDeleteCharAt(this StringBuilder sb, int i) => sb.Remove(i, 1);

    /// <summary>StringBuilder.delete(start, end): end is clamped to the length.</summary>
    public static StringBuilder JDelete(this StringBuilder sb, int start, int end)
    {
        if (end > sb.Length) end = sb.Length;
        if (start < 0 || start > end) throw new ArgumentOutOfRangeException(nameof(start));
        return sb.Remove(start, end - start);
    }

    public static StringBuilder JReverse(this StringBuilder sb)
    {
        char[] a = sb.ToString().ToCharArray();
        Array.Reverse(a);
        // Java keeps surrogate pairs in order
        for (int i = 0; i < a.Length - 1; i++)
        {
            if (char.IsLowSurrogate(a[i]) && char.IsHighSurrogate(a[i + 1]))
            {
                (a[i], a[i + 1]) = (a[i + 1], a[i]);
                i++;
            }
        }
        sb.Clear();
        sb.Append(a);
        return sb;
    }

    // -- regular expressions (java.util.regex syntax is close enough to .NET's for fred's patterns) --

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> cache = new();

    internal static Regex Compile(string regex) => cache.GetOrAdd(regex, r => new Regex(r, RegexOptions.CultureInvariant));

    private static Regex CompileWhole(string regex) => cache.GetOrAdd("\0whole\0" + regex, _ => new Regex(@"\A(?:" + regex + @")\z", RegexOptions.CultureInvariant));

    /// <summary>String.matches(regex): the whole string must match.</summary>
    public static bool JMatches(this string s, string regex) => CompileWhole(regex).IsMatch(s);

    /// <summary>String.split(regex) (limit 0): no capture groups in the result, trailing empty strings removed, no leading empty string for a zero-width match at 0.</summary>
    public static string[] JSplit(this string s, string regex)
    {
        if (s.Length == 0) return [""];
        var list = new List<string>();
        int index = 0;
        foreach (Match m in Compile(regex).Matches(s))
        {
            if (m.Length == 0 && m.Index == 0) continue; // zero-width match at the beginning
            if (m.Length == 0 && m.Index >= s.Length) continue;
            list.Add(s.Substring(index, m.Index - index));
            index = m.Index + m.Length;
        }
        if (index == 0 && list.Count == 0) return [s];
        list.Add(s.Substring(index));
        int n = list.Count;
        while (n > 0 && list[n - 1].Length == 0) n--;
        return list.GetRange(0, n).ToArray();
    }

    /// <summary>String.split(regex, limit): limit &gt; 0 caps the parts, limit &lt; 0 keeps trailing empty strings.</summary>
    public static string[] JSplit(this string s, string regex, int limit)
    {
        if (limit == 0) return JSplit(s, regex);
        if (s.Length == 0) return [""];
        var list = new List<string>();
        int index = 0;
        foreach (Match m in Compile(regex).Matches(s))
        {
            if (limit > 0 && list.Count == limit - 1) break;
            if (m.Length == 0 && m.Index == 0) continue;
            if (m.Length == 0 && m.Index >= s.Length) continue;
            list.Add(s.Substring(index, m.Index - index));
            index = m.Index + m.Length;
        }
        if (index == 0 && list.Count == 0) return [s];
        list.Add(s.Substring(index));
        return list.ToArray();
    }

    /// <summary>Converts a java.util.regex replacement string to .NET's syntax.</summary>
    private static string ConvertReplacement(string repl)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < repl.Length; i++)
        {
            char c = repl[i];
            if (c == '\\' && i + 1 < repl.Length)
            {
                char n = repl[++i];
                sb.Append(n == '$' ? "$$" : n.ToString());
            }
            else if (c == '$' && i + 1 < repl.Length && char.IsAsciiDigit(repl[i + 1]))
            {
                sb.Append("${");
                while (i + 1 < repl.Length && char.IsAsciiDigit(repl[i + 1])) sb.Append(repl[++i]);
                sb.Append('}');
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static string JReplaceAll(this string s, string regex, string replacement) => Compile(regex).Replace(s, ConvertReplacement(replacement));

    public static string JReplaceFirst(this string s, string regex, string replacement) => Compile(regex).Replace(s, ConvertReplacement(replacement), 1);
}

/// <summary>java.util collection methods with Java semantics.</summary>
public static class JavaCollectionExtensions
{
    public static bool JAdd<T>(this ISet<T> set, T item) => set.Add(item);

    public static bool JAdd<T>(this List<T> list, T item)
    {
        list.Add(item);
        return true;
    }

    public static void JAdd<T>(this List<T> list, int index, T item) => list.Insert(index, item);

    public static bool JAddAll<T>(this ICollection<T> c, IEnumerable<T> items)
    {
        bool changed = false;
        foreach (T t in items)
        {
            if (c is ISet<T> s) changed |= s.Add(t);
            else
            {
                c.Add(t);
                changed = true;
            }
        }
        return changed;
    }

    public static T JGet<T>(this IList<T> list, int i) => list[i];

    public static T JSet<T>(this IList<T> list, int i, T v)
    {
        T old = list[i];
        list[i] = v;
        return old;
    }

    public static List<T> JSubList<T>(this List<T> list, int from, int to) => list.GetRange(from, to - from);

    /// <summary>Map.get: null (default) for a missing key.</summary>
    public static V? JGet<K, V>(this IDictionary<K, V> map, K key) where K : notnull => map.TryGetValue(key, out V? v) ? v : default;

    public static V? JGet<K, V>(this Dictionary<K, V> map, K key) where K : notnull => map.TryGetValue(key, out V? v) ? v : default;

    /// <summary>Map.put: returns the previous value or null.</summary>
    public static V? JPut<K, V>(this IDictionary<K, V> map, K key, V value) where K : notnull
    {
        map.TryGetValue(key, out V? old);
        map[key] = value;
        return old;
    }

    public static V? JPut<K, V>(this Dictionary<K, V> map, K key, V value) where K : notnull
    {
        map.TryGetValue(key, out V? old);
        map[key] = value;
        return old;
    }

    public static V? JRemove<K, V>(this Dictionary<K, V> map, K key) where K : notnull => map.Remove(key, out V? v) ? v : default;

    public static bool JRemove<T>(this ISet<T> set, T item) => set.Remove(item);

    /// <summary>List.remove(int index).</summary>
    public static T JRemoveAt<T>(this List<T> list, int index)
    {
        T t = list[index];
        list.RemoveAt(index);
        return t;
    }

    /// <summary>List.remove(Object).</summary>
    public static bool JRemove<T>(this List<T> list, T item) => list.Remove(item);

    public static bool JContains<T>(this ICollection<T> c, T item) => c.Contains(item);

    public static bool JContains<T>(this List<T> c, T item) => c.Contains(item);

    public static bool JContains<T>(this HashSet<T> c, T item) => c.Contains(item);

    public static bool JIsEmpty<T>(this ICollection<T> c) => c.Count == 0;

    public static bool JIsEmpty<T>(this List<T> c) => c.Count == 0;

    public static bool JIsEmpty<K, V>(this OrderedDictionary<K, V> c) where K : notnull => c.Count == 0;

    /// <summary>Collection.toArray(new T[n]): elements cast to T.</summary>
    public static T[] JToArray<T>(this System.Collections.IEnumerable e) => e.Cast<T>().ToArray();

    /// <summary>List.sort(Comparator): stable, like Java.</summary>
    public static void JSort<T>(this IList<T> l, IComparer<T>? c) => JavaArrays.SortList(l, c);

    public static bool JIsEmpty<T>(this HashSet<T> c) => c.Count == 0;

    public static bool JIsEmpty<K, V>(this Dictionary<K, V> c) where K : notnull => c.Count == 0;

    public static int JIndexOf<T>(this IList<T> list, T item) => list.IndexOf(item);

    public static int JIndexOf<T>(this T[] a, T item) => Array.IndexOf(a, item);
}

/// <summary>java.lang.Character predicates.</summary>
public static class JavaChar
{
    public static bool IsLetter(char c) => char.IsLetter(c);

    public static bool IsLetterOrDigit(char c) => char.IsLetterOrDigit(c);

    public static bool IsDigit(char c) => char.IsDigit(c);

    public static bool IsUpperCase(char c) => char.IsUpper(c);

    public static bool IsLowerCase(char c) => char.IsLower(c);

    /// <summary>Character.isWhitespace: Unicode space separators except non-breaking spaces, plus \t \n \u000B \f \r \u001C-\u001F.</summary>
    public static bool IsWhitespace(char c) => Java.IsWhitespace(c);

    public static bool IsSpaceChar(char c) => Java.IsSpaceChar(c);

    public static bool IsISOControl(char c) => Java.IsISOControl(c);

    public static char ToLowerCase(char c) => char.ToLowerInvariant(c);

    public static char ToUpperCase(char c) => char.ToUpperInvariant(c);

    public static int Digit(char c, int radix) => Java.Digit(c, radix);

    public static bool IsHighSurrogate(char c) => char.IsHighSurrogate(c);

    public static bool IsLowSurrogate(char c) => char.IsLowSurrogate(c);

    public static int ToCodePoint(char h, char l) => char.ConvertToUtf32(h, l);

    public static string ToChars(int cp) => char.ConvertFromUtf32(cp);

    public static bool IsValidCodePoint(int cp) => cp >= 0 && cp <= 0x10FFFF;

    public static bool IsSupplementaryCodePoint(int cp) => cp >= 0x10000 && cp <= 0x10FFFF;
}

/// <summary>java.lang number parsing/formatting.</summary>
public static class JavaNum
{
    /// <summary>Integer/Long.compare.</summary>
    public static int Compare(long x, long y) => x < y ? -1 : x == y ? 0 : 1;

    /// <summary>Double.compare: -0.0 &lt; 0.0, and NaN is greater than everything and equal to itself.</summary>
    public static int Compare(double x, double y)
    {
        if (x < y) return -1;
        if (x > y) return 1;
        long a = DoubleToLongBits(x), b = DoubleToLongBits(y);
        return a == b ? 0 : a < b ? -1 : 1;
    }

    /// <summary>Boolean.parseBoolean: true iff "true", ignoring case.</summary>
    public static bool ParseBoolean(string? s) => string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Long/Integer.signum.</summary>
    public static int Signum(long x) => Math.Sign(x);

    /// <summary>Double.doubleToLongBits: all NaNs collapse to the canonical 0x7ff8000000000000.</summary>
    public static long DoubleToLongBits(double d) => double.IsNaN(d) ? 0x7ff8000000000000L : BitConverter.DoubleToInt64Bits(d);

    public static int ParseInt(string s) => Java.ParseInt(s);

    public static int ParseInt(string s, int radix) => Java.ParseInt(s, radix);

    public static long ParseLong(string s) => Java.ParseLong(s);

    /// <summary>Long.parseLong(s, radix).</summary>
    public static long ParseLong(string s, int radix) => Java.ParseLong(s, radix);

    public static double ParseDouble(string s) => Java.ParseDouble(s);

    public static float ParseFloat(string s) => Java.ParseFloat(s);

    public static string ToHexString(int i) => Java.IntToHexString(i);

    public static string ToString(int i) => i.ToString(CultureInfo.InvariantCulture);

    public static string ToString(int i, int radix) => radix == 10 ? i.ToString(CultureInfo.InvariantCulture) : (i < 0 ? "-" : "") + Convert.ToString(Math.Abs((long)i), radix);

    public const int MAX_VALUE = int.MaxValue;
}

/// <summary>java.lang.String static helpers.</summary>
public static class JavaString
{
    public static string ValueOf(object? o) => o switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        double d => Java.DoubleToString(d),
        float f => Java.FloatToString(f),
        char[] cs => new string(cs),
        IFormattable fm => fm.ToString(null, CultureInfo.InvariantCulture),
        _ => o.ToString() ?? "null",
    };

    public static string ValueOf(char c) => c.ToString();

    /// <summary>String.format with Java's Formatter syntax (common conversions: s S d x X o f e g c b n %), Locale.ROOT.</summary>
    public static string Format(string format, params object?[] args) => JavaFormatter.Format(format, args);

    /// <summary>String.format(Locale, ...): fred passes English/US locales, which format like the invariant culture.</summary>
    public static string Format(CultureInfo locale, string format, params object?[] args) => JavaFormatter.Format(format, args);
}

/// <summary>java.util.Formatter subset.</summary>
public static class JavaFormatter
{
    private static readonly System.Text.RegularExpressions.Regex Spec =
        new(@"%(\d+\$)?([-#+ 0,(<]*)(\d+)?(\.\d+)?([a-zA-Z%])");

    public static string Format(string format, params object?[] args)
    {
        int next = 0;
        object? last = null;
        return Spec.Replace(format, m =>
        {
            char conv = m.Groups[5].Value[0];
            if (conv == '%') return Pad("%", m.Groups[3].Value, m.Groups[2].Value);
            if (conv == 'n') return "\n";
            string flags = m.Groups[2].Value;
            object? arg;
            if (m.Groups[1].Success) arg = args[int.Parse(m.Groups[1].Value.TrimEnd('$')) - 1];
            else if (flags.Contains('<')) arg = last;
            else arg = args[next++];
            last = arg;
            int? prec = m.Groups[4].Success ? int.Parse(m.Groups[4].Value[1..]) : null;
            string s;
            switch (char.ToLowerInvariant(conv))
            {
                case 's':
                    s = arg == null ? "null" : JavaString.ValueOf(arg);
                    if (prec.HasValue && s.Length > prec.Value) s = s[..prec.Value];
                    break;
                case 'b':
                    s = arg is bool b ? (b ? "true" : "false") : (arg != null ? "true" : "false");
                    break;
                case 'c':
                    s = arg is int ci ? char.ConvertFromUtf32(ci) : Convert.ToChar(arg).ToString();
                    break;
                case 'd':
                {
                    var v = Convert.ToDecimal(arg, CultureInfo.InvariantCulture);
                    s = Math.Abs(v).ToString(flags.Contains(',') ? "#,0" : "0", CultureInfo.InvariantCulture);
                    s = Sign(v < 0, s, flags);
                    break;
                }
                case 'x':
                case 'o':
                {
                    long v = Convert.ToInt64(arg, CultureInfo.InvariantCulture);
                    if (arg is int iv) v = (uint)iv;
                    else if (arg is short sv) v = (ushort)sv;
                    else if (arg is sbyte bv) v = (byte)bv;
                    s = conv is 'x' or 'X' ? Convert.ToString(v, 16) : Convert.ToString(v, 8);
                    if (flags.Contains('#')) s = (conv is 'x' or 'X' ? "0x" : "0") + s;
                    break;
                }
                case 'f':
                case 'e':
                case 'g':
                {
                    double v = Convert.ToDouble(arg, CultureInfo.InvariantCulture);
                    int p = prec ?? 6;
                    string fmt = char.ToLowerInvariant(conv) switch
                    {
                        'f' => (flags.Contains(',') ? "#,0." : "0.") + new string('0', p),
                        'e' => "0." + new string('0', p) + "e+00",
                        _ => "G" + Math.Max(1, p),
                    };
                    if (p == 0 && fmt.EndsWith('.')) fmt = fmt.TrimEnd('.');
                    if (fmt.StartsWith("0.e") || fmt.StartsWith("0e")) fmt = "0e+00";
                    if (double.IsNaN(v)) s = "NaN";
                    else if (double.IsInfinity(v)) s = "Infinity";
                    else s = Math.Abs(v).ToString(fmt, CultureInfo.InvariantCulture);
                    s = Sign(v < 0 || (v == 0 && double.IsNegative(v)), s, flags);
                    break;
                }
                default:
                    throw new FormatException("Unsupported format conversion: " + m.Value);
            }
            if (char.IsUpper(conv)) s = s.ToUpperInvariant();
            return Pad(s, m.Groups[3].Value, flags);
        });
    }

    private static string Sign(bool negative, string digits, string flags)
    {
        if (negative) return flags.Contains('(') ? "(" + digits + ")" : "-" + digits;
        if (flags.Contains('+')) return "+" + digits;
        if (flags.Contains(' ')) return " " + digits;
        return digits;
    }

    private static string Pad(string s, string width, string flags)
    {
        if (width.Length == 0) return s;
        int w = int.Parse(width);
        if (s.Length >= w) return s;
        if (flags.Contains('-')) return s.PadRight(w);
        if (flags.Contains('0'))
        {
            int signLen = s.Length > 0 && (s[0] == '-' || s[0] == '+' || s[0] == ' ') ? 1 : 0;
            return s[..signLen] + new string('0', w - s.Length) + s[signLen..];
        }
        return s.PadLeft(w);
    }
}

/// <summary>java.util.Arrays.asList.</summary>
public static class JavaArrays
{
    public static List<T> AsList<T>(params T[] items) => new(items);

    public static IEnumerable<T> Stream<T>(T[] a) => a;

    /// <summary>new T[n][m] (Java rectangular allocation of a jagged array).</summary>
    public static T[][] NewJagged<T>(int n, int m)
    {
        var a = new T[n][];
        for (int i = 0; i < n; i++) a[i] = new T[m];
        return a;
    }

    public static void Fill<T>(T[] a, T v) => Array.Fill(a, v);

    public static void Fill<T>(T[] a, int from, int to, T v) => Array.Fill(a, v, from, to - from);

    /// <summary>Arrays.deepEquals for arrays of arrays/objects.</summary>
    public static bool DeepEquals(object?[]? a, object?[]? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
        {
            object? x = a[i], y = b[i];
            if (ReferenceEquals(x, y)) continue;
            if (x is byte[] bx && y is byte[] by) { if (!bx.AsSpan().SequenceEqual(by)) return false; }
            else if (x is object?[] ox && y is object?[] oy) { if (!DeepEquals(ox, oy)) return false; }
            else if (x == null || !x.Equals(y)) return false;
        }
        return true;
    }

    public static T[] CopyOf<T>(T[] a, int n)
    {
        var r = new T[n];
        Array.Copy(a, r, Math.Min(n, a.Length));
        return r;
    }

    public static T[] CopyOfRange<T>(T[] a, int from, int to)
    {
        if (from > a.Length || from < 0) throw new IndexOutOfRangeException();
        var r = new T[to - from];
        Array.Copy(a, from, r, 0, Math.Min(to, a.Length) - from);
        return r;
    }

    public static bool Equals<T>(T[]? a, T[]? b) => Java.ArraysEquals(a, b);

    /// <summary>Collections.addAll.</summary>
    public static bool AddAll<T>(ICollection<T> c, params T[] items) => c.JAddAll(items);

    public static ISet<T> Unmodifiable<T>(ISet<T> s) => s;

    public static IDictionary<K, V> UnmodifiableMap<K, V>(IDictionary<K, V> m) where K : notnull => m;

    public static IList<T> UnmodifiableList<T>(IList<T> l) => l;

    public static string ToString<T>(T[]? a) => a == null ? "null" : "[" + string.Join(", ", a) + "]";

    public static T[] Clone<T>(T[] a) => (T[])a.Clone();

    public static int HashCode(byte[]? a) => Java.ArraysHashCode(a);

    /// <summary>Arrays.sort: natural ordering (strings by UTF-16 code unit). Java's object sort is stable; so is this.</summary>
    public static void Sort<T>(T[] a) => SortStable(a, JavaComparer<T>.Natural);

    public static void Sort<T>(T[] a, IComparer<T>? c) => SortStable(a, c ?? JavaComparer<T>.Natural);

    public static void Sort<T>(T[] a, int from, int to) => Array.Sort(a, from, to - from, JavaComparer<T>.Natural);

    private static void SortStable<T>(T[] a, IComparer<T> c)
    {
        // primitives: any correct sort gives the same result; objects: Java guarantees stability
        if (typeof(T).IsPrimitive) { Array.Sort(a, c); return; }
        var sorted = a.Select((x, i) => (x, i)).OrderBy(p => p.x, c).ThenBy(p => p.i).Select(p => p.x).ToArray();
        Array.Copy(sorted, a, a.Length);
    }

    /// <summary>Collections.sort (stable).</summary>
    public static void SortList<T>(IList<T> list, IComparer<T>? c = null)
    {
        var arr = list.ToArray();
        Sort(arr, c);
        for (int i = 0; i < arr.Length; i++) list[i] = arr[i];
    }
}

/// <summary>java.io file stream constructors.</summary>
public static class JavaIO
{
    /// <summary>FileOutputStream.getFD().sync(): flush to the disk.</summary>
    public static void Sync(Stream s)
    {
        if (s is FileStream fs) fs.Flush(true);
        else s.Flush();
    }

    /// <summary>new BufferedReader(r) / new InputStreamReader(s[, charset]) (the translator maps both to TextReader).</summary>
    public static TextReader Reader(TextReader r) => r;

    public static TextReader Reader(TextReader r, int size) => r;

    public static TextReader Reader(Stream s) => JavaCharsets.NewReader(s, System.Text.Encoding.UTF8);

    public static TextReader Reader(Stream s, string charset) => JavaCharsets.NewReader(s, charset);

    public static TextReader Reader(Stream s, System.Text.Encoding e) => JavaCharsets.NewReader(s, e);

    /// <summary>new BufferedWriter(w): StreamWriters already buffer.</summary>
    public static TextWriter Buffered(TextWriter w) => w;

    public static TextWriter Buffered(TextWriter w, int size) => w;

    /// <summary>new File(parent, child); a null parent means child alone, as Java.</summary>
    public static FileInfo NewFile(FileInfo? parent, string child) => new(parent == null ? child : Path.Combine(parent.ToString(), child));

    public static FileInfo NewFile(string? parent, string child) => new(string.IsNullOrEmpty(parent) ? child : Path.Combine(parent, child));

    public static FileInfo NewFile(DirectoryInfo? parent, string child) => new(parent == null ? child : Path.Combine(parent.ToString(), child));

    public static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    public static FileStream OpenRead(FileInfo f) => OpenRead(f.FullName);

    public static FileStream OpenWrite(string path) => new(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);

    public static FileStream OpenWrite(FileInfo f) => OpenWrite(f.FullName);

    public static FileStream OpenWrite(FileInfo f, bool append) => OpenWrite(f.FullName, append);

    public static FileStream OpenWrite(string path, bool append) => new(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
}

/// <summary>A java.util.regex.Pattern (backed by .NET Regex; fred's patterns use the common syntax).</summary>
public sealed class JavaPattern
{
    public const int CASE_INSENSITIVE = 2;
    public const int MULTILINE = 8;
    public const int DOTALL = 32;
    public const int UNICODE_CASE = 64;

    internal readonly Regex regex;
    internal readonly Regex whole;
    internal readonly Regex prefix;
    private readonly string pattern;

    private JavaPattern(string pattern, int flags)
    {
        this.pattern = pattern;
        var opts = RegexOptions.CultureInvariant;
        if ((flags & CASE_INSENSITIVE) != 0) opts |= RegexOptions.IgnoreCase;
        if ((flags & MULTILINE) != 0) opts |= RegexOptions.Multiline;
        if ((flags & DOTALL) != 0) opts |= RegexOptions.Singleline;
        regex = new Regex(pattern, opts);
        whole = new Regex(@"\A(?:" + pattern + @")\z", opts);
        prefix = new Regex(@"\G(?:" + pattern + ")", opts);
    }

    public static JavaPattern Compile(string pattern) => new(pattern, 0);

    /// <summary>Pattern.matches(regex, input).</summary>
    public static bool Matches(string regex, string input) => input.JMatches(regex);

    public static JavaPattern Compile(string pattern, int flags) => new(pattern, flags);

    public JavaMatcher Matcher(string input) => new(this, input);

    public string GetPattern() => pattern;

    public override string ToString() => pattern;
}

/// <summary>A java.util.regex.Matcher.</summary>
public sealed class JavaMatcher
{
    private readonly JavaPattern p;
    private readonly string input;
    private Match? m;
    private int findFrom;

    internal JavaMatcher(JavaPattern p, string input)
    {
        this.p = p;
        this.input = input;
    }

    /// <summary>Matcher.matches(): the whole input must match.</summary>
    public bool JMatches()
    {
        m = p.whole.Match(input);
        return m.Success;
    }

    public bool Matches() => JMatches();

    public bool LookingAt()
    {
        m = p.prefix.Match(input, 0);
        return m.Success;
    }

    public bool Find()
    {
        if (findFrom > input.Length)
        {
            m = null;
            return false;
        }
        m = p.regex.Match(input, findFrom);
        if (!m.Success) return false;
        findFrom = m.Length == 0 ? m.Index + m.Length + 1 : m.Index + m.Length;
        return true;
    }

    public string? Group() => Group(0);

    public string? Group(int n)
    {
        if (m == null || !m.Success) throw new InvalidOperationException("No match found");
        Group g = m.Groups[n];
        return g.Success ? g.Value : null;
    }

    public string? Group(string name)
    {
        if (m == null || !m.Success) throw new InvalidOperationException("No match found");
        Group g = m.Groups[name];
        return g.Success ? g.Value : null;
    }

    public int GroupCount() => p.regex.GetGroupNumbers().Length - 1;

    public int Start() => m!.Index;

    public int End() => m!.Index + m.Length;

    public string ReplaceAll(string replacement) => p.regex.Replace(input, replacement.Replace("$$", "$$$$"));
}

/// <summary>java.net.URLDecoder.decode(s, "UTF-8").</summary>
public static class JavaURLDecoder
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false, false);

    /// <exception cref="ArgumentException">Malformed escapes, as Java's IllegalArgumentException.</exception>
    public static string Decode(string s)
    {
        bool needToChange = false;
        int numChars = s.Length;
        var sb = new StringBuilder(numChars > 500 ? numChars / 2 : numChars);
        int i = 0;
        byte[]? bytes = null;
        while (i < numChars)
        {
            char c = s[i];
            switch (c)
            {
                case '+':
                    sb.Append(' ');
                    i++;
                    needToChange = true;
                    break;
                case '%':
                    bytes ??= new byte[(numChars - i) / 3];
                    int pos = 0;
                    while (i + 2 < numChars && c == '%')
                    {
                        int v = HexValue(s[i + 1]) * 16 + HexValue(s[i + 2]);
                        if (v < 0) throw new ArgumentException("URLDecoder: Illegal hex characters in escape (%) pattern");
                        bytes[pos++] = (byte)v;
                        i += 3;
                        if (i < numChars) c = s[i];
                    }
                    if (i < numChars && c == '%') throw new ArgumentException("URLDecoder: Incomplete trailing escape (%) pattern");
                    sb.Append(Utf8.GetString(bytes, 0, pos));
                    needToChange = true;
                    break;
                default:
                    sb.Append(c);
                    i++;
                    break;
            }
        }
        return needToChange ? sb.ToString() : s;
    }

    private static int HexValue(char c)
    {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        return -1000;
    }
}

/// <summary>java.net.URLEncoder.encode(s, "UTF-8").</summary>
public static class JavaURLEncoder
{
    public static string Encode(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (byte b in JavaURI.JavaUtf8(s))
        {
            char c = (char)b;
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '*' || c == '_') sb.Append(c);
            else if (c == ' ') sb.Append('+');
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }
}

public static class JavaMiscExtensions
{
    public static int JRead(this TextReader r) => r.Read();

    public static int JRead(this TextReader r, char[] buf) => r.Read(buf, 0, buf.Length) is var n && n <= 0 ? -1 : n;

    public static int JRead(this TextReader r, char[] buf, int off, int len) => r.Read(buf, off, len) is var n && n <= 0 ? -1 : n;

    public static int JRead(this Stream s) => s.ReadByte();

    public static int JRead(this Stream s, byte[] buf) => s.Read(buf, 0, buf.Length) is var n && n <= 0 ? -1 : n;

    public static int JRead(this Stream s, byte[] buf, int off, int len) => s.Read(buf, off, len) is var n && n <= 0 && len > 0 ? -1 : n;

    public static bool JIsEmpty<T>(this Stack<T> s) => s.Count == 0;

    public static bool JContains<T>(this Stack<T> s, T item) => s.Contains(item);

    public static V? JRemove<K, V>(this IDictionary<K, V> map, K key) where K : notnull => map.Remove(key, out V? v) ? v : default;

    public static bool JIsEmpty<T>(this Queue<T> s) => s.Count == 0;

    public static bool JAdd<T>(this IList<T> list, T item)
    {
        list.Add(item);
        return true;
    }

    public static void JAdd<T>(this IList<T> list, int index, T item) => list.Insert(index, item);

    public static bool JRemove<T>(this IList<T> list, T item) => list.Remove(item);

    public static bool JRemove<T>(this ICollection<T> c, T item) => c.Remove(item);

    public static bool JAdd<T>(this ICollection<T> c, T item)
    {
        if (c is ISet<T> s) return s.Add(item);
        c.Add(item);
        return true;
    }

    public static void JRemove<T>(this IRemovableIterator<T> it) => it.Remove();

    /// <summary>List.remove(int index) for lists of non-int elements.</summary>
    public static T JRemove<T>(this IList<T> list, int index)
    {
        T x = list[index];
        list.RemoveAt(index);
        return x;
    }

    /// <summary>InputStream.skip: reads and discards; returns the number skipped.</summary>
    public static long Skip(this Stream s, long n)
    {
        if (n <= 0) return 0;
        if (s is FilterInputStream f) return f.Skip(n);
        var buf = new byte[(int)Math.Min(n, 8192)];
        long left = n;
        while (left > 0)
        {
            int r = s.Read(buf, 0, (int)Math.Min(buf.Length, left));
            if (r <= 0) break;
            left -= r;
        }
        return n - left;
    }

    /// <summary>File.delete().</summary>
    public static bool JDelete(this FileInfo f)
    {
        try
        {
            f.Refresh();
            if (!f.Exists) return false;
            f.Delete();
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static string JConcat(this string a, string b) => a + b;

    /// <summary>Class.getName() (the .NET full name).</summary>
    public static string GetName(this Type t) => t.FullName ?? t.Name;

    public static string GetSimpleName(this Type t) => t.Name;

    public static string? GetMethodName(this System.Diagnostics.StackFrame f) => f.GetMethod()?.Name;

    /// <summary>Throwable.initCause: sets the inner exception of an exception created without one.</summary>
    public static T InitCause<T>(this T e, Exception cause) where T : Exception
    {
        typeof(Exception).GetField("_innerException", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(e, cause);
        return e;
    }

    /// <summary>Map.Entry.getKey()/getValue() on a KeyValuePair.</summary>
    public static K GetKey<K, V>(this KeyValuePair<K, V> e) => e.Key;

    public static V GetValue<K, V>(this KeyValuePair<K, V> e) => e.Value;

    public static void PrintStackTrace(this Exception e) => Console.Error.WriteLine(e);

    public static System.Diagnostics.StackFrame[] GetStackTrace(this Exception e) => new System.Diagnostics.StackTrace(e).GetFrames() ?? [];
}

/// <summary>java.nio.charset.MalformedInputException.</summary>
public class MalformedInputException : IOException
{
    public MalformedInputException(int inputLength) : base("Input length = " + inputLength) { }
}

/// <summary>Java charsets for Readers/Writers: replacement on malformed input, no BOM handling.</summary>
public static class JavaCharsets
{
    static JavaCharsets()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Charset.forName with Java's defaults for Readers and Writers (decode: U+FFFD; encode: '?').</summary>
    /// <exception cref="ArgumentException">Unknown charset (UnsupportedEncodingException).</exception>
    public static Encoding ForName(string name)
    {
        string n = name.Trim().ToUpperInvariant().Replace('_', '-');
        switch (n)
        {
            case "UTF-8":
            case "UTF8":
                return new UTF8Encoding(false, false);
            case "UTF-16BE":
                return new UnicodeEncoding(true, false, false);
            case "UTF-16LE":
                return new UnicodeEncoding(false, false, false);
            case "UTF-16":
                return new UnicodeEncoding(true, false, false);
            case "UTF-32BE":
                return new UTF32Encoding(true, false, false);
            case "UTF-32LE":
                return new UTF32Encoding(false, false, false);
            case "UTF-32":
                return new UTF32Encoding(true, false, false);
        }
        Encoding e = Encoding.GetEncoding(name);
        return Encoding.GetEncoding(e.CodePage, new EncoderReplacementFallback("?"), new DecoderReplacementFallback("�"));
    }

    public static bool IsSupported(string name)
    {
        try
        {
            ForName(name);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    public static TextReader NewReader(Stream s, System.Text.Encoding e) => new StreamReader(s, e, false, 4096, true);

    public static TextWriter NewWriter(Stream s, System.Text.Encoding e) => new StreamWriter(s, e is System.Text.UTF8Encoding ? new System.Text.UTF8Encoding(false) : e, 4096, true);

    public static TextReader NewReader(Stream s, string charset) => new StreamReader(s, ForName(charset), false, 4096, true);

    public static TextWriter NewWriter(Stream s, string charset) => new StreamWriter(s, ForName(charset), 4096, true);
}

/// <summary>java.util.StringTokenizer.</summary>
public sealed class JavaStringTokenizer
{
    private readonly List<string> tokens;
    private int pos;

    public JavaStringTokenizer(string s, string delims = " \t\n\r\f") => tokens = Java.Tokenize(s, delims);

    public bool HasMoreTokens() => pos < tokens.Count;

    public bool HasMoreElements() => HasMoreTokens();

    public string NextToken() => pos < tokens.Count ? tokens[pos++] : throw new InvalidOperationException("NoSuchElementException");

    public int CountTokens() => tokens.Count - pos;
}

public static class JavaBytesExtensions
{
    /// <summary>String.getBytes(UTF_8): unpaired surrogates as '?'.</summary>
    public static byte[] JGetBytesUtf8(this string s) => JavaURI.JavaUtf8(s);
}

/// <summary>Builds the adapter objects that stand in for Java anonymous classes (see Anon_* types).</summary>
public static class Anon
{
    public static T Of<T>(T adapter, Action<T> init)
    {
        init(adapter);
        return adapter;
    }
}

public static class JavaFileExtensions
{
    /// <summary>File.exists() (re-reads the file system, like Java).</summary>
    public static bool JExists(this FileInfo f)
    {
        f.Refresh();
        return f.Exists || Directory.Exists(f.FullName);
    }

    public static bool JExists(this DirectoryInfo d)
    {
        d.Refresh();
        return d.Exists;
    }

    public static bool JExists(this string path) => File.Exists(path) || Directory.Exists(path);

    public static T? Get<T>(this WeakReference<T> r) where T : class => r.TryGetTarget(out var t) ? t : null;

    public static bool JIsEmpty<T>(this IReadOnlyList<T> l) => l.Count == 0;

    /// <summary>File.isDirectory().</summary>
    public static bool IsDirectory(this FileInfo f) => Directory.Exists(f.FullName);

    /// <summary>File.isFile().</summary>
    public static bool IsFile(this FileInfo f) => File.Exists(f.FullName);

    /// <summary>File.canRead(): exists and is not denied to us (best effort).</summary>
    public static bool CanRead(this FileInfo f)
    {
        try
        {
            if (Directory.Exists(f.FullName)) { Directory.EnumerateFileSystemEntries(f.FullName).GetEnumerator().MoveNext(); return true; }
            if (!File.Exists(f.FullName)) return false;
            using (File.Open(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>File.canWrite(): exists and not read-only.</summary>
    public static bool CanWrite(this FileInfo f)
    {
        if (Directory.Exists(f.FullName)) return !new DirectoryInfo(f.FullName).Attributes.HasFlag(FileAttributes.ReadOnly);
        f.Refresh();
        return f.Exists && !f.IsReadOnly;
    }

    /// <summary>File.getName().</summary>
    public static string GetName(this FileInfo f) => f.Name;

    /// <summary>File.listFiles(): null if not a directory.</summary>
    public static FileInfo[]? ListFiles(this FileInfo dir)
    {
        if (!Directory.Exists(dir.FullName)) return null;
        try { return Directory.GetFileSystemEntries(dir.FullName).Select(p => new FileInfo(p)).ToArray(); }
        catch (Exception) { return null; }
    }

    /// <summary>File.listFiles(FileFilter).</summary>
    public static FileInfo[]? ListFiles(this FileInfo dir, IFileFilter filter) => ListFiles(dir)?.Where(filter.Accept).ToArray();

    /// <summary>File.listFiles(FilenameFilter) as (dir, name) => bool.</summary>
    public static FileInfo[]? ListFiles(this FileInfo dir, Func<FileInfo, string, bool> filter) => ListFiles(dir)?.Where(f => filter(dir, f.Name)).ToArray();

    /// <summary>File.getPath() (as given, not canonicalised; FileInfo only keeps the full path).</summary>
    public static string GetPath(this FileInfo f) => f.ToString();

    public static string GetPath(this string path) => path;

    public static string GetAbsolutePath(this FileInfo f) => f.FullName;

    public static FileInfo GetAbsoluteFile(this FileInfo f) => new(f.FullName);

    public static FileInfo? GetParentFile(this FileInfo f)
    {
        string? p = Path.GetDirectoryName(f.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return p == null ? null : new FileInfo(p);
    }

    /// <summary>File.mkdir(): false if it exists or the parent is missing.</summary>
    public static bool Mkdir(this FileInfo f)
    {
        if (Directory.Exists(f.FullName) || File.Exists(f.FullName)) return false;
        string? parent = Path.GetDirectoryName(f.FullName);
        if (parent != null && !Directory.Exists(parent)) return false;
        try { Directory.CreateDirectory(f.FullName); return true; } catch (Exception) { return false; }
    }

    /// <summary>File.mkdirs().</summary>
    public static bool Mkdirs(this FileInfo f)
    {
        if (Directory.Exists(f.FullName) || File.Exists(f.FullName)) return false;
        try { Directory.CreateDirectory(f.FullName); return true; } catch (Exception) { return false; }
    }

    /// <summary>File.renameTo(): false on failure (fails if the target exists on Windows, like Java).</summary>
    public static bool RenameTo(this FileInfo f, FileInfo to)
    {
        try
        {
            if (Directory.Exists(f.FullName)) Directory.Move(f.FullName, to.FullName);
            else File.Move(f.FullName, to.FullName, !OperatingSystem.IsWindows());
            return true;
        }
        catch (Exception) { return false; }
    }

    /// <summary>File.createNewFile(): true if created, false if it already existed.</summary>
    public static bool CreateNewFile(this FileInfo f)
    {
        try { using (new FileStream(f.FullName, FileMode.CreateNew)) { } return true; }
        catch (IOException) when (File.Exists(f.FullName) || Directory.Exists(f.FullName)) { return false; }
    }

    /// <summary>File.getUsableSpace(): free bytes on the volume, 0 if unknown.</summary>
    public static long GetUsableSpace(this FileInfo f)
    {
        try
        {
            string? root = Path.GetPathRoot(f.FullName);
            if (OperatingSystem.IsWindows()) return root == null ? 0 : new DriveInfo(root).AvailableFreeSpace;
            // Longest-prefix mount point on Unix.
            DriveInfo? best = null;
            foreach (var d in DriveInfo.GetDrives())
                if (f.FullName.StartsWith(d.RootDirectory.FullName, StringComparison.Ordinal) && (best == null || d.RootDirectory.FullName.Length > best.RootDirectory.FullName.Length))
                    best = d;
            return best?.AvailableFreeSpace ?? 0;
        }
        catch (Exception) { return 0; }
    }

    public static long GetFreeSpace(this FileInfo f) => GetUsableSpace(f);

    public static long LastModified(this FileInfo f) { f.Refresh(); return f.Exists ? new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds() : 0; }

    /// <summary>File.isHidden(): a dot file on Unix, the Hidden attribute on Windows.</summary>
    public static bool IsHidden(this FileInfo f) =>
        OperatingSystem.IsWindows() ? (File.Exists(f.FullName) || Directory.Exists(f.FullName)) && File.GetAttributes(f.FullName).HasFlag(FileAttributes.Hidden) : f.Name.StartsWith('.');

    /// <summary>File.getParent(): the parent path, or null.</summary>
    public static string? GetParent(this FileInfo f) => Path.GetDirectoryName(f.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

    /// <summary>File.deleteOnExit().</summary>
    public static void DeleteOnExit(this FileInfo f)
    {
        string path = f.FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { if (File.Exists(path)) File.Delete(path); else if (Directory.Exists(path)) Directory.Delete(path); } catch (Exception) { } };
    }
}

/// <summary>Static members of java.io.File.</summary>
public static class JavaFile
{
    public static readonly string separator = Path.DirectorySeparatorChar.ToString();

    public static readonly char separatorChar = Path.DirectorySeparatorChar;

    public static readonly string pathSeparator = Path.PathSeparator.ToString();

    /// <summary>File.delete(): true if the file (or empty directory) was deleted.</summary>
    public static bool Delete(string f)
    {
        try
        {
            if (File.Exists(f)) { File.Delete(f); return !File.Exists(f); }
            if (Directory.Exists(f)) { Directory.Delete(f); return true; }
        }
        catch (Exception) { }
        return false;
    }

    /// <summary>File.length(): 0 if the file does not exist.</summary>
    public static long Length(string f)
    {
        var fi = new FileInfo(f);
        return fi.Exists ? fi.Length : 0;
    }

    /// <summary>File.createNewFile(): atomically create an empty file; false if it already exists.</summary>
    public static bool CreateNewFile(string f)
    {
        try
        {
            using (new FileStream(f, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { }
            return true;
        }
        catch (IOException) when (File.Exists(f) || Directory.Exists(f))
        {
            return false;
        }
    }

    /// <summary>new RandomAccessFile(f, "r" or "rw"). "rw" creates the file; "r" throws FileNotFoundException if missing.</summary>
    public static FileStream OpenRandomAccess(string f, bool readOnly)
    {
        return readOnly
            ? new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess)
            : new FileStream(f, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
    }

    /// <summary>RandomAccessFile.readFully at the current position.</summary>
    public static void ReadFully(Stream s, byte[] buf, int off, int len)
    {
        while (len > 0)
        {
            int r = s.Read(buf, off, len);
            if (r <= 0) throw new Compat.EOFException();
            off += r;
            len -= r;
        }
    }

    public static FileInfo[] ListRoots() => DriveInfo.GetDrives().Select(d => new FileInfo(d.RootDirectory.FullName)).ToArray();

    /// <summary>File.createTempFile(prefix, suffix, dir): creates an empty uniquely-named file.</summary>
    public static FileInfo CreateTempFile(string prefix, string? suffix, FileInfo? dir = null)
    {
        string d = dir?.FullName ?? Path.GetTempPath();
        Directory.CreateDirectory(d);
        while (true)
        {
            string p = Path.Combine(d, prefix + (Random.Shared.NextInt64() & long.MaxValue) + (suffix ?? ".tmp"));
            try { using (new FileStream(p, FileMode.CreateNew)) { } return new FileInfo(p); }
            catch (IOException) when (File.Exists(p)) { }
        }
    }
}

/// <summary>Java enum-style helpers on hand-ported C# enums.</summary>
public static class JavaEnumExtensions
{
    public static int Ordinal(this Enum e) => Convert.ToInt32(e);

    public static string Name(this Enum e) => e.ToString();
}

/// <summary>java.io.FileFilter.</summary>
public interface IFileFilter
{
    bool Accept(FileInfo pathname);
}
