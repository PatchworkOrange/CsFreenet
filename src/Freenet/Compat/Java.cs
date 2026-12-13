using System.Globalization;
using System.Numerics;
using System.Text;

namespace Freenet.Compat;

/// <summary>
/// Helpers that reproduce exact java.lang / java.util semantics where Freenet's
/// on-wire, on-disk or user-visible behaviour depends on them. Everything here exists
/// so that the C# node stays byte-for-byte compatible with the Java node.
/// </summary>
public static class Java
{
    /// <summary>UTF-8 without BOM, replacing malformed input like Java's String(byte[], UTF_8).</summary>
    public static readonly Encoding Utf8 = new UTF8Encoding(false, false);

    /// <summary>ISO-8859-1 (Latin-1), as used by Java's "ISO-8859-1" charset.</summary>
    public static readonly Encoding Latin1 = Encoding.Latin1;

    /// <summary>US-ASCII.</summary>
    public static readonly Encoding Ascii = Encoding.ASCII;

    /// <summary>java.lang.Character.digit(char, int).</summary>
    public static int Digit(char c, int radix)
    {
        if (radix < 2 || radix > 36) return -1;
        int value = -1;
        if (c >= '0' && c <= '9') value = c - '0';
        else if (c >= 'a' && c <= 'z') value = c - 'a' + 10;
        else if (c >= 'A' && c <= 'Z') value = c - 'A' + 10;
        else if (c >= 'Ａ' && c <= 'Ｚ') value = c - 'Ａ' + 10; // fullwidth A-Z
        else if (c >= 'ａ' && c <= 'ｚ') value = c - 'ａ' + 10; // fullwidth a-z
        else if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.DecimalDigitNumber)
            value = CharUnicodeInfo.GetDecimalDigitValue(c);
        return value < radix ? value : -1;
    }

    /// <summary>java.lang.Character.forDigit(int, int) (lower case).</summary>
    public static char ForDigit(int digit, int radix)
    {
        if (digit >= radix || digit < 0) return '\0';
        if (radix < 2 || radix > 36) return '\0';
        return digit < 10 ? (char)('0' + digit) : (char)('a' - 10 + digit);
    }

    /// <summary>java.lang.Character.isDefined(char).</summary>
    public static bool IsDefined(char c) => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.OtherNotAssigned;

    /// <summary>java.lang.Character.isISOControl(char).</summary>
    public static bool IsISOControl(char c) => c <= '\u001F' || (c >= '\u007F' && c <= '\u009F');

    /// <summary>java.lang.Character.isSpaceChar(char).</summary>
    public static bool IsSpaceChar(char c)
    {
        var cat = CharUnicodeInfo.GetUnicodeCategory(c);
        return cat == UnicodeCategory.SpaceSeparator || cat == UnicodeCategory.LineSeparator ||
               cat == UnicodeCategory.ParagraphSeparator;
    }

    /// <summary>java.lang.Character.isWhitespace(char).</summary>
    public static bool IsWhitespace(char c)
    {
        if (c == ' ' || c == ' ' || c == ' ') return false;
        if (c >= '\u001C' && c <= '\u001F') return true;
        return c == '\t' || c == '\n' || c == '\u000B' || c == '\f' || c == '\r' || IsSpaceChar(c);
    }

    /// <summary>
    /// String.valueOf(c).getBytes(UTF_8): a lone surrogate encodes as '?' in Java,
    /// not as U+FFFD as .NET would.
    /// </summary>
    public static byte[] CharToUtf8(char c)
    {
        if (char.IsSurrogate(c)) return [(byte)'?'];
        return Utf8.GetBytes(new[] { c });
    }

    /// <summary>String.getBytes(UTF_8) with Java's handling of unpaired surrogates ('?').</summary>
    public static byte[] GetUtf8Bytes(string s)
    {
        if (s == null) throw new NullReferenceException();
        bool hasLone = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
                hasLone = true; break;
            }
            if (char.IsLowSurrogate(c)) { hasLone = true; break; }
        }
        if (!hasLone) return Utf8.GetBytes(s);
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                sb.Append(c).Append(s[++i]);
            }
            else if (char.IsSurrogate(c)) sb.Append('?');
            else sb.Append(c);
        }
        return Utf8.GetBytes(sb.ToString());
    }

    /// <summary>java.lang.String.hashCode().</summary>
    public static int StringHashCode(string s)
    {
        int h = 0;
        foreach (char c in s) h = unchecked(31 * h + c);
        return h;
    }

    /// <summary>java.util.Arrays.hashCode(byte[]) (Java bytes are signed).</summary>
    /// <summary>Java's (int) cast of a double: NaN gives 0, out-of-range values saturate.</summary>
    public static int DoubleToIntCast(double d) => double.IsNaN(d) ? 0 : d >= int.MaxValue ? int.MaxValue : d <= int.MinValue ? int.MinValue : (int)d;

    /// <summary>Java's (long) cast of a double: NaN gives 0, out-of-range values saturate.</summary>
    public static long DoubleToLongCast(double d) => double.IsNaN(d) ? 0 : d >= long.MaxValue ? long.MaxValue : d <= long.MinValue ? long.MinValue : (long)d;

    /// <summary>Arrays.copyOf: truncates or pads with default values.</summary>
    public static T[] ArraysCopyOf<T>(T[] a, int newLength)
    {
        var r = new T[newLength];
        System.Array.Copy(a, r, System.Math.Min(a.Length, newLength));
        return r;
    }

    /// <summary>Arrays.equals: element-wise equality, null-safe.</summary>
    public static bool ArraysEquals<T>(T[]? a, T[]? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        return a.AsSpan().SequenceEqual(b, EqualityComparer<T>.Default);
    }

    public static int ArraysHashCode(byte[] a)
    {
        if (a == null) return 0;
        int result = 1;
        foreach (byte b in a) result = unchecked(31 * result + (sbyte)b);
        return result;
    }

    /// <summary>java.util.Arrays.hashCode(int[]).</summary>
    public static int ArraysHashCode(int[] a)
    {
        if (a == null) return 0;
        int result = 1;
        foreach (int b in a) result = unchecked(31 * result + b);
        return result;
    }

    /// <summary>java.lang.Long.hashCode(long).</summary>
    public static int LongHashCode(long l) => (int)(l ^ (long)((ulong)l >> 32));

    /// <summary>java.lang.Boolean.hashCode(boolean).</summary>
    public static int BooleanHashCode(bool b) => b ? 1231 : 1237;

    /// <summary>java.lang.Double.hashCode(double).</summary>
    public static int DoubleHashCode(double d)
    {
        long bits = double.IsNaN(d) ? 0x7ff8000000000000L : BitConverter.DoubleToInt64Bits(d);
        return LongHashCode(bits);
    }

    /// <summary>java.math.BigInteger.toByteArray(): minimal big-endian two's complement.</summary>
    public static byte[] ToJavaByteArray(this BigInteger i) => i.ToByteArray(isUnsigned: false, isBigEndian: true);

    /// <summary>new java.math.BigInteger(1, magnitude).</summary>
    public static BigInteger PositiveBigInteger(ReadOnlySpan<byte> magnitude) =>
        new BigInteger(magnitude, isUnsigned: true, isBigEndian: true);

    /// <summary>new java.math.BigInteger(byte[]): big-endian two's complement.</summary>
    public static BigInteger SignedBigInteger(ReadOnlySpan<byte> twosComplement) =>
        new BigInteger(twosComplement, isUnsigned: false, isBigEndian: true);

    /// <summary>new java.math.BigInteger(numBits, rnd): numBits random bits, using rnd.nextBytes exactly as the JDK does.</summary>
    public static BigInteger RandomBigInteger(int numBits, JavaRandom rnd)
    {
        if (numBits < 0) throw new ArgumentException("numBits must be non-negative");
        int numBytes = (int)(((long)numBits + 7) / 8);
        var randomBits = new byte[numBytes];
        if (numBytes > 0)
        {
            rnd.NextBytes(randomBits);
            int excessBits = 8 * numBytes - numBits;
            randomBits[0] &= (byte)((1 << (8 - excessBits)) - 1);
        }
        return PositiveBigInteger(randomBits);
    }

    /// <summary>java.math.BigInteger.bitLength().</summary>
    public static int BitLength(this BigInteger i)
    {
        if (i.Sign < 0) return (int)(-(i + 1)).GetBitLength();
        return (int)i.GetBitLength();
    }

    /// <summary>java.math.BigInteger(String, 16).</summary>
    public static BigInteger ParseHexBigInteger(string hex)
    {
        bool neg = false;
        if (hex.StartsWith('-')) { neg = true; hex = hex.Substring(1); }
        else if (hex.StartsWith('+')) hex = hex.Substring(1);
        if (hex.Length == 0) throw new FormatException("Zero length BigInteger");
        foreach (char c in hex) if (Digit(c, 16) < 0) throw new FormatException("Invalid hex digit: " + c);
        var v = BigInteger.Parse("0" + hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return neg ? -v : v;
    }

    /// <summary>java.math.BigInteger.toString(16).</summary>
    public static string ToHexString(this BigInteger i)
    {
        if (i.IsZero) return "0";
        if (i.Sign < 0) return "-" + ToHexString(-i);
        string s = i.ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        return s.Length == 0 ? "0" : s;
    }

    /// <summary>System.currentTimeMillis().</summary>
    public static long CurrentTimeMillis() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>System.nanoTime(): monotonic nanoseconds.</summary>
    public static long NanoTime() =>
        (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1_000_000_000.0 / System.Diagnostics.Stopwatch.Frequency));

    /// <summary>Integer.toHexString(int) (unsigned, lower case, no padding).</summary>
    public static string IntToHexString(int i) => ((uint)i).ToString("x", CultureInfo.InvariantCulture);

    /// <summary>Long.toHexString(long) (unsigned, lower case, no padding).</summary>
    public static string LongToHexString(long l) => ((ulong)l).ToString("x", CultureInfo.InvariantCulture);

    /// <summary>
    /// Double.toString(double) / String.valueOf(double): Java renders e.g. 1.0 as "1.0",
    /// and uses scientific notation outside [1e-3, 1e7).
    /// </summary>
    public static string DoubleToString(double d)
    {
        if (double.IsNaN(d)) return "NaN";
        if (double.IsPositiveInfinity(d)) return "Infinity";
        if (double.IsNegativeInfinity(d)) return "-Infinity";
        if (d == 0) return (1 / d) < 0 ? "-0.0" : "0.0";
        double abs = Math.Abs(d);
        if (abs >= 1e-3 && abs < 1e7)
        {
            string s = d.ToString("R", CultureInfo.InvariantCulture);
            if (s.Contains('E')) s = d.ToString("0.0################", CultureInfo.InvariantCulture);
            if (!s.Contains('.')) s += ".0";
            return s;
        }
        // Scientific: mantissa with at least one decimal digit, "E" exponent with no '+'.
        string r = d.ToString("R", CultureInfo.InvariantCulture); // e.g. 1E+20 or 1.5E-05
        int e = r.IndexOf('E');
        string mant, exp;
        if (e < 0)
        {
            int exponent = (int)Math.Floor(Math.Log10(abs));
            double m = d / Math.Pow(10, exponent);
            mant = m.ToString("R", CultureInfo.InvariantCulture);
            exp = exponent.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            mant = r.Substring(0, e);
            exp = int.Parse(r.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
                .ToString(CultureInfo.InvariantCulture);
        }
        if (!mant.Contains('.')) mant += ".0";
        return mant + "E" + exp;
    }

    /// <summary>Float.toString(float).</summary>
    public static string FloatToString(float f)
    {
        if (float.IsNaN(f)) return "NaN";
        if (float.IsPositiveInfinity(f)) return "Infinity";
        if (float.IsNegativeInfinity(f)) return "-Infinity";
        if (f == 0) return (1 / f) < 0 ? "-0.0" : "0.0";
        float abs = Math.Abs(f);
        string r = f.ToString("R", CultureInfo.InvariantCulture);
        if (abs >= 1e-3f && abs < 1e7f)
        {
            if (r.Contains('E')) r = ((double)decimal.Parse(r, NumberStyles.Float, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);
            if (!r.Contains('.')) r += ".0";
            return r;
        }
        int e = r.IndexOf('E');
        if (e < 0) return DoubleToString(double.Parse(r, CultureInfo.InvariantCulture));
        string mant = r.Substring(0, e);
        string exp = int.Parse(r.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
        if (!mant.Contains('.')) mant += ".0";
        return mant + "E" + exp;
    }

    /// <summary>
    /// Long.parseLong(String): optional sign, ASCII/Unicode decimal digits only,
    /// no whitespace, no thousands separators.
    /// </summary>
    public static long ParseLong(string s, int radix = 10)
    {
        if (s == null) throw new FormatException("null");
        int len = s.Length;
        if (len == 0) throw new FormatException("For input string: \"\"");
        int i = 0;
        bool neg = false;
        long limit = -long.MaxValue;
        char first = s[0];
        if (first < '0')
        {
            if (first == '-') { neg = true; limit = long.MinValue; }
            else if (first != '+') throw new FormatException("For input string: \"" + s + "\"");
            if (len == 1) throw new FormatException("For input string: \"" + s + "\"");
            i++;
        }
        long multmin = limit / radix;
        long result = 0;
        while (i < len)
        {
            int digit = Digit(s[i++], radix);
            if (digit < 0 || result < multmin) throw new FormatException("For input string: \"" + s + "\"");
            result *= radix;
            if (result < limit + digit) throw new FormatException("For input string: \"" + s + "\"");
            result -= digit;
        }
        return neg ? result : -result;
    }

    /// <summary>Integer.parseInt(String).</summary>
    public static int ParseInt(string s, int radix = 10)
    {
        long l = ParseLong(s, radix);
        if (l < int.MinValue || l > int.MaxValue) throw new FormatException("For input string: \"" + s + "\"");
        return (int)l;
    }

    /// <summary>Short.parseShort(String).</summary>
    public static short ParseShort(string s, int radix = 10)
    {
        long l = ParseLong(s, radix);
        if (l < short.MinValue || l > short.MaxValue) throw new FormatException("Value out of range. Value:\"" + s + "\"");
        return (short)l;
    }

    /// <summary>
    /// Double.parseDouble(String): trims ASCII whitespace/control chars, accepts
    /// "Infinity", "NaN", hex floats are not supported (unused by Freenet), and a trailing d/D/f/F.
    /// </summary>
    public static double ParseDouble(string s)
    {
        if (s == null) throw new NullReferenceException();
        string t = s.Trim(TrimChars);
        if (t.Length == 0) throw new FormatException("empty String");
        string core = t;
        char last = core[^1];
        if (last is 'd' or 'D' or 'f' or 'F') core = core.Substring(0, core.Length - 1);
        switch (core)
        {
            case "NaN": case "+NaN": case "-NaN": return double.NaN;
            case "Infinity": case "+Infinity": return double.PositiveInfinity;
            case "-Infinity": return double.NegativeInfinity;
        }
        foreach (char c in core)
        {
            if (!((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-'))
                throw new FormatException("For input string: \"" + s + "\"");
        }
        if (!double.TryParse(core, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            throw new FormatException("For input string: \"" + s + "\"");
        return d;
    }

    /// <summary>Float.parseFloat(String).</summary>
    public static float ParseFloat(string s) => (float)ParseDouble(s);

    /// <summary>Boolean.parseBoolean semantics are lenient; Freenet's Fields has its own strict parser.</summary>
    public static bool ParseBooleanLenient(string s) => s != null && s.Equals("true", StringComparison.OrdinalIgnoreCase);

    private static readonly char[] TrimChars = Enumerable.Range(0, 0x21).Select(i => (char)i).ToArray();

    /// <summary>String.trim(): removes all chars &lt;= U+0020 from both ends.</summary>
    public static string JavaTrim(this string s) => s.Trim(TrimChars);

    /// <summary>String.split(regex) semantics for a literal single-character separator: trailing empty strings removed.</summary>
    public static string[] JavaSplit(this string s, char sep)
    {
        if (s.Length == 0) return [""];
        var parts = s.Split(sep);
        int n = parts.Length;
        while (n > 0 && parts[n - 1].Length == 0) n--;
        if (n == parts.Length) return parts;
        return parts[..n];
    }

    /// <summary>String.split(regex) semantics for an arbitrary regex: trailing empty strings removed.</summary>
    public static string[] JavaSplit(this string s, string regex)
    {
        if (s.Length == 0) return [""];
        var parts = System.Text.RegularExpressions.Regex.Split(s, regex);
        var list = new List<string>(parts);
        // Java drops a leading empty string if the match at position 0 was zero-width.
        while (list.Count > 0 && list[^1].Length == 0) list.RemoveAt(list.Count - 1);
        return list.ToArray();
    }

    /// <summary>Java's StringTokenizer, returning the tokens as a list.</summary>
    public static List<string> Tokenize(string s, string delims, bool returnDelims = false)
    {
        var result = new List<string>();
        int i = 0, n = s.Length;
        while (i < n)
        {
            if (delims.IndexOf(s[i]) >= 0)
            {
                if (returnDelims) result.Add(s[i].ToString());
                i++;
                continue;
            }
            int start = i;
            while (i < n && delims.IndexOf(s[i]) < 0) i++;
            result.Add(s.Substring(start, i - start));
        }
        return result;
    }

    /// <summary>Thread.sleep that, like Java, may be interrupted.</summary>
    public static void Sleep(long millis) => Thread.Sleep(TimeSpan.FromMilliseconds(Math.Max(0, millis)));

    /// <summary>Long.toString(long, radix): signed, lower case (e.g. -1 in base 16 is "-1").</summary>
    public static string LongToString(long value, int radix)
    {
        if (radix < 2 || radix > 36) radix = 10;
        if (value == 0) return "0";
        bool neg = value < 0;
        var buf = new char[65];
        int pos = 64;
        // Work with negative numbers to cover long.MinValue.
        long v = neg ? value : -value;
        while (v <= -radix)
        {
            buf[pos--] = ForDigit((int)(-(v % radix)), radix);
            v /= radix;
        }
        buf[pos] = ForDigit((int)(-v), radix);
        if (neg) buf[--pos] = '-';
        return new string(buf, pos, 65 - pos);
    }

    /// <summary>Java's double-to-int narrowing (d2i): NaN → 0, saturates at int range.</summary>
    public static int D2I(double d)
    {
        if (double.IsNaN(d)) return 0;
        if (d >= int.MaxValue) return int.MaxValue;
        if (d <= int.MinValue) return int.MinValue;
        return (int)d;
    }

    /// <summary>Java's double-to-long narrowing (d2l): NaN → 0, saturates at long range.</summary>
    public static long D2L(double d)
    {
        if (double.IsNaN(d)) return 0;
        if (d >= long.MaxValue) return long.MaxValue;
        if (d <= long.MinValue) return long.MinValue;
        return (long)d;
    }

    /// <summary>Java's (short) cast of a double: d2i then i2s.</summary>
    public static short D2S(double d) => unchecked((short)D2I(d));

    /// <summary>Unsigned right shift for int (Java &gt;&gt;&gt;).</summary>
    public static int Urs(int value, int shift) => (int)((uint)value >> shift);

    /// <summary>Unsigned right shift for long (Java &gt;&gt;&gt;).</summary>
    public static long Urs(long value, int shift) => (long)((ulong)value >> shift);
}
