using System.Globalization;
using System.Text;

namespace Freenet.Compat;

/// <summary>
/// java.text.SimpleDateFormat compatible formatter/parser. Freenet stores and transmits several
/// dates using SimpleDateFormat patterns, so patterns are interpreted with Java's letters,
/// not .NET's.
/// </summary>
public sealed class JavaDateFormat
{
    private readonly string netFormat;
    private readonly CultureInfo culture;

    /// <summary>Time zone used for formatting/parsing. Java's default is the local zone.</summary>
    public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Local;

    public string Pattern { get; }

    /// <summary>DateFormat.getDateTimeInstance() in the US/ROOT locale.</summary>
    public static JavaDateFormat DefaultDateTimeInstance() => new("MMM d, yyyy h:mm:ss a");

    /// <summary>DateFormat.getDateTimeInstance(SHORT, SHORT, Locale.ENGLISH).</summary>
    public static JavaDateFormat ShortDateTimeInstance() => new("M/d/yy h:mm a");

    /// <summary>DateFormat.getInstance(): SHORT date and time.</summary>
    public static JavaDateFormat GetInstance() => ShortDateTimeInstance();

    public JavaDateFormat(string pattern) : this(pattern, CultureInfo.InvariantCulture) { }

    public JavaDateFormat(string pattern, CultureInfo culture)
    {
        Pattern = pattern;
        this.culture = culture;
        netFormat = Convert(pattern);
    }

    public string Format(JavaDate d) => Format(d.GetTime());

    public string Format(long javaMillis) => Format(DateTimeOffset.FromUnixTimeMilliseconds(javaMillis));

    public string Format(DateTimeOffset instant)
    {
        var local = TimeZoneInfo.ConvertTime(instant, TimeZone);
        return local.ToString(netFormat, culture);
    }

    public string Format(DateTime dt)
    {
        var dto = dt.Kind == DateTimeKind.Unspecified ? new DateTimeOffset(dt, TimeZone.GetUtcOffset(dt)) : new DateTimeOffset(dt);
        return Format(dto);
    }

    /// <summary>Parses in the configured time zone; returns Java millis since epoch.</summary>
    public long ParseMillis(string text)
    {
        if (!DateTime.TryParseExact(text, netFormat, culture, DateTimeStyles.AllowWhiteSpaces, out var dt))
            throw new FormatException("Unparseable date: \"" + text + "\"");
        var offset = TimeZone.GetUtcOffset(dt);
        return new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Unspecified), offset).ToUnixTimeMilliseconds();
    }

    /// <summary>Converts a SimpleDateFormat pattern to a .NET custom date format string.</summary>
    public static string Convert(string pattern)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            if (c == '\'')
            {
                // Quoted literal; '' is a single quote.
                int j = i + 1;
                if (j < pattern.Length && pattern[j] == '\'') { sb.Append("\\'"); i += 2; continue; }
                var lit = new StringBuilder();
                while (j < pattern.Length)
                {
                    if (pattern[j] == '\'')
                    {
                        if (j + 1 < pattern.Length && pattern[j + 1] == '\'') { lit.Append('\''); j += 2; continue; }
                        break;
                    }
                    lit.Append(pattern[j++]);
                }
                AppendLiteral(sb, lit.ToString());
                i = j + 1;
                continue;
            }
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
            {
                AppendLiteral(sb, c.ToString());
                i++;
                continue;
            }
            int n = 1;
            while (i + n < pattern.Length && pattern[i + n] == c) n++;
            i += n;
            switch (c)
            {
                case 'y': case 'Y': case 'u': sb.Append(n == 2 ? "yy" : new string('y', Math.Max(n, 4) == 4 ? 4 : n)); break;
                case 'M': case 'L': sb.Append(n switch { 1 => "%M", 2 => "MM", 3 => "MMM", _ => "MMMM" }); break;
                case 'd': sb.Append(n == 1 ? "%d" : "dd"); break;
                case 'H': sb.Append(n == 1 ? "%H" : "HH"); break;
                case 'k': sb.Append(n == 1 ? "%H" : "HH"); break; // 1-24, approximated
                case 'K': case 'h': sb.Append(n == 1 ? "%h" : "hh"); break;
                case 'm': sb.Append(n == 1 ? "%m" : "mm"); break;
                case 's': sb.Append(n == 1 ? "%s" : "ss"); break;
                case 'S': sb.Append(new string('f', Math.Min(n, 7)) is var f && f.Length == 1 ? "%f" : new string('f', Math.Min(n, 7))); break;
                case 'E': sb.Append(n >= 4 ? "dddd" : "ddd"); break;
                case 'a': sb.Append("tt"); break;
                case 'z': sb.Append(n >= 4 ? "zzz" : "zzz"); break;
                case 'Z': sb.Append("zzz"); break;
                case 'X': sb.Append("zzz"); break;
                case 'G': sb.Append("gg"); break;
                default: AppendLiteral(sb, new string(c, n)); break;
            }
        }
        return sb.ToString();
    }

    private static void AppendLiteral(StringBuilder sb, string lit)
    {
        foreach (char ch in lit)
        {
            if (char.IsLetterOrDigit(ch) || ch is '\\' or '"' or '\'' or '%' or ':' or '/')
                sb.Append('\\').Append(ch);
            else sb.Append(ch);
        }
    }
}
