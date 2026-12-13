using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Freenet.Compat;
using Freenet.Config;
using Freenet.L10n;

namespace Freenet.Support;

/// <summary>
/// Static methods for parsing boolean and unsigned long fields in Freenet messages, plus
/// general utility methods for string and numeric data. Converted from freenet.support.Fields.
/// <para>Byte layouts (little-endian longsToBytes etc.) are identical to the Java node.</para>
/// </summary>
public static class Fields
{
    private static volatile bool logMINOR;

    static Fields()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(Fields));
        }));
    }

    /// <summary>All possible chars for representing a number as a String. Used to optimize numberList().</summary>
    private static readonly char[] digits =
    {
        '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', 'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j', 'k',
        'l', 'm', 'n', 'o', 'p', 'q', 'r', 's', 't', 'u', 'v', 'w', 'x', 'y', 'z',
    };

    private static readonly long[] MULTIPLES =
    {
        1000, 1L << 10,
        1000 * 1000, 1L << 20,
        1000L * 1000L * 1000L, 1L << 30,
        1000L * 1000L * 1000L * 1000L, 1L << 40,
        1000L * 1000L * 1000L * 1000L * 1000, 1L << 50,
        1000L * 1000L * 1000L * 1000L * 1000L * 1000L, 1L << 60,
    };

    private static readonly string[] MULTIPLES_2 = { "k", "K", "m", "M", "g", "G", "t", "T", "p", "P", "e", "E" };

    private static readonly Regex TrailingIB = new("(i)*B$", RegexOptions.CultureInvariant);
    private static readonly Regex TrailingIb = new("(i)*b$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Converts a hex string into a long, reading the input as two's complement (so a
    /// 16-character input restores a negative long produced by Long.toHexString()).
    /// </summary>
    /// <exception cref="FormatException">If longer than 16 characters or any character is not hex.</exception>
    public static long HexToLong(string hex)
    {
        int len = hex.Length;
        if (len > 16) throw new FormatException();
        long l = 0;
        for (int i = 0; i < len; i++)
        {
            l <<= 4;
            int c = Java.Digit(hex[i], 16);
            if (c < 0) throw new FormatException();
            l |= (long)c;
        }
        return l;
    }

    /// <summary>Converts a hex string into an int, reading the input as two's complement.</summary>
    public static int HexToInt(string hex)
    {
        int len = hex.Length;
        if (len > 16) throw new FormatException();
        int l = 0;
        for (int i = 0; i < len; i++)
        {
            l <<= 4;
            int c = Java.Digit(hex[i], 16);
            if (c < 0) throw new FormatException();
            l |= c;
        }
        return l;
    }

    /// <summary>Finds the boolean value of the field. Only the word "true" (if def is false) or "false" (if def is true) is recognised, case-insensitively.</summary>
    public static bool StringToBool(string s, bool def)
    {
        if (s == null) return def;
        return def ? !s.Equals("false", StringComparison.OrdinalIgnoreCase) : s.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Strict boolean parse: true/yes/false/no (case-insensitive).</summary>
    /// <exception cref="FormatException">If the string is null or not a recognised boolean.</exception>
    public static bool StringToBool(string s)
    {
        if (s == null) throw new FormatException("Null");
        if (s.Equals("false", StringComparison.OrdinalIgnoreCase) || s.Equals("no", StringComparison.OrdinalIgnoreCase)) return false;
        if (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("yes", StringComparison.OrdinalIgnoreCase)) return true;
        throw new FormatException("Invalid boolean: " + s);
    }

    /// <summary>Converts a boolean to a String of either "true" or "false".</summary>
    public static string BoolToString(bool b) => b ? "true" : "false";

    /// <summary>Splits a comma-separated list, trimming each element. Empty elements are skipped (StringTokenizer semantics).</summary>
    public static string[] CommaList(string ls)
    {
        if (ls == null) return null;
        var tokens = Java.Tokenize(ls, ",");
        var r = new string[tokens.Count];
        for (int i = 0; i < r.Length; i++) r[i] = tokens[i].JavaTrim();
        return r;
    }

    public static string CommaList(string[] ls) => TextList(ls, ',');

    public static string TextList(string[] ls, char ch)
    {
        if (ls.Length == 0) return "";
        var sb = new StringBuilder();
        foreach (string s in ls) sb.Append(s).Append(ch);
        sb.Length--;
        return sb.ToString();
    }

    /// <summary>Parses a comma-separated list of hex longs.</summary>
    public static long[] NumberList(string ls)
    {
        var tokens = Java.Tokenize(ls, ",");
        var r = new long[tokens.Count];
        for (int i = 0; i < r.Length; i++) r[i] = HexToLong(tokens[i]);
        return r;
    }

    /// <summary>Formats longs as a comma-separated list of lower-case unsigned hex.</summary>
    public static string NumberList(long[] ls)
    {
        if (ls.Length == 0) return "";
        var numberBuf = new char[64];
        var listBuf = new StringBuilder(ls.Length * 18);
        foreach (long l0 in ls)
        {
            ulong l = (ulong)l0;
            int charPos = 64;
            do
            {
                numberBuf[--charPos] = digits[(int)(l & 0x0F)];
                l >>= 4;
            } while (l != 0);
            listBuf.Append(numberBuf, charPos, 64 - charPos).Append(',');
        }
        listBuf.Length--;
        return listBuf.ToString();
    }

    /// <summary>
    /// Parses a time and date value: "yyyyMMdd", "yyyyMMdd-HH:mm:ss" (local time), or a
    /// relative offset such as "+5d", "-2week", "+3h".
    /// </summary>
    /// <returns>Java millis since the epoch.</returns>
    public static long DateTime(string date)
    {
        if (date.Length == 0) throw new FormatException("Date time empty");
        if (date[0] == '-' || date[0] == '+')
        {
            var sb = new StringBuilder(10);
            for (int x = 1; x < date.Length; x++)
            {
                char c = date[x];
                if (char.IsDigit(c)) sb.Append(c);
                else break;
            }
            int num = Java.ParseInt(sb.ToString());
            int chop = 1 + sb.Length;
            int signedNum = date[0] == '+' ? num : -num;
            var now = System.DateTime.Now;
            System.DateTime result;
            if (date.Length == chop)
            {
                // Java falls through to the absolute parser here (deltaType set but unused).
            }
            else
            {
                string deltaTypeString = date.Substring(chop).ToLowerInvariant();
                result = deltaTypeString switch
                {
                    "y" or "year" => now.AddYears(signedNum),
                    "month" or "mo" => now.AddMonths(signedNum),
                    "week" or "w" => now.AddDays(7.0 * signedNum),
                    "day" or "d" => now.AddDays(signedNum),
                    "hour" or "h" => now.AddHours(signedNum),
                    "minute" or "min" => now.AddMinutes(signedNum),
                    "second" or "s" or "sec" => now.AddSeconds(signedNum),
                    _ => throw new FormatException("unknown time/date delta type: " + deltaTypeString),
                };
                return new DateTimeOffset(result).ToUnixTimeMilliseconds();
            }
        }

        int dash = date.IndexOf('-');
        if (!(dash == -1 && date.Length == 8) && !(dash == 8 && date.Length == 17))
            throw new FormatException("Date time: " + date + " not correct.");
        int year = Java.ParseInt(date.Substring(0, 4));
        int month = Java.ParseInt(date.Substring(4, 2));
        int day = Java.ParseInt(date.Substring(6, 2));
        int hour = dash == -1 ? 0 : Java.ParseInt(date.Substring(9, 2));
        int minute = dash == -1 ? 0 : Java.ParseInt(date.Substring(12, 2));
        int second = dash == -1 ? 0 : Java.ParseInt(date.Substring(15, 2));
        try
        {
            // GregorianCalendar is lenient: out-of-range fields roll over.
            var dt = new System.DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Local)
                .AddMonths(month - 1).AddDays(day - 1).AddHours(hour).AddMinutes(minute).AddSeconds(second);
            return new DateTimeOffset(dt).ToUnixTimeMilliseconds();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            throw new FormatException("Invalid date " + date + ": " + e);
        }
    }

    /// <summary>Formats seconds since the epoch as "yyyyMMdd-HH:mm:ss" in GMT, or "yyyyMMdd" if midnight.</summary>
    public static string SecToDateTime(long time)
    {
        var dt = DateTimeOffset.FromUnixTimeMilliseconds(time * 1000).UtcDateTime;
        string dateString = dt.ToString("yyyyMMdd-HH:mm:ss", CultureInfo.InvariantCulture);
        if (dateString.EndsWith("-00:00:00", StringComparison.Ordinal)) dateString = dateString.Substring(0, 8);
        return dateString;
    }

    /// <summary>Unsigned lexicographic comparison of byte arrays.</summary>
    public static int CompareBytes(byte[] b1, byte[] b2)
    {
        int len = System.Math.Max(b1.Length, b2.Length);
        for (int i = 0; i < len; ++i)
        {
            if (i == b1.Length) return i == b2.Length ? 0 : -1;
            if (i == b2.Length) return 1;
            if (b1[i] > b2[i]) return 1;
            if (b1[i] < b2[i]) return -1;
        }
        return 0;
    }

    public static int CompareBytes(byte[] a, byte[] b, int aoff, int boff, int len)
    {
        for (int i = 0; i < len; ++i)
        {
            if (i + aoff == a.Length) return i + boff == b.Length ? 0 : -1;
            if (i + boff == b.Length) return 1;
            if (a[i + aoff] > b[i + boff]) return 1;
            if (a[i + aoff] < b[i + boff]) return -1;
        }
        return 0;
    }

    public static bool ByteArrayEqual(byte[] a, byte[] b) => a.Length == b.Length && a.AsSpan().SequenceEqual(b);

    public static bool ByteArrayEqual(byte[] a, byte[] b, int aoff, int boff, int len)
    {
        if (a.Length < aoff + len || b.Length < boff + len) return false;
        return a.AsSpan(aoff, len).SequenceEqual(b.AsSpan(boff, len));
    }

    /// <summary>Compares byte arrays lexicographically (unsigned).</summary>
    public sealed class ByteArrayComparator : IComparer<byte[]>
    {
        public int Compare(byte[] o1, byte[] o2) => CompareBytes(o1, o2);
    }

    /// <summary>A generic hashcode suited for byte arrays that are more or less random.</summary>
    public static int HashCode(byte[] b) => HashCode(b, 0, b.Length);

    /// <summary>A generic hashcode suited for byte arrays that are more or less random.</summary>
    public static int HashCode(byte[] b, int ptr, int length)
    {
        int h = 0;
        for (int i = length - 1; i >= 0; --i)
        {
            int x = b[ptr + i];
            h ^= x << ((i & 3) << 3);
        }
        return h;
    }

    /// <summary>Long version of the hash code: XORs bytes into a long.</summary>
    public static long LongHashCode(byte[] b) => LongHashCode(b, 0, b.Length);

    public static long LongHashCode(byte[] b, int offset, int length)
    {
        long h = 0;
        for (int i = length - 1; i >= 0; --i)
        {
            int x = b[i + offset];
            h ^= ((long)x) << ((i & 7) << 3);
        }
        return h;
    }

    /// <summary>Joins objects (their ToString, Java-style) with commas.</summary>
    public static string CommaList(object[] addr) => CommaList(addr, ',');

    public static string CommaList(object[] addr, char comma)
    {
        if (addr.Length == 0) return "";
        var sb = new StringBuilder();
        foreach (object a in addr) sb.Append(a == null ? "null" : a.ToString()).Append(comma);
        sb.Length--;
        return sb.ToString();
    }

    /// <summary>Convert an array of longs to an array of bytes, using a consistent (little-endian) byte order.</summary>
    public static byte[] LongsToBytes(long[] longs)
    {
        var buf = new byte[longs.Length * 8];
        for (int i = 0; i < longs.Length; i++)
        {
            ulong x = (ulong)longs[i];
            for (int j = 0; j < 8; j++)
            {
                buf[i * 8 + j] = (byte)x;
                x >>= 8;
            }
        }
        return buf;
    }

    /// <summary>Convert an array of bytes to an array of longs (little-endian).</summary>
    public static long[] BytesToLongs(byte[] buf) => BytesToLongs(buf, 0, buf.Length);

    public static long[] BytesToLongs(byte[] buf, int offset, int length)
    {
        if (length % 8 != 0) throw new ArgumentException();
        var longs = new long[length / 8];
        for (int i = 0; i < longs.Length; i++)
        {
            long x = 0;
            for (int j = 7; j >= 0; j--)
            {
                long y = buf[offset + i * 8 + j];
                x = (x << 8) | y;
            }
            longs[i] = x;
        }
        return longs;
    }

    /// <summary>Convert an array of bytes to a single long (little-endian).</summary>
    public static long BytesToLong(byte[] buf) => BytesToLong(buf, 0);

    public static long BytesToLong(byte[] buf, int offset)
    {
        if (buf.Length < 8 + offset) throw new ArgumentException();
        long x = 0;
        for (int j = 7; j >= 0; j--)
        {
            long y = buf[j + offset];
            x = (x << 8) | y;
        }
        return x;
    }

    /// <summary>Convert an array of bytes to a single int (little-endian).</summary>
    public static int BytesToInt(byte[] buf) => BytesToInt(buf, 0);

    public static int BytesToInt(byte[] buf, int offset)
    {
        if (buf.Length < 4) throw new ArgumentException();
        int x = 0;
        for (int j = 3; j >= 0; j--)
        {
            int y = buf[j + offset];
            x = (x << 8) | y;
        }
        return x;
    }

    public static short BytesToShort(byte[] buf, int offset)
    {
        if (buf.Length < 2) throw new ArgumentException();
        short x = 0;
        for (int j = 1; j >= 0; j--)
        {
            short y = buf[j + offset];
            x = unchecked((short)((x << 8) | y));
        }
        return x;
    }

    /// <summary>Convert bytes to ints (little-endian within each int).</summary>
    public static int[] BytesToInts(byte[] buf, int offset, int length)
    {
        if (length % 4 != 0) throw new ArgumentException();
        var ints = new int[length / 4];
        for (int i = 0; i < ints.Length; i++)
        {
            int x = 0;
            for (int j = 3; j >= 0; j--)
            {
                int y = buf[j + offset + i * 4];
                x = (x << 8) | y;
            }
            ints[i] = x;
        }
        return ints;
    }

    public static int[] BytesToInts(byte[] buf) => BytesToInts(buf, 0, buf.Length);

    public static byte[] LongToBytes(long x0)
    {
        var buf = new byte[8];
        ulong x = (ulong)x0;
        for (int j = 0; j < 8; j++)
        {
            buf[j] = (byte)x;
            x >>= 8;
        }
        return buf;
    }

    public static byte[] IntsToBytes(int[] ints) => IntsToBytes(ints, 0, ints.Length);

    public static byte[] IntsToBytes(int[] ints, int offset, int length)
    {
        var buf = new byte[length * 4];
        for (int i = 0; i < length; i++)
        {
            long x = ints[i + offset];
            for (int j = 0; j < 4; j++)
            {
                buf[i * 4 + j] = (byte)x;
                x = (long)((ulong)x >> 8);
            }
        }
        return buf;
    }

    public static byte[] IntToBytes(int x0)
    {
        var buf = new byte[4];
        uint x = (uint)x0;
        for (int j = 0; j < 4; j++)
        {
            buf[j] = (byte)x;
            x >>= 8;
        }
        return buf;
    }

    public static byte[] ShortToBytes(short x0)
    {
        var buf = new byte[2];
        // Java: x >>>= 8 on a short promotes to int, shifts, and narrows back.
        short x = x0;
        for (int j = 0; j < 2; j++)
        {
            buf[j] = (byte)x;
            x = unchecked((short)((uint)(int)x >> 8));
        }
        return buf;
    }

    /// <summary>Parse a long, logging and returning the default on failure.</summary>
    public static long ParseLong(string s, long defaultValue)
    {
        try
        {
            return Java.ParseLong(s);
        }
        catch (FormatException e)
        {
            Logger.Error(typeof(Fields), "Failed to parse value as long: " + s + " : " + e, e);
            return defaultValue;
        }
    }

    /// <summary>Parse an int, logging and returning the default on failure.</summary>
    public static int ParseInt(string s, int defaultValue)
    {
        try
        {
            return Java.ParseInt(s);
        }
        catch (FormatException e)
        {
            Logger.Error(typeof(Fields), "Failed to parse value as int: " + s + " : " + e, e);
            return defaultValue;
        }
    }

    /// <summary>Parse a short, logging and returning the default on failure.</summary>
    public static long ParseShort(string s, short defaultValue)
    {
        try
        {
            return Java.ParseShort(s);
        }
        catch (FormatException e)
        {
            Logger.Error(typeof(Fields), "Failed to parse value as short: " + s + " : " + e, e);
            return defaultValue;
        }
    }

    /// <summary>Parse a human-readable short with an optional k/K multiplier and optional "B"/"iB" suffix.</summary>
    public static short ParseShort(string s)
    {
        s = TrailingIB.Replace(s, "", 1);
        short res = 1;
        int x = s.Length - 1;
        int idx;
        while (x >= 0 && (idx = "kK".IndexOf(s[x])) != -1)
        {
            x--;
            res = unchecked((short)(res * MULTIPLES[idx]));
        }
        res = Java.D2S(res * Java.ParseDouble(s.Substring(0, x + 1)));
        return res;
    }

    /// <summary>Strips a trailing per-second marker ("/s", "/sec", "/second", "ps", or the localized form).</summary>
    public static string TrimPerSecond(string limit)
    {
        limit = limit.JavaTrim();
        if (limit.Length == 0) return "";
        string lower = limit.ToLowerInvariant();
        foreach (string ending in new[]
                 {
                     "/s", "/sec", "/second", "ps",
                     NodeL10n.GetBase().GetString("FirstTimeWizardToadlet.bandwidthPerSecond").ToLowerInvariant(),
                 })
        {
            if (lower.EndsWith(ending, StringComparison.Ordinal)) return limit.Substring(0, limit.Length - ending.Length);
        }
        return limit;
    }

    /// <summary>Parses an int according to the dimension: a size with multipliers, or a duration in milliseconds.</summary>
    /// <exception cref="OverflowException">If a duration does not fit in an int (Java: ArithmeticException).</exception>
    public static int ParseInt(string s, Dimension dimension)
    {
        switch (dimension)
        {
            case Dimension.NOT:
            case Dimension.SIZE:
                return ParseInt(s);
            case Dimension.DURATION:
                long durationInMillis = TimeUtil.ToMillis(s);
                if ((int)durationInMillis == durationInMillis) return (int)durationInMillis;
                throw new OverflowException("integer overflow");
        }
        throw new InvalidOperationException("Unknown dimension " + dimension);
    }

    /// <summary>
    /// Parse a human-readable int with optional k/K/m/M/g/G multipliers (k = 1000, K = 1024 etc.)
    /// and an optional "B"/"iB" (bytes) or "b"/"ib" (bits, divided by 8) suffix.
    /// </summary>
    public static int ParseInt(string s)
    {
        bool isSizeInBits = s.EndsWith('b');
        s = (isSizeInBits ? TrailingIb : TrailingIB).Replace(s, "", 1);
        int res = 1;
        int x = s.Length - 1;
        int idx;
        while (x >= 0 && (idx = "kKmMgG".IndexOf(s[x])) != -1)
        {
            x--;
            res = unchecked((int)(res * MULTIPLES[idx]));
        }
        res = Java.D2I(res * Java.ParseDouble(s.Substring(0, x + 1)));
        return isSizeInBits ? res / 8 : res;
    }

    /// <summary>Parse a human-readable long with multipliers up to e/E (exa).</summary>
    public static long ParseLong(string s)
    {
        s = TrailingIB.Replace(s, "", 1);
        long res = 1;
        int x = s.Length - 1;
        int idx;
        try
        {
            while (x >= 0 && (idx = "kKmMgGtTpPeE".IndexOf(s[x])) != -1)
            {
                x--;
                res = unchecked(res * MULTIPLES[idx]);
            }
            string multiplier = s.Substring(0, x + 1).JavaTrim();
            if (multiplier.Contains('.') || multiplier.Contains('E'))
            {
                double m = Java.ParseDouble(multiplier);
                CheckLongOverflowWhenMultiply(res, Java.D2L(m));
                res = Java.D2L(res * m);
                if (logMINOR) Logger.Minor(typeof(Fields), "Parsed " + multiplier + " of " + s + " as double: " + res);
            }
            else
            {
                long m = Java.ParseLong(multiplier);
                CheckLongOverflowWhenMultiply(res, m);
                res = unchecked(res * m);
                if (logMINOR) Logger.Minor(typeof(Fields), "Parsed " + multiplier + " of " + s + " as long: " + res);
            }
        }
        catch (ArithmeticException e)
        {
            throw new FormatException(e.Message);
        }
        return res;
    }

    private static void CheckLongOverflowWhenMultiply(long a, long b)
    {
        // Math.abs(Long.MIN_VALUE) is negative in Java, so it never trips this check.
        long absB = b == long.MinValue ? long.MinValue : System.Math.Abs(b);
        if (a != 0 && absB > long.MaxValue / a) throw new FormatException("Long overflow");
    }

    /// <summary>Formats a long with the largest exact multiplier ("1k", "5MiB", ...).</summary>
    /// <param name="isSize">If true, binary (KiB/MiB...) multipliers may be used; otherwise only decimal ones.</param>
    public static string LongToString(long val, bool isSize)
    {
        string ret = val.ToString(CultureInfo.InvariantCulture);
        if (val <= 0) return ret;
        for (int i = MULTIPLES.Length - 1; i >= 0; i--)
        {
            if (val > MULTIPLES[i] && val % MULTIPLES[i] == 0 && (isSize || MULTIPLES[i] % 1000 == 0))
            {
                ret = (val / MULTIPLES[i]).ToString(CultureInfo.InvariantCulture) + MULTIPLES_2[i];
                if (MULTIPLES_2[i].ToLowerInvariant() != MULTIPLES_2[i]) ret += "iB";
                break;
            }
        }
        return ret;
    }

    public static string IntToString(int val, Dimension dimension)
    {
        switch (dimension)
        {
            case Dimension.NOT: return IntToString(val, false);
            case Dimension.SIZE: return IntToString(val, true);
            case Dimension.DURATION: return TimeUtil.FormatTime(val, 6, false);
        }
        throw new InvalidOperationException("Unknown dimension " + dimension);
    }

    public static string IntToString(int val, bool isSize)
    {
        string ret = val.ToString(CultureInfo.InvariantCulture);
        if (val <= 0) return ret;
        for (int i = MULTIPLES.Length - 1; i >= 0; i--)
        {
            if (val > MULTIPLES[i] && val % MULTIPLES[i] == 0 && (isSize || MULTIPLES[i] % 1000 == 0))
            {
                ret = (val / MULTIPLES[i]).ToString(CultureInfo.InvariantCulture) + MULTIPLES_2[i];
                if (MULTIPLES_2[i].ToLowerInvariant() != MULTIPLES_2[i]) ret += "iB";
                break;
            }
        }
        return ret;
    }

    public static string ShortToString(short val, bool isSize)
    {
        string ret = val.ToString(CultureInfo.InvariantCulture);
        if (val <= 0) return ret;
        for (int i = MULTIPLES.Length - 1; i >= 0; i--)
        {
            if (val > MULTIPLES[i] && val % MULTIPLES[i] == 0 && (isSize || MULTIPLES[i] % 1000 == 0))
            {
                ret = (val / MULTIPLES[i]).ToString(CultureInfo.InvariantCulture) + MULTIPLES_2[i];
                if (MULTIPLES_2[i].ToLowerInvariant() != MULTIPLES_2[i]) ret += "iB";
                break;
            }
        }
        return ret;
    }

    public static double[] BytesToDoubles(byte[] data, int offset, int length)
    {
        long[] longs = BytesToLongs(data, offset, length);
        var doubles = new double[longs.Length];
        for (int i = 0; i < longs.Length; i++) doubles[i] = BitConverter.Int64BitsToDouble(longs[i]);
        return doubles;
    }

    public static byte[] DoublesToBytes(double[] doubles)
    {
        var longs = new long[doubles.Length];
        for (int i = 0; i < longs.Length; i++)
            longs[i] = double.IsNaN(doubles[i]) ? 0x7ff8000000000000L : BitConverter.DoubleToInt64Bits(doubles[i]);
        return LongsToBytes(longs);
    }

    public static double[] BytesToDoubles(byte[] data) => BytesToDoubles(data, 0, data.Length);

    /// <summary>Trims leading/trailing whitespace from each line and drops empty lines.</summary>
    public static string TrimLines(string str)
    {
        var r = new StringBuilder(str.Length);
        foreach (string line0 in str.JavaSplit('\n'))
        {
            string line = line0.JavaTrim();
            if (line.Length == 0) continue;
            r.Append(line).Append('\n');
        }
        return r.ToString();
    }

    /// <summary>Compares two version strings, numeric runs compared numerically.</summary>
    public static int CompareVersion(string x, string y)
    {
        int i = 0;
        int j = 0;
        bool wantDigits = false;
        while (true)
        {
            string xDigits = null, yDigits = null;
            int d = GetDigits(x, i, wantDigits);
            if (d > 0)
            {
                xDigits = x.Substring(i, d);
                i += d;
            }
            d = GetDigits(y, j, wantDigits);
            if (d > 0)
            {
                yDigits = y.Substring(j, d);
                j += d;
            }
            if (xDigits != null && yDigits == null) return 1; // numbers > not numbers.
            if (yDigits != null && xDigits == null) return -1; // numbers > not numbers.
            if (xDigits != null && yDigits != null)
            {
                if (xDigits != yDigits)
                {
                    if (wantDigits)
                    {
                        try
                        {
                            long a = Java.ParseInt(xDigits);
                            long b = Java.ParseInt(yDigits);
                            if (a > b) return 1;
                            if (a < b) return -1;
                            if (xDigits.Length > yDigits.Length) return -1; // Extra 0's at beginning.
                            if (yDigits.Length > xDigits.Length) return 1; // Extra 0's at beginning.
                        }
                        catch (FormatException)
                        {
                            return string.CompareOrdinal(xDigits, yDigits);
                        }
                    }
                    else
                    {
                        return string.CompareOrdinal(xDigits, yDigits);
                    }
                }
            }
            if (i >= x.Length && j >= y.Length) return 0;
            wantDigits = !wantDigits;
        }
    }

    internal static int GetDigits(string x, int i, bool wantDigits)
    {
        int origI = i;
        for (; i < x.Length; i++)
        {
            if (char.IsDigit(x[i]) != wantDigits) break;
        }
        return i - origI;
    }

    /// <summary>Compare two objects by identity hash code (System.identityHashCode).</summary>
    public static int CompareObjectID(object o1, object o2)
    {
        int id1 = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o1);
        int id2 = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o2);
        if (id1 > id2) return 1;
        if (id2 > id1) return -1;
        return 0;
    }

    public static int Compare(int x, int y) => x > y ? 1 : y > x ? -1 : 0;

    public static int Compare(long x, long y) => x > y ? 1 : y > x ? -1 : 0;

    /// <summary>Compare doubles; NaN sorts below everything.</summary>
    public static int Compare(double x, double y)
    {
        if (double.IsNaN(x)) return double.IsNaN(y) ? 0 : -1;
        if (double.IsNaN(y)) return 1;
        if (x > y) return 1;
        if (x < y) return -1;
        return 0;
    }

    /// <summary>Compare floats; NaN sorts below everything.</summary>
    public static int Compare(float x, float y)
    {
        if (float.IsNaN(x)) return float.IsNaN(y) ? 0 : -1;
        if (float.IsNaN(y)) return 1;
        if (x > y) return 1;
        if (x < y) return -1;
        return 0;
    }

    /// <summary>Compare dates; null is treated as the epoch.</summary>
    public static int Compare(System.DateTime? a, System.DateTime? b)
    {
        var ea = a ?? System.DateTime.UnixEpoch;
        var eb = b ?? System.DateTime.UnixEpoch;
        return ea.ToUniversalTime().CompareTo(eb.ToUniversalTime());
    }

    /// <summary>Compare Java dates; null is treated as the epoch.</summary>
    public static int Compare(Freenet.Compat.JavaDate? a, Freenet.Compat.JavaDate? b) =>
        (a?.GetTime() ?? 0).CompareTo(b?.GetTime() ?? 0);

    /// <summary>Copy the remaining bytes of a buffer into a new array (advancing its position).</summary>
    public static byte[] CopyToArray(ByteBuffer buf)
    {
        var ret = new byte[buf.Remaining()];
        buf.Get(ret);
        return ret;
    }
}
