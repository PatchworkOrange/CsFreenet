namespace Freenet.Compat;

/// <summary>
/// java.lang.Runnable. Jobs are objects (not delegates) because Freenet compares them by identity
/// (removing queued jobs, "no duplicates" scheduling) and checks their type (PrioRunnable, FastRunnable).
/// </summary>
public interface IRunnable
{
    void Run();
}

/// <summary>An IRunnable from a lambda (Java's anonymous Runnable classes).</summary>
public class Runnable : IRunnable
{
    private readonly Action action;
    private readonly string name;

    public Runnable(Action action, string name = null)
    {
        this.action = action ?? throw new ArgumentNullException(nameof(action));
        this.name = name;
    }

    public void Run() => action();

    public override string ToString() => name ?? base.ToString();
}

/// <summary>java.util.Enumeration.</summary>
public interface IEnumeration<out T>
{
    bool HasMoreElements();

    T NextElement();
}
