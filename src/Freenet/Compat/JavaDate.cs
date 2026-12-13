using System.Globalization;

namespace Freenet.Compat;

/// <summary>java.util.Date: milliseconds since 1970 (UTC); ToString() in Java's format.</summary>
public sealed class JavaDate : IComparable<JavaDate>
{
    private readonly long millis;

    public JavaDate() => millis = Java.CurrentTimeMillis();

    public JavaDate(long millis) => this.millis = millis;

    public long GetTime() => millis;

    public JavaDate Clone() => new(millis);

    /// <summary>The hand-ported client layer keeps dates as DateTime (UTC).</summary>
    public static implicit operator JavaDate?(DateTime? d) => d == null ? null : new JavaDate(new DateTimeOffset(DateTime.SpecifyKind(d.Value, d.Value.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : d.Value.Kind)).ToUnixTimeMilliseconds());

    public DateTime ToDateTime() => DateTimeOffset.FromUnixTimeMilliseconds(millis).UtcDateTime;

    public bool Before(JavaDate o) => millis < o.millis;

    public bool After(JavaDate o) => millis > o.millis;

    public int CompareTo(JavaDate? o) => millis.CompareTo(o!.millis);

    public override bool Equals(object? o) => o is JavaDate d && d.millis == millis;

    public override int GetHashCode() => (int)(millis ^ (millis >>> 32));

    /// <summary>"EEE MMM dd HH:mm:ss zzz yyyy" in local time, as Date.toString().</summary>
    public override string ToString()
    {
        var t = DateTimeOffset.FromUnixTimeMilliseconds(millis).ToLocalTime();
        string zone = TimeZoneInfo.Local.IsDaylightSavingTime(t) ? TimeZoneInfo.Local.DaylightName : TimeZoneInfo.Local.StandardName;
        if (zone.Length > 5) zone = t.Offset == TimeSpan.Zero ? "UTC" : "GMT" + t.ToString("zzz", CultureInfo.InvariantCulture);
        return t.ToString("ddd MMM dd HH:mm:ss ", CultureInfo.InvariantCulture) + zone + t.ToString(" yyyy", CultureInfo.InvariantCulture);
    }
}

/// <summary>java.util.Date methods on DateTime (the client layer's event times).</summary>
public static class JavaDateTimeExtensions
{
    public static long GetTime(this DateTime d) => new DateTimeOffset(d.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : d).ToUnixTimeMilliseconds();

    public static long GetTime(this DateTime? d) => d!.Value.GetTime();

    public static JavaDate? Clone(this DateTime? d) => d;
}
