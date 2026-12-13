using System.Globalization;

namespace Freenet.Compat;

/// <summary>java.time.ZoneOffset (UTC only).</summary>
public sealed class ZoneOffset
{
    public static readonly ZoneOffset UTC = new();

    private ZoneOffset() { }
}

/// <summary>java.time.Clock: the system clock or a fixed instant (for tests).</summary>
public abstract class Clock
{
    public static Clock System(ZoneOffset zone) => new SystemClock();

    public static Clock SystemUTC() => new SystemClock();

    public static Clock Fixed(DateTime utcInstant, ZoneOffset zone) => new FixedClock(DateTime.SpecifyKind(utcInstant, DateTimeKind.Utc));

    public static Clock Fixed(long epochMillis, ZoneOffset zone) => new FixedClock(DateTimeOffset.FromUnixTimeMilliseconds(epochMillis).UtcDateTime);

    /// <summary>Current UTC time.</summary>
    public abstract DateTime UtcNow();

    public long Millis() => new DateTimeOffset(UtcNow()).ToUnixTimeMilliseconds();

    private sealed class SystemClock : Clock
    {
        public override DateTime UtcNow() => DateTime.UtcNow;
    }

    private sealed class FixedClock(DateTime t) : Clock
    {
        public override DateTime UtcNow() => t;
    }
}

/// <summary>java.time.temporal.ChronoUnit (the units fred uses).</summary>
public enum ChronoUnit { MILLIS, SECONDS, MINUTES, HOURS, DAYS }

