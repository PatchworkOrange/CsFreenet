using Freenet.Compat;
using Freenet.IO.Comm;
using Freenet.Support;

namespace Freenet.Node;

/// <summary>A message queued for sending to a peer, with its callbacks.</summary>
public class MessageItem
{
    internal readonly Message? msg;
    internal readonly byte[] buf;
    internal readonly IAsyncMessageCallback[]? cb;
    internal readonly long submitted;
    /// <summary>If true, the buffer contains a formatted packet.</summary>
    internal readonly bool formatted;
    internal readonly IByteCounter? ctrCallback;
    private readonly short priority;
    private long cachedID;
    private bool hasCachedID;
    private long deadline;

    public MessageItem(Message msg2, IAsyncMessageCallback[]? cb2, IByteCounter? ctr, short overridePriority)
    {
        msg = msg2;
        cb = cb2;
        formatted = false;
        ctrCallback = ctr;
        submitted = Java.CurrentTimeMillis();
        priority = overridePriority > 0 ? overridePriority : msg2.GetPriority();
        buf = msg.EncodeToPacket();
        if (buf.Length > Serializer.MAX_MESSAGE_SIZE)
        {
            // Fairness between UIDs happens at the level of message queueing, so very big messages
            // could starve others, causing timeouts.
            Logger.Error(this, "WARNING: Message too big: " + buf.Length + " for " + msg2, new Exception("error"));
        }
    }

    public MessageItem(Message msg2, IAsyncMessageCallback[]? cb2, IByteCounter? ctr) : this(msg2, cb2, ctr, -1) { }

    public MessageItem(byte[] data, IAsyncMessageCallback[]? cb2, bool formatted, IByteCounter? ctr, short priority)
    {
        cb = cb2;
        msg = null;
        buf = data;
        this.formatted = formatted;
        if (formatted && buf == null) throw new NullReferenceException();
        ctrCallback = ctr;
        submitted = Java.CurrentTimeMillis();
        this.priority = priority;
    }

    public byte[] GetData() => buf;

    public int GetLength() => buf.Length;

    /// <summary>Called when a packet containing (part of) the message has been sent.</summary>
    public void OnSent(int length)
    {
        // Bytes are counted before the callbacks run; this matters for load management.
        if (ctrCallback == null) return;
        try
        {
            ctrCallback.SentBytes(length);
        }
        catch (Exception t)
        {
            Logger.Error(this, "Caught " + t + " reporting " + length + " sent bytes on " + this, t);
        }
    }

    public short GetPriority() => priority;

    public override string ToString() => Atomic.ObjectToString(this) + ":formatted=" + (formatted ? "true" : "false") + ",msg=" + msg;

    public void OnDisconnect() => ForEach(c => c.Disconnected());

    public void OnFailed() => ForEach(c => c.FatalError());

    public void OnSentAll() => ForEach(c => c.Sent());

    private void ForEach(Action<IAsyncMessageCallback> action)
    {
        if (cb == null) return;
        foreach (IAsyncMessageCallback cbi in cb)
        {
            try
            {
                action(cbi);
            }
            catch (Exception t)
            {
                Logger.Error(this, "Caught " + t + " calling sent() on " + cbi + " for " + this, t);
            }
        }
    }

    /// <summary>The message's UID field, or -1.</summary>
    public long GetID()
    {
        lock (this)
        {
            if (hasCachedID) return cachedID;
            cachedID = GenerateID();
            hasCachedID = true;
            return cachedID;
        }
    }

    private long GenerateID() => msg?.GetObject(DMT.UID) is long l ? l : -1;

    public void SetDeadline(long time)
    {
        lock (this) deadline = time;
    }

    public void ClearDeadline()
    {
        lock (this) deadline = 0;
    }

    public long GetDeadline()
    {
        lock (this) return deadline;
    }
}
