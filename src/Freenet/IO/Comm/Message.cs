using System.Collections;
using System.Text;
using Freenet.Compat;
using Freenet.Support;

namespace Freenet.IO.Comm;

/// <summary>Thrown when a message field is set to a value of the wrong type.</summary>
public class IncorrectTypeException : InvalidOperationException
{
    public IncorrectTypeException(string s) : base(s) { }
}

/// <summary>
/// A message: a type plus field values, optionally with sub-messages. The wire format is the
/// type's name hash (int), the fields in definition order, then any sub-messages, each as an
/// unsigned short length followed by its encoding.
/// </summary>
public class Message
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static Message()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(Message));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(Message));
        }));
    }

    private readonly MessageType _spec;
    private readonly WeakReference<IPeerContext>? _sourceRef;
    private readonly bool _internal;
    private readonly Dictionary<string, object> _payload = new(8);
    private List<Message>? _subMessages;
    public readonly long localInstantiationTime;
    internal readonly int _receivedByteCount;
    internal short priority;

    /// <summary>Decodes a message (with sub-messages) from a packet; null if it cannot be decoded.</summary>
    public static Message? DecodeMessageFromPacket(byte[] buf, int offset, int length, IPeerContext peer, int overhead)
    {
        var bb = new ByteBufferInputStream(buf, offset, length);
        return DecodeMessage(bb, peer, length + overhead, true, false, false);
    }

    /// <summary>Decodes without logging unknown types.</summary>
    public static Message? DecodeMessageLax(byte[] buf, IPeerContext? peer, int overhead)
    {
        var bb = new ByteBufferInputStream(buf);
        return DecodeMessage(bb, peer, buf.Length + overhead, true, false, true);
    }

    private static Message? DecodeMessage(ByteBufferInputStream bb, IPeerContext? peer, int recvByteCount, bool mayHaveSubMessages, bool inSubMessage, bool veryLax)
    {
        MessageType? mspec;
        try
        {
            mspec = MessageType.GetSpec(bb.ReadInt(), veryLax);
        }
        catch (IOException e1)
        {
            if (logMINOR) Logger.Minor(typeof(Message), "Failed to read message type: " + e1, e1);
            return null;
        }
        if (mspec == null)
        {
            if (logMINOR) Logger.Minor(typeof(Message), "Bogus message type");
            return null;
        }
        if (mspec.IsInternalOnly())
        {
            if (logMINOR) Logger.Minor(typeof(Message), "Internal only message");
            return null; // silently discard internal-only messages
        }
        var m = new Message(mspec, peer, recvByteCount);
        try
        {
            foreach (string name in mspec.GetOrderedFields())
            {
                System.Type type = mspec.GetFields()[name];
                if (type == typeof(IList))
                    m.Set(name, Serializer.ReadListFromDataInputStream(mspec.GetLinkedListTypes()[name], bb));
                else
                    m.Set(name, Serializer.ReadFromDataInputStream(type, bb));
            }
            if (mayHaveSubMessages)
            {
                while (bb.Remaining() > 2) // sizeof(unsigned short) == 2
                {
                    ByteBufferInputStream bb2;
                    try
                    {
                        int size = bb.ReadUnsignedShort();
                        if (bb.Remaining() < size) return m;
                        bb2 = bb.Slice(size);
                    }
                    catch (EOFException)
                    {
                        if (logMINOR) Logger.Minor(typeof(Message), "No submessages, returning: " + m);
                        return m;
                    }
                    try
                    {
                        Message? subMessage = DecodeMessage(bb2, peer, 0, false, true, veryLax);
                        if (subMessage == null) return m;
                        if (logMINOR) Logger.Minor(typeof(Message), "Adding submessage: " + subMessage);
                        m.AddSubMessage(subMessage);
                    }
                    catch (Exception t)
                    {
                        Logger.Error(typeof(Message), "Failed to read sub-message: " + t, t);
                    }
                }
            }
        }
        catch (EOFException e)
        {
            string msg = peer?.GetPeer() + " sent a message packet that ends prematurely while deserialising " + mspec.GetName();
            if (inSubMessage)
            {
                if (logMINOR) Logger.Minor(typeof(Message), msg + " in sub-message", e);
            }
            else
            {
                Logger.Error(typeof(Message), msg, e);
            }
            return null;
        }
        catch (IOException e)
        {
            Logger.Error(typeof(Message), "Unexpected IOException: " + e + " reading from buffer stream", e);
            return null;
        }
        if (logMINOR) Logger.Minor(typeof(Message), "Returning message: " + m + " from " + m.GetSource());
        return m;
    }

    public Message(MessageType spec) : this(spec, null, 0) { }

    private Message(MessageType spec, IPeerContext? source, int recvByteCount)
    {
        localInstantiationTime = Java.CurrentTimeMillis();
        _spec = spec;
        if (source == null)
        {
            _internal = true;
            _sourceRef = null;
        }
        else
        {
            _internal = false;
            _sourceRef = source.GetWeakRef();
        }
        _receivedByteCount = recvByteCount;
        priority = spec.GetDefaultPriority();
    }

    private Message(Message m)
    {
        _spec = m._spec;
        _sourceRef = null;
        _internal = m._internal;
        foreach (var kv in m._payload) _payload[kv.Key] = kv.Value;
        _subMessages = null;
        localInstantiationTime = Java.CurrentTimeMillis();
        _receivedByteCount = 0;
        priority = m.priority;
    }

    // Java unboxes with a cast, so a missing field is a NullPointerException.
    private T Get<T>(string key) => (T)(_payload.GetValueOrDefault(key) ?? throw new NullReferenceException(key + " not set"));

    public bool GetBoolean(string key) => Get<bool>(key);
    public byte GetByte(string key) => Get<byte>(key);
    public short GetShort(string key) => Get<short>(key);
    public int GetInt(string key) => Get<int>(key);
    public long GetLong(string key) => Get<long>(key);
    public double GetDouble(string key) => Get<double>(key);
    public float GetFloat(string key) => Get<float>(key);
    public double[]? GetDoubleArray(string key) => (double[]?)_payload.GetValueOrDefault(key);
    public float[]? GetFloatArray(string key) => (float[]?)_payload.GetValueOrDefault(key);
    public string? GetString(string key) => (string?)_payload.GetValueOrDefault(key);
    public object? GetObject(string key) => _payload.GetValueOrDefault(key);

    public byte[] GetShortBufferBytes(string key) => ((ShortBuffer)GetObject(key)!).GetData();

    public void Set(string key, bool b) => Set(key, (object)b);
    public void Set(string key, byte b) => Set(key, (object)b);
    public void Set(string key, short s) => Set(key, (object)s);
    public void Set(string key, int i) => Set(key, (object)i);
    public void Set(string key, long l) => Set(key, (object)l);
    public void Set(string key, double d) => Set(key, (object)d);
    public void Set(string key, float f) => Set(key, (object)f);

    public void Set(string key, object? value)
    {
        if (!_spec.CheckType(key, value))
        {
            if (value == null) throw new IncorrectTypeException("Got null for " + key);
            throw new IncorrectTypeException("Got " + value.GetType() + ", expected " + _spec.TypeOf(key));
        }
        _payload[key] = value!;
    }

    public byte[] EncodeToPacket() => EncodeToPacket(true, false);

    private byte[] EncodeToPacket(bool includeSubMessages, bool isSubMessage)
    {
        if (logDEBUG) Logger.Debug(this, "My spec code: " + Java.StringHashCode(_spec.GetName()) + " for " + _spec.GetName());
        var baos = new MemoryStream();
        var dos = new DataOutputStream(baos);
        dos.WriteInt(Java.StringHashCode(_spec.GetName()));
        foreach (string name in _spec.GetOrderedFields())
        {
            object value = _payload.GetValueOrDefault(name) ?? throw new NullReferenceException("Field " + name + " not set in " + _spec.GetName());
            Serializer.WriteToDataOutputStream(value, dos);
        }
        if (_subMessages != null && includeSubMessages)
        {
            foreach (Message subMessage in _subMessages)
            {
                byte[] temp = subMessage.EncodeToPacket(false, true);
                dos.WriteShort(temp.Length);
                dos.Write(temp);
            }
        }
        dos.Flush();
        byte[] buf = baos.ToArray();
        if (logDEBUG) Logger.Debug(this, "Length: " + buf.Length + ", hash: " + Fields.HashCode(buf));
        return buf;
    }

    public override string ToString()
    {
        var ret = new StringBuilder(1000);
        string comma = "";
        ret.Append(_spec.GetName()).Append(" {");
        foreach (string name in _spec.GetFields().Keys)
        {
            ret.Append(comma);
            ret.Append(name).Append('=').Append(ValueToString(_payload.GetValueOrDefault(name)));
            comma = ", ";
        }
        ret.Append('}');
        return ret.ToString();
    }

    private static string ValueToString(object? o) => o switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        double d => Java.DoubleToString(d),
        float f => Java.FloatToString(f),
        _ => o.ToString() ?? "null",
    };

    public IPeerContext? GetSource() => _sourceRef != null && _sourceRef.TryGetTarget(out IPeerContext? pc) ? pc : null;

    public bool IsInternal() => _internal;

    public MessageType GetSpec() => _spec;

    public bool IsSet(string fieldName) => _payload.ContainsKey(fieldName);

    public object GetFromPayload(string fieldName) =>
        _payload.GetValueOrDefault(fieldName) ?? throw new FieldNotSetException(fieldName + " not set");

    public class FieldNotSetException : InvalidOperationException
    {
        public FieldNotSetException(string message) : base(message) { }
    }

    public void SetRoutedToNodeFields(long uid, double targetLocation, short htl, byte[] nodeIdentity)
    {
        Set(DMT.UID, uid);
        Set(DMT.TARGET_LOCATION, targetLocation);
        Set(DMT.HTL, htl);
        Set(DMT.NODE_IDENTITY, new ShortBuffer(nodeIdentity));
    }

    public int ReceivedByteCount() => _receivedByteCount;

    public void AddSubMessage(Message subMessage)
    {
        _subMessages ??= [];
        _subMessages.Add(subMessage);
    }

    public Message? GetSubMessage(MessageType t)
    {
        if (_subMessages == null) return null;
        foreach (Message m in _subMessages)
            if (ReferenceEquals(m.GetSpec(), t)) return m;
        return null;
    }

    public Message? GrabSubMessage(MessageType t)
    {
        if (_subMessages == null) return null;
        for (int i = 0; i < _subMessages.Count; i++)
        {
            Message m = _subMessages[i];
            if (ReferenceEquals(m.GetSpec(), t))
            {
                _subMessages.RemoveAt(i);
                return m;
            }
        }
        return null;
    }

    public long Age() => Java.CurrentTimeMillis() - localInstantiationTime;

    public short GetPriority() => priority;

    public void BoostPriority() => priority--;

    public Message CloneAndDropSubMessages() => new(this);
}
