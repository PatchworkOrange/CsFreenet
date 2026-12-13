using System.Collections;
using Freenet.Compat;
using Freenet.Support;

namespace Freenet.IO.Comm;

/// <summary>
/// A message type: a name (whose Java String.hashCode is the type id on the wire), ordered typed
/// fields and a default priority. Field types use the C# equivalents of Java's boxed types; see
/// <see cref="Serializer"/>.
/// </summary>
public class MessageType
{
    private static readonly Dictionary<int, MessageType> _specs = new();

    private readonly string _name;
    private readonly List<string> _orderedFields = [];
    private readonly Dictionary<string, System.Type> _fields = new();
    private readonly Dictionary<string, System.Type> _linkedListTypes = new();
    private readonly bool internalOnly;
    private readonly short priority;
    private readonly bool isLossyPacketMessage;

    public MessageType(string name, short priority) : this(name, priority, false, false) { }

    public MessageType(string name, short priority, bool @internal, bool isLossyPacketMessage)
    {
        _name = name;
        this.priority = priority;
        this.isLossyPacketMessage = isLossyPacketMessage;
        internalOnly = @internal;
        int id = Java.StringHashCode(name);
        lock (_specs)
        {
            if (_specs.ContainsKey(id)) throw new InvalidOperationException("A message type by the name of " + name + " already exists!");
            _specs[id] = this;
        }
    }

    /// <summary>Java's anonymous-subclass initialiser: <c>new MessageType(...) {{ addField(...); }}</c>.</summary>
    public MessageType With(Action<MessageType> init)
    {
        init(this);
        return this;
    }

    public void Unregister()
    {
        lock (_specs) _specs.Remove(Java.StringHashCode(_name));
    }

    public void AddLinkedListField(string name, System.Type parameter)
    {
        _linkedListTypes[name] = parameter;
        AddField(name, typeof(IList));
    }

    public void AddField(string name, System.Type type)
    {
        _fields[name] = type;
        _orderedFields.Add(name);
    }

    public void AddRoutedToNodeMessageFields()
    {
        AddField(DMT.UID, typeof(long));
        AddField(DMT.TARGET_LOCATION, typeof(double));
        AddField(DMT.HTL, typeof(short));
        AddField(DMT.NODE_IDENTITY, typeof(ShortBuffer));
    }

    public bool CheckType(string fieldName, object? fieldValue)
    {
        if (fieldValue == null) return false;
        if (!_fields.TryGetValue(fieldName, out System.Type? defClass))
            throw new InvalidOperationException("Cannot set field \"" + fieldName + "\" which is not defined in the message type \"" + GetName() + "\".");
        System.Type valueClass = fieldValue.GetType();
        return defClass == valueClass || defClass.IsAssignableFrom(valueClass);
    }

    public System.Type? TypeOf(string field) => _fields.GetValueOrDefault(field);

    public override bool Equals(object? o) => o is MessageType mt && ReferenceEquals(mt._name, _name);

    public override int GetHashCode() => Java.StringHashCode(_name);

    public static MessageType? GetSpec(int specID, bool dontLog)
    {
        MessageType? id;
        lock (_specs) id = _specs.GetValueOrDefault(specID);
        if (id == null && !dontLog) Logger.Error(typeof(MessageType), "Unrecognised message type received (" + specID + ')');
        return id;
    }

    public string GetName() => _name;

    public IReadOnlyDictionary<string, System.Type> GetFields() => _fields;

    public IReadOnlyList<string> GetOrderedFields() => _orderedFields;

    public IReadOnlyDictionary<string, System.Type> GetLinkedListTypes() => _linkedListTypes;

    public bool IsInternalOnly() => internalOnly;

    public short GetDefaultPriority() => priority;

    public int GetMaxSize(int maxStringLength)
    {
        int length = 4; // the name's hash code
        foreach (System.Type t in _fields.Values) length += Serializer.Length(t, maxStringLength);
        return length;
    }

    public bool IsLossyPacketMessage() => isLossyPacketMessage;

    public override string ToString() => Loader.DotNetToJavaName(GetType()) + "@" + GetHashCode().ToString("x");
}
