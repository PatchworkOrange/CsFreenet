using System.Collections;
using Freenet.Compat;

namespace Freenet.Support;

/// <summary>Non-generic view of a doubly linked list, used as an item's parent.</summary>
public interface IDoublyLinkedList
{
}

/// <summary>An item that can be in one doubly linked list at a time (intrusive links).</summary>
public interface IDoublyLinkedListItem
{
    IDoublyLinkedListItem? GetNext();

    /// <summary>Sets next; returns the old value.</summary>
    IDoublyLinkedListItem? SetNext(IDoublyLinkedListItem? i);

    IDoublyLinkedListItem? GetPrev();

    IDoublyLinkedListItem? SetPrev(IDoublyLinkedListItem? i);

    IDoublyLinkedList? GetParent();

    IDoublyLinkedList? SetParent(IDoublyLinkedList? l);
}

/// <summary>A framework for an intrusive doubly linked list.</summary>
public interface IDoublyLinkedList<T> : IDoublyLinkedList, IEnumerable<T> where T : class, IDoublyLinkedListItem
{
    void Clear();

    int Size();

    bool IsEmpty();

    IEnumeration<T> Elements();

    bool Contains(T item);

    /// <summary>The first item, or null.</summary>
    T? Head();

    /// <summary>The last item, or null.</summary>
    T? Tail();

    /// <summary>Puts the item before the first.</summary>
    void Unshift(T i);

    /// <summary>Removes and returns the first item, or null.</summary>
    T? Shift();

    /// <summary>Removes the first n items as a new list.</summary>
    IDoublyLinkedList<T> Shift(int n);

    /// <summary>Puts the item after the last.</summary>
    void Push(T i);

    /// <summary>Removes and returns the last item, or null.</summary>
    T? Pop();

    /// <summary>Removes the last n items as a new list.</summary>
    IDoublyLinkedList<T> Pop(int n);

    bool HasNext(T i);

    bool HasPrev(T i);

    T? Next(T i);

    T? Prev(T i);

    /// <summary>Removes the item; returns it, or null if it was not in a list.</summary>
    T? Remove(T i);

    /// <summary>Inserts j before i (at the end if i is null).</summary>
    void InsertPrev(T? i, T j);

    /// <summary>Inserts j after i (at the start if i is null).</summary>
    void InsertNext(T? i, T j);
}

/// <summary>An item already belongs to a (different) list, or is linked when it should not be.</summary>
public class PromiscuousItemException : Exception
{
    internal PromiscuousItemException(IDoublyLinkedListItem item) : base(item.ToString()) { }

    public PromiscuousItemException(IDoublyLinkedListItem item, IDoublyLinkedList? parent) : base(item + ":" + parent) { }
}

/// <summary>An item claims to be first or last in a list that disagrees.</summary>
public class VirginItemException : Exception
{
    internal VirginItemException(IDoublyLinkedListItem item) : base(item.ToString()) { }
}

/// <summary>Intrusive doubly linked list. Not thread-safe.</summary>
public class DoublyLinkedListImpl<T> : IDoublyLinkedList<T> where T : class, IDoublyLinkedListItem
{
    protected int size;
    protected T? _firstItem, _lastItem;

    public DoublyLinkedListImpl()
    {
        Clear();
    }

    protected DoublyLinkedListImpl(T? _h, T? _t, int size)
    {
        _firstItem = _h;
        _lastItem = _t;
        T? i = _firstItem;
        while (i != null)
        {
            i.SetParent(this);
            i = (T?)i.GetNext();
        }
        this.size = size;
    }

    public void Clear()
    {
        if (_firstItem == null) return;
        T? pos = _firstItem;
        while (pos != null)
        {
            pos.SetParent(null);
            pos.SetPrev(null);
            T opos = pos;
            pos = (T?)pos.GetNext();
            opos.SetNext(null);
        }
        _firstItem = _lastItem = null;
        size = 0;
    }

    public int Size() => size;

    public bool IsEmpty() => size == 0;

    public IEnumeration<T> Elements() => new ForwardWalker(this);

    public bool Contains(T item)
    {
        foreach (T i in this)
            if (i.Equals(item)) return true;
        return false;
    }

    public T? Head() => size == 0 ? null : _firstItem;

    public T? Tail() => size == 0 ? null : _lastItem;

    public void Unshift(T i) => InsertNext(null, i);

    public T? Shift() => size == 0 ? null : Remove(_firstItem!);

    public IDoublyLinkedList<T> Shift(int n)
    {
        if (n > size) n = size;
        if (n < 1) return new DoublyLinkedListImpl<T>();
        T i = _firstItem!;
        for (int m = 0; m < n - 1; ++m) i = (T)i.GetNext()!;
        T newTailItem = i;
        T? newFirstItem = (T?)newTailItem.GetNext();
        newTailItem.SetNext(null);
        var newlist = new DoublyLinkedListImpl<T>(_firstItem, newTailItem, n);
        if (newFirstItem != null)
        {
            newFirstItem.SetPrev(null);
            _firstItem = newFirstItem;
        }
        else
        {
            _firstItem = _lastItem = null;
        }
        size -= n;
        return newlist;
    }

    public void Push(T i) => InsertPrev(null, i);

    public T? Pop() => size == 0 ? null : Remove(_lastItem!);

