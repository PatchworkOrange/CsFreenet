using Freenet.Compat;

namespace Freenet.Node;

/// <summary>A job with a thread priority (NativeThread.PriorityLevel value). Converted from freenet.node.PrioRunnable.</summary>
public interface IPrioRunnable : IRunnable
{
    int GetPriority();
}

/// <summary>A job quick enough to run directly on the ticker thread. Converted from freenet.node.FastRunnable.</summary>
public interface IFastRunnable : IRunnable
{
}

/// <summary>An IPrioRunnable from a lambda.</summary>
public class PrioRunnable : Runnable, IPrioRunnable
{
    private readonly int priority;

    public PrioRunnable(Action action, int priority, string name = null) : base(action, name)
    {
        this.priority = priority;
    }

    public int GetPriority() => priority;
}

/// <summary>An IFastRunnable from a lambda.</summary>
public class FastRunnable : Runnable, IFastRunnable
{
    public FastRunnable(Action action, string name = null) : base(action, name) { }
}
