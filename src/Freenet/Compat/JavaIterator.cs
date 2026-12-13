namespace Freenet.Compat;

/// <summary>
/// java.util.Iterator-style interface (hasNext/next) used where Freenet code relies on
/// explicit iterator objects. Also enumerable so it works with foreach.
/// </summary>
public interface IJavaIterator<out T> : IEnumerable<T>
{
    bool HasNext();
    T Next();
}

/// <summary>Adapts an IEnumerable to <see cref="IJavaIterator{T}"/> with one-element lookahead.</summary>
public sealed class JavaIterator<T> : IJavaIterator<T>
{
    private readonly IEnumerator<T> e;
    private bool peeked;
    private bool hasPeek;
    private T peek;

    public JavaIterator(IEnumerable<T> source)
    {
        e = source.GetEnumerator();
    }

    public bool HasNext()
    {
        if (!peeked)
        {
            hasPeek = e.MoveNext();
            if (hasPeek) peek = e.Current;
            peeked = true;
        }
        return hasPeek;
    }

    public T Next()
    {
        if (!HasNext()) throw new InvalidOperationException("NoSuchElementException");
        peeked = false;
        return peek;
    }

    public IEnumerator<T> GetEnumerator()
    {
        while (HasNext()) yield return Next();
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