    public IDoublyLinkedList<T> Pop(int n)
    {
        if (n > size) n = size;
        if (n < 1) return new DoublyLinkedListImpl<T>();
        T i = _lastItem!;
        for (int m = 0; m < n - 1; ++m) i = (T)i.GetPrev()!;
        T newFirstItem = i;
        T? newLastItem = (T?)newFirstItem.GetPrev();
        newFirstItem.SetPrev(null);
        var newlist = new DoublyLinkedListImpl<T>(newFirstItem, _lastItem, n);
        if (newLastItem != null)
        {
            newLastItem.SetNext(null);
            _lastItem = newLastItem;
        }
        else
        {
            _firstItem = _lastItem = null;
        }
        size -= n;
        return newlist;
    }

    public bool HasNext(T i) => i.GetNext() != null;

    public bool HasPrev(T i) => i.GetPrev() != null;

    public T? Next(T i) => (T?)i.GetNext();

    public T? Prev(T i) => (T?)i.GetPrev();

    public virtual T? Remove(T i)
    {
        if (i.GetParent() == null || IsEmpty()) return null; // not in list
        if (i.GetParent() != this) throw new PromiscuousItemException(i, i.GetParent());
        T? next = (T?)i.GetNext();
        T? prev = (T?)i.GetPrev();
        if (next == null) _lastItem = prev; // last item
        else next.SetPrev(prev);
        if (prev == null) _firstItem = next; // first item
        else prev.SetNext(next);
        i.SetNext(null);
        i.SetPrev(null);
        --size;
        i.SetParent(null);
        return i;
    }

    public virtual void InsertPrev(T? i, T j)
    {
        if (j.GetParent() != null) throw new PromiscuousItemException(j, j.GetParent());
        if (j.GetNext() != null || j.GetPrev() != null) throw new PromiscuousItemException(j);
        if (i == null)
        {
            j.SetPrev(_lastItem);
            j.SetNext(null);
            j.SetParent(this);
            if (_lastItem != null)
            {
                _lastItem.SetNext(j);
                _lastItem = j;
            }
            else
            {
                _firstItem = _lastItem = j;
            }
            ++size;
        }
        else
        {
            if (i.GetParent() == null) throw new PromiscuousItemException(i, i.GetParent());
            if (i.GetParent() != this) throw new PromiscuousItemException(i, i.GetParent());
            T? prev = (T?)i.GetPrev();
            if (prev == null)
            {
                if (i != _firstItem) throw new VirginItemException(i);
                _firstItem = j;
            }
            else
            {
                prev.SetNext(j);
            }
            j.SetPrev(prev);
            i.SetPrev(j);
            j.SetNext(i);
            j.SetParent(this);
            ++size;
        }
    }

    public virtual void InsertNext(T? i, T j)
    {
        // (Java reports i's parent here; j's parent is what is wrong.)
        if (j.GetParent() != null) throw new PromiscuousItemException(j, j.GetParent());
        if (j.GetNext() != null || j.GetPrev() != null) throw new PromiscuousItemException(j);
        if (i == null)
        {
            j.SetPrev(null);
            j.SetNext(_firstItem);
            j.SetParent(this);
            if (_firstItem != null)
            {
                _firstItem.SetPrev(j);
                _firstItem = j;
            }
            else
            {
                _firstItem = _lastItem = j;
            }
            ++size;
        }
        else
        {
            if (i.GetParent() != this) throw new PromiscuousItemException(i, i.GetParent());
            T? next = (T?)i.GetNext();
            if (next == null)
            {
                if (i != _lastItem) throw new VirginItemException(i);
                _lastItem = j;
            }
            else
            {
                next.SetPrev(j);
            }
            j.SetNext(next);
            i.SetNext(j);
            j.SetPrev(i);
            j.SetParent(this);
            ++size;
        }
    }

    public IEnumeration<T> ReverseElements() => new ReverseWalker(this);

    private sealed class ForwardWalker(DoublyLinkedListImpl<T> list) : IEnumeration<T>
    {
        private T? next = list._firstItem;

        public bool HasMoreElements() => next != null;

        public T NextElement()
        {
            if (next == null) throw new InvalidOperationException("NoSuchElementException");
            T result = next;
            next = (T?)next.GetNext();
            return result;
        }
    }

    private sealed class ReverseWalker(DoublyLinkedListImpl<T> list) : IEnumeration<T>
    {
        private T? next = list._lastItem;

        public bool HasMoreElements() => next != null;

        public T NextElement()
        {
            if (next == null) throw new InvalidOperationException("NoSuchElementException");
            T result = next;
            next = (T?)next.GetPrev();
            return result;
        }
    }

    /// <summary>A convenient base class for list items.</summary>
    public class Item : IDoublyLinkedListItem
    {
        private IDoublyLinkedListItem? prev;
        private IDoublyLinkedListItem? next;
        private IDoublyLinkedList? list;

        public IDoublyLinkedListItem? GetNext() => next;

        public IDoublyLinkedListItem? SetNext(IDoublyLinkedListItem? i)
        {
            var old = next;
            next = i;
            return old;
        }

        public IDoublyLinkedListItem? GetPrev() => prev;

        public IDoublyLinkedListItem? SetPrev(IDoublyLinkedListItem? i)
        {
            var old = prev;
            prev = i;
            return old;
        }

        public virtual IDoublyLinkedList? GetParent() => list;

        public virtual IDoublyLinkedList? SetParent(IDoublyLinkedList? l)
        {
            var old = list;
            list = l;
            return old;
        }
    }

    public IEnumerator<T> GetEnumerator()
    {
        var e = Elements();
        while (e.HasMoreElements()) yield return e.NextElement();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Non-generic base for list items (DoublyLinkedListImpl.Item in Java).</summary>
public class DoublyLinkedListItem : DoublyLinkedListImpl<DoublyLinkedListItem>.Item
{
}
