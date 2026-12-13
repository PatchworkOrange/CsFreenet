using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Freenet.Compat;

namespace Freenet.Support;

/// <summary>Time formatting utility. Formats milliseconds into a week/day/hour/minute/second string. Converted from freenet.support.TimeUtil.</summary>
public static class TimeUtil
{
    public static readonly TimeZoneInfo TZ_UTC = TimeZoneInfo.Utc;

    // Java's \d is ASCII-only; [0-9] keeps that. \z anchors like Matcher.matches().
    private static readonly Regex TIME_INTERVAL_PATTERN = new(
        @"^-?(?:([0-9]+)w)?(?:([0-9]+)d)?(?:([0-9]+)h)?(?:([0-9]+)m)?(?:([0-9]+)([.][0-9]+)?s)?\z",
        RegexOptions.CultureInvariant);

    private const long MillisPerSecond = 1000L;
    private const long MillisPerMinute = 60 * MillisPerSecond;
    private const long MillisPerHour = 60 * MillisPerMinute;
    private const long MillisPerDay = 24 * MillisPerHour;

    /// <summary>
    /// The Java version of this method returns "nothing" for 0 milliseconds; formatted as e.g. "1w2d3h4m5s".
    /// </summary>
    /// <param name="timeInterval">interval in milliseconds</param>
    /// <param name="maxTerms">the maximum number of terms (w, d, h, m, s) to use (at most 6)</param>
    /// <param name="withSecondFractions">if true, seconds include 3 decimal places</param>
    public static string FormatTime(long timeInterval, int maxTerms, bool withSecondFractions)
    {
        if (maxTerms > 6) throw new ArgumentException();
        var sb = new StringBuilder(64);
        long l = timeInterval;
        int termCount = 0;
        if (l < 0)
        {
            sb.Append('-');
            l = unchecked(l * -1);
        }
        if (!withSecondFractions && l < 1000) return "0s";
        if (termCount >= maxTerms) return sb.ToString();

        long weeks = (l / MillisPerDay) / 7;
        if (weeks > 0)
        {
            sb.Append(weeks.ToString(CultureInfo.InvariantCulture)).Append('w');
            termCount++;
            l -= MillisPerDay * 7 * weeks;
        }
        if (termCount >= maxTerms) return sb.ToString();

        long days = l / MillisPerDay;
        if (days > 0)
        {
            sb.Append(days.ToString(CultureInfo.InvariantCulture)).Append('d');
            termCount++;
            l -= MillisPerDay * days;
        }
        if (termCount >= maxTerms) return sb.ToString();

        long hours = l / MillisPerHour;
        if (hours > 0)
        {
            sb.Append(hours.ToString(CultureInfo.InvariantCulture)).Append('h');
            termCount++;
            l -= MillisPerHour * hours;
        }
        if (termCount >= maxTerms) return sb.ToString();

        long minutes = l / MillisPerMinute;
        if (minutes > 0)
        {
            sb.Append(minutes.ToString(CultureInfo.InvariantCulture)).Append('m');
            termCount++;
            l -= MillisPerMinute * minutes;
        }
        if (termCount >= maxTerms) return sb.ToString();

        if (withSecondFractions && (maxTerms - termCount) >= 2)
        {
            if (l > 0)
            {
                double fractionalSeconds = l / 1000.0;
                sb.Append(fractionalSeconds.ToString("F3", CultureInfo.InvariantCulture)).Append('s');
            }
        }
        else
        {
            long seconds = l / MillisPerSecond;
            if (seconds > 0) sb.Append(seconds.ToString(CultureInfo.InvariantCulture)).Append('s');
        }
        return sb.ToString();
    }

    public static string FormatTime(long timeInterval) => FormatTime(timeInterval, 2, false);

    public static string FormatTime(long timeInterval, int maxTerms) => FormatTime(timeInterval, maxTerms, false);

    /// <summary>Parses a time interval in the format produced by <see cref="FormatTime(long,int,bool)"/>.</summary>
    /// <returns>Milliseconds.</returns>
    /// <exception cref="FormatException">If the string is not in the expected format.</exception>
    public static long ToMillis(string timeInterval)
    {
        var matcher = TIME_INTERVAL_PATTERN.Match(timeInterval);
        if (!matcher.Success) throw new FormatException("Unknown format: " + timeInterval);
        long millis = 0;
        Group g;
        if ((g = matcher.Groups[1]).Success) millis += MillisPerDay * 7 * Java.ParseLong(g.Value); // weeks
        if ((g = matcher.Groups[2]).Success) millis += MillisPerDay * Java.ParseLong(g.Value); // days
        if ((g = matcher.Groups[3]).Success) millis += MillisPerHour * Java.ParseLong(g.Value); // hours
        if ((g = matcher.Groups[4]).Success) millis += MillisPerMinute * Java.ParseLong(g.Value); // minutes
        if ((g = matcher.Groups[5]).Success) millis += MillisPerSecond * Java.ParseLong(g.Value); // seconds
        if ((g = matcher.Groups[6]).Success) millis += Java.D2L(Java.ParseDouble(g.Value) * 1000); // fractional seconds
        return timeInterval.StartsWith('-') ? -millis : millis;
    }

    /// <summary>Helper to format time in HTTP conform format (RFC 1123), e.g. "Tue, 3 Jun 2008 11:05:30 GMT".</summary>
    public static string MakeHTTPDate(long time)
    {
        var dt = DateTimeOffset.FromUnixTimeMilliseconds(time).UtcDateTime;
        // Java's RFC_1123_DATE_TIME does not zero-pad the day of month.
        return dt.ToString("ddd, d MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture);
    }

    /// <returns>A copy of the date with the time of day set to midnight UTC.</returns>
    public static DateTime SetTimeToZero(DateTime date)
    {
        var utc = date.ToUniversalTime();
        return new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>Java-millis overload of <see cref="SetTimeToZero(DateTime)"/>.</summary>
    public static long SetTimeToZero(long javaMillis) => javaMillis - (((javaMillis % MillisPerDay) + MillisPerDay) % MillisPerDay);
}