/// <summary>java.time.LocalDateTime (UTC-based, millisecond precision suffices for fred).</summary>
public readonly struct LocalDateTime : IComparable<LocalDateTime>
{
    private readonly DateTime t;

    private LocalDateTime(DateTime t) => this.t = DateTime.SpecifyKind(t, DateTimeKind.Unspecified);

    public static LocalDateTime Now(Clock clock) => new(clock.UtcNow());

    public static LocalDateTime Of(int year, int month, int day, int hour, int minute, int second = 0) => new(new DateTime(year, month, day, hour, minute, second));

    public LocalDateTime PlusDays(long d) => new(t.AddDays(d));

    public LocalDateTime MinusDays(long d) => new(t.AddDays(-d));

    public LocalDateTime PlusHours(long h) => new(t.AddHours(h));

    public LocalDateTime PlusMinutes(long m) => new(t.AddMinutes(m));

    public LocalDateTime PlusSeconds(long s) => new(t.AddSeconds(s));

    public LocalDateTime WithHour(int h) => new(t.Date.AddHours(h).AddMinutes(t.Minute).AddSeconds(t.Second).AddTicks(t.Ticks % TimeSpan.TicksPerSecond));

    public LocalDateTime WithMinute(int m) => new(t.AddMinutes(m - t.Minute));

    public LocalDateTime WithSecond(int s) => new(t.AddSeconds(s - t.Second));

    public int GetYear() => t.Year;

    public int GetMonthValue() => t.Month;

    public int GetDayOfMonth() => t.Day;

    public int GetHour() => t.Hour;

    public int GetMinute() => t.Minute;

    public int GetSecond() => t.Second;

    /// <summary>Whole units from this to end (truncated toward zero, as Java).</summary>
    public long Until(LocalDateTime end, ChronoUnit unit)
    {
        long ticks = end.t.Ticks - t.Ticks;
        long per = unit switch
        {
            ChronoUnit.MILLIS => TimeSpan.TicksPerMillisecond,
            ChronoUnit.SECONDS => TimeSpan.TicksPerSecond,
            ChronoUnit.MINUTES => TimeSpan.TicksPerMinute,
            ChronoUnit.HOURS => TimeSpan.TicksPerHour,
            _ => TimeSpan.TicksPerDay,
        };
        return ticks / per;
    }

    public bool IsBefore(LocalDateTime o) => t < o.t;

    public bool IsAfter(LocalDateTime o) => t > o.t;

    public int CompareTo(LocalDateTime o) => t.CompareTo(o.t);

    internal DateTime Value => t;

    public override string ToString() => t.ToString(t.Millisecond != 0 ? "yyyy-MM-dd'T'HH:mm:ss.fff" : t.Second != 0 ? "yyyy-MM-dd'T'HH:mm:ss" : "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>java.time.format.DateTimeFormatter (ISO_DATE / ISO_LOCAL_DATE only).</summary>
public sealed class DateTimeFormatter
{
    public static readonly DateTimeFormatter ISO_DATE = new("yyyy-MM-dd");

    public static readonly DateTimeFormatter ISO_LOCAL_DATE = ISO_DATE;

    private readonly string pattern;

    private DateTimeFormatter(string pattern) => this.pattern = pattern;

    public string Format(LocalDateTime d) => d.Value.ToString(pattern, CultureInfo.InvariantCulture);
}

/// <summary>java.util.TimerTask.</summary>
public abstract class TimerTask : IRunnable
{
    private volatile bool cancelled;

    internal System.Threading.Timer? timer;

    public abstract void Run();

    public bool Cancel()
    {
        bool was = !cancelled;
        cancelled = true;
        timer?.Dispose();
        return was;
    }

    internal bool IsCancelled => cancelled;
}

/// <summary>java.util.Timer: one-shot scheduling of TimerTasks.</summary>
public sealed class JavaTimer
{
    private volatile bool cancelled;

    public JavaTimer() { }

    public JavaTimer(bool daemon) { }

    public JavaTimer(string name, bool daemon) { }

    public void Schedule(TimerTask task, long delayMillis)
    {
        if (cancelled) throw new InvalidOperationException("JavaTimer already cancelled.");
        if (delayMillis < 0) throw new ArgumentException("Negative delay.");
        task.timer = new System.Threading.Timer(_ =>
        {
            if (cancelled || task.IsCancelled) return;
            try { task.Run(); }
            catch (Exception e) { Freenet.Support.Logger.Error(typeof(JavaTimer), "Caught " + e + " running " + task, e); }
            finally { task.timer?.Dispose(); }
        }, null, delayMillis, System.Threading.Timeout.Infinite);
    }

    /// <summary>Runs the task every periodMillis after delayMillis (fixed-rate: periods are measured from the start).</summary>
    public void ScheduleAtFixedRate(TimerTask task, long delayMillis, long periodMillis)
    {
        if (cancelled) throw new InvalidOperationException("JavaTimer already cancelled.");
        if (delayMillis < 0) throw new ArgumentException("Negative delay.");
        if (periodMillis <= 0) throw new ArgumentException("Non-positive period.");
        task.timer = new System.Threading.Timer(_ =>
        {
            if (cancelled || task.IsCancelled)
            {
                task.timer?.Dispose();
                return;
            }
            try { task.Run(); }
            catch (Exception e) { Freenet.Support.Logger.Error(typeof(JavaTimer), "Caught " + e + " running " + task, e); }
        }, null, delayMillis, periodMillis);
    }

    public void Cancel() => cancelled = true;
}

/// <summary>java.text.NumberFormat.getInstance() subset: grouped integers / up to 3 decimals.</summary>
public sealed class NumberFormat
{
    private int maxFractionDigits = 3;
    private int minIntegerDigits = 1;

    public static NumberFormat GetInstance() => new();

    public void SetMaximumFractionDigits(int n) => maxFractionDigits = n;

    public void SetMinimumIntegerDigits(int n) => minIntegerDigits = Math.Max(0, n);

    private string IntPattern => minIntegerDigits <= 1 ? "#,##0" : "#,##" + new string('0', minIntegerDigits);

    public string Format(long v) => v.ToString(IntPattern, CultureInfo.InvariantCulture);

    public string Format(double v) => v.ToString(IntPattern + "." + new string('#', maxFractionDigits), CultureInfo.InvariantCulture);
}
