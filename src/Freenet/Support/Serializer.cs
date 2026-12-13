using System.Collections;
using System.Text;
using Freenet.Compat;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.Keys;

namespace Freenet.Support;

/// <summary>
/// Reads and writes message fields. The formats are Java's DataOutputStream ones (big-endian;
/// strings as an int length then UTF-16 chars), so messages are byte-identical to the Java node's.
/// Java's boxed types map to: Boolean→bool, Byte→byte, Short→short, Integer→int, Long→long,
/// Double→double, Float→float, String→string, LinkedList→IList.
/// </summary>
public static class Serializer
{
    public const int MAX_BITARRAY_SIZE = 2048 * 8;

    /// <summary>NewPacketFormat.MAX_MESSAGE_SIZE.</summary>
    public const int MAX_MESSAGE_SIZE = 4096;

    /// <summary>Max packet format size - 4 to account for starting size integer.</summary>
    public const int MAX_ARRAY_LENGTH = MAX_MESSAGE_SIZE - 4;

    public static List<object> ReadListFromDataInputStream(System.Type elementType, IDataInput dis)
    {
        var ret = new List<object>();
        int length = dis.ReadInt();
        for (int x = 0; x < length; x++) ret.Add(ReadFromDataInputStream(elementType, dis));
        return ret;
    }

    public static object ReadFromDataInputStream(System.Type type, IDataInput dis)
    {
        if (type == typeof(bool))
        {
            // readByte rather than readBoolean: values other than 0 or 1 indicate a problem.
            byte b = dis.ReadByte();
            return b switch
            {
                1 => true,
                0 => false,
                _ => throw new IOException("Boolean is non boolean value: " + (sbyte)b),
            };
        }
        if (type == typeof(byte)) return dis.ReadByte();
        if (type == typeof(short)) return dis.ReadShort();
        if (type == typeof(int)) return dis.ReadInt();
        if (type == typeof(long)) return dis.ReadLong();
        if (type == typeof(double)) return dis.ReadDouble();
        if (type == typeof(float)) return dis.ReadFloat();
        if (type == typeof(string))
        {
            int length = dis.ReadInt();
            if (length < 0 || length > MAX_ARRAY_LENGTH) throw new IOException("Invalid string length: " + length);
            var sb = new StringBuilder(length);
            for (int x = 0; x < length; x++) sb.Append(dis.ReadChar());
            return sb.ToString();
        }
        if (type == typeof(Buffer)) return new Buffer(dis);
        if (type == typeof(ShortBuffer)) return new ShortBuffer(dis);
        if (type == typeof(Peer)) return new Peer(dis);
        if (type == typeof(BitArray)) return new BitArray(dis, MAX_BITARRAY_SIZE);
        // Key.Read rather than the type-specific readers, because Write writes the type field.
        if (type == typeof(NodeCHK) || type == typeof(NodeSSK) || type == typeof(Key)) return Key.Read(dis);
        if (type == typeof(double[]))
        {
            var array = new double[dis.ReadByte()]; // unsigned: up to 255
            for (int i = 0; i < array.Length; i++) array[i] = dis.ReadDouble();
            return array;
        }
        if (type == typeof(float[]))
        {
            short length = dis.ReadShort();
            if (length < 0 || length > MAX_ARRAY_LENGTH / 4) throw new IOException("Invalid flat array length: " + length);
            var array = new float[length];
            for (int i = 0; i < array.Length; i++) array[i] = dis.ReadFloat();
            return array;
        }
        throw new InvalidOperationException("Unrecognised field type: " + type);
    }

    public static void WriteToDataOutputStream(object @object, DataOutputStream dos)
    {
        switch (@object)
        {
            case long l: dos.WriteLong(l); break;
            case bool b: dos.WriteBoolean(b); break;
            case int i: dos.WriteInt(i); break;
            case short s: dos.WriteShort(s); break;
            case double d: dos.WriteDouble(d); break;
            case float f: dos.WriteFloat(f); break;
            case IWritableToDataOutputStream w: w.WriteToDataOutputStream(dos); break;
            case string str:
                dos.WriteInt(str.Length);
                foreach (char c in str) dos.WriteChar(c);
                break;
            case byte by: dos.Write(by); break;
            case sbyte sb: dos.Write((byte)sb); break;
            case double[] da:
                // writeByte takes the eight lower-order bits: the length is capped at 255.
                if (da.Length > 255)
                    throw new ArgumentException("Cannot serialize an array of more than 255 doubles; attempted to serialize " + da.Length + ".");
                dos.WriteByte(da.Length);
                foreach (double e in da) dos.WriteDouble(e);
                break;
            case float[] fa:
                dos.WriteShort(fa.Length);
                foreach (float e in fa) dos.WriteFloat(e);
                break;
            case IList ll:
                lock (ll)
                {
                    dos.WriteInt(ll.Count);
                    foreach (object o in ll) WriteToDataOutputStream(o, dos);
                }
                break;
            default:
                throw new InvalidOperationException("Unrecognised field type: " + @object.GetType());
        }
    }

    public static int Length(System.Type type, int maxStringLength)
    {
        if (type == typeof(long)) return 8;
        if (type == typeof(bool)) return 1;
        if (type == typeof(int)) return 4;
        if (type == typeof(short)) return 2;
        if (type == typeof(double)) return 8;
        if (typeof(IWritableToDataOutputStream).IsAssignableFrom(type)) throw new ArgumentException("Unknown length for " + type);
        if (type == typeof(string)) return 4 + maxStringLength * 2; // Written as chars
        if (type == typeof(IList)) throw new ArgumentException("Unknown length for LinkedList");
        if (type == typeof(byte)) return 1;
        throw new InvalidOperationException("Unrecognised field type: " + type);
    }
}
