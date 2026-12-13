using Freenet.Compat;

namespace Freenet.Support;

/// <summary>
/// This class provides encoding of byte arrays into Base64-encoded strings, and decoding the
/// other way. Freenet's default alphabet replaces '+' and '/' with '~' and '-' (URL-safe) and
/// omits padding. Converted from freenet.support.Base64.
/// </summary>
public static class Base64
{
    private static readonly char[] base64Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789~-".ToCharArray();
    private static readonly char[] base64StandardAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/".ToCharArray();

    /// <summary>A reverse lookup table to convert base64 letters back into a 6-bit sequence. 0xFF marks invalid.</summary>
    private static readonly byte[] base64Reverse;
    private static readonly byte[] base64StandardReverse;

    static Base64()
    {
        base64Reverse = new byte[128];
        base64StandardReverse = new byte[base64Reverse.Length];
        // Set all entries to 0xFF, which means that that particular letter is not a legal base64 letter.
        for (int i = 0; i < base64Reverse.Length; i++)
        {
            base64Reverse[i] = 0xFF;
            base64StandardReverse[i] = 0xFF;
        }
        for (int i = 0; i < base64Alphabet.Length; i++)
        {
            base64Reverse[base64Alphabet[i]] = (byte)i;
            base64StandardReverse[base64StandardAlphabet[i]] = (byte)i;
        }
    }

    /// <summary>Encode to a Freenet-alphabet Base64 string without padding.</summary>
    public static string Encode(byte[] @in) => Encode(@in, false);

    /// <summary>Encode to a Freenet-alphabet Base64 string, optionally padding with '='.</summary>
    public static string Encode(byte[] @in, bool equalsPad) => Encode(@in, equalsPad, base64Alphabet);

    public static string EncodeUTF8(string @in) => EncodeUTF8(@in, false);

    public static string EncodeUTF8(string @in, bool equalsPad) => Encode(Java.GetUtf8Bytes(@in), equalsPad, base64Alphabet);

    /// <summary>Standard Base64 ("+/" alphabet, padded) of the UTF-8 bytes of a string.</summary>
    public static string EncodeStandardUTF8(string @in) => EncodeStandard(Java.GetUtf8Bytes(@in));

    /// <summary>Standard Base64 encoding ("+/" alphabet, padded).</summary>
    public static string EncodeStandard(byte[] @in) => Encode(@in, true, base64StandardAlphabet);

    private static string Encode(byte[] @in, bool equalsPad, char[] alphabet)
    {
        var @out = new char[((@in.Length + 2) / 3) * 4];
        int rem = @in.Length % 3;
        int o = 0;
        for (int i = 0; i < @in.Length;)
        {
            int val = @in[i++] << 16;
            if (i < @in.Length) val |= @in[i++] << 8;
            if (i < @in.Length) val |= @in[i++];
            @out[o++] = alphabet[(val >> 18) & 0x3F];
            @out[o++] = alphabet[(val >> 12) & 0x3F];
            @out[o++] = alphabet[(val >> 6) & 0x3F];
            @out[o++] = alphabet[val & 0x3F];
        }
        int outLen = @out.Length;
        switch (rem)
        {
            case 1: outLen -= 2; break;
            case 2: outLen -= 1; break;
        }
        // Pad with '=' signs up to a multiple of four if requested.
        if (equalsPad)
            while (outLen < @out.Length) @out[outLen++] = '=';
        return new string(@out, 0, outLen);
    }

    /// <summary>Decodes a Freenet-alphabet Base64 string. Trailing '=' padding is accepted.</summary>
    /// <exception cref="IllegalBase64Exception">If the string is not valid Base64.</exception>
    public static byte[] Decode(string inStr) => Decode(inStr, base64Reverse);

    public static string DecodeUTF8(string inStr) => Java.Utf8.GetString(Decode(inStr));

    /// <summary>Decodes a standard ("+/") Base64 string.</summary>
    public static byte[] DecodeStandard(string inStr) => Decode(inStr, base64StandardReverse);

    private static byte[] Decode(string inStr, byte[] reverseAlphabet)
    {
        char[] @in = inStr.ToCharArray();
        int inLength = @in.Length;

        // Strip trailing equals signs.
        while (inLength > 0 && @in[inLength - 1] == '=') inLength--;

        int blocks = inLength / 4;
        int remainder = inLength & 3;
        // wholeInLen and wholeOutLen are the the length of the input and output
        // sequences respectively, not including any partial block at the end.
        int wholeInLen = blocks * 4;
        int wholeOutLen = blocks * 3;
        int outLen;
        switch (remainder)
        {
            case 1: throw new IllegalBase64Exception("illegal Base64 length");
            case 2: outLen = wholeOutLen + 1; break;
            case 3: outLen = wholeOutLen + 2; break;
            default: outLen = wholeOutLen; break;
        }
        var @out = new byte[outLen];
        int o = 0;
        int i;

        int Rev(char c)
        {
            // Java indexes a 128-entry table directly and catches ArrayIndexOutOfBoundsException.
            if (c >= reverseAlphabet.Length) throw new IllegalBase64Exception("illegal Base64 character");
            return (sbyte)reverseAlphabet[c]; // 0xFF sign-extends to -1, setting bit 7, as in Java
        }

        for (i = 0; i < wholeInLen;)
        {
            int in1 = Rev(@in[i]);
            int in2 = Rev(@in[i + 1]);
            int in3 = Rev(@in[i + 2]);
            int in4 = Rev(@in[i + 3]);
            int orValue1 = in1 | in2 | in3 | in4;
            if ((orValue1 & 0x80) != 0) throw new IllegalBase64Exception("illegal Base64 character");
            int outVal = (in1 << 18) | (in2 << 12) | (in3 << 6) | in4;
            @out[o] = (byte)(outVal >> 16);
            @out[o + 1] = (byte)(outVal >> 8);
            @out[o + 2] = (byte)outVal;
            i += 4;
            o += 3;
        }

        int orValue;
        switch (remainder)
        {
            case 2:
            {
                int in1 = Rev(@in[i]);
                int in2 = Rev(@in[i + 1]);
                orValue = in1 | in2;
                int outVal = (in1 << 18) | (in2 << 12);
                @out[o] = (byte)(outVal >> 16);
                break;
            }
            case 3:
            {
                int in1 = Rev(@in[i]);
                int in2 = Rev(@in[i + 1]);
                int in3 = Rev(@in[i + 2]);
                orValue = in1 | in2 | in3;
                int outVal = (in1 << 18) | (in2 << 12) | (in3 << 6);
                @out[o] = (byte)(outVal >> 16);
                @out[o + 1] = (byte)(outVal >> 8);
                break;
            }
            default:
                // Keep compiler happy
                orValue = 0;
                break;
        }
        if ((orValue & 0x80) != 0) throw new IllegalBase64Exception("illegal Base64 character");
        return @out;
    }
}

/// <summary>This exception is thrown if a Base64-encoded string is of an illegal length or contains an illegal character.</summary>
public class IllegalBase64Exception : Exception
{
    public IllegalBase64Exception(string descr) : base(descr) { }
}
