using System.Text;
using Freenet.Compat;

namespace Freenet.Support;

/// <summary>Encodes URLs, Freenet-style (a stricter, UTF-8 based percent-encoding). Converted from freenet.support.URLEncoder.</summary>
public static class URLEncoder
{
    // Moved here from FProxy by amphibian
    internal const string safeURLCharacters = "*-_./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghijklmnopqrstuvwxyz";

    public static string GetSafeURLCharacters() => safeURLCharacters;

    /// <summary>Encode a string for inclusion in a URI.</summary>
    /// <param name="URL">String to encode.</param>
    /// <param name="force">List of characters (in the form of a string) which must be encoded as well as the built-in.</param>
    /// <param name="ascii">If true, encode all foreign letters, if false, leave them as is.</param>
    public static string Encode(string URL, string force, bool ascii) => Encode(URL, force, ascii, "");

    /// <summary>Encode a string for inclusion in a URI.</summary>
    /// <param name="extraSafeChars">Additional characters that do not need to be encoded.</param>
    public static string Encode(string URL, string force, bool ascii, string extraSafeChars)
    {
        var enc = new StringBuilder(URL.Length);
        for (int i = 0; i < URL.Length; ++i)
        {
            char c = URL[i];
            if ((safeURLCharacters.IndexOf(c) >= 0
                 || (!ascii && c >= 128 && Java.IsDefined(c) && !Java.IsISOControl(c) && !Java.IsSpaceChar(c))
                 || extraSafeChars.IndexOf(c) >= 0)
                && (force == null || force.IndexOf(c) < 0))
            {
                enc.Append(c);
            }
            else
            {
                foreach (byte b in Java.CharToUtf8(c))
                {
                    int x = b;
                    enc.Append(x < 16 ? "%0" : "%");
                    enc.Append(Java.IntToHexString(x));
                }
            }
        }
        return enc.ToString();
    }

    /// <summary>Encode a string for inclusion in a URI.</summary>
    public static string Encode(string s, bool ascii) => Encode(s, null, ascii);
}

/// <summary>
/// The class contains a utility method for converting from a MIME format called
/// "x-www-form-urlencoded" to a String. Converted from freenet.support.URLDecoder.
/// </summary>
public static class URLDecoder
{
    /// <summary>Translates a string out of x-www-form-urlencoded format (but '+' is NOT decoded to a space).</summary>
    /// <param name="s">String to be translated.</param>
    /// <param name="tolerant">If true, be tolerant of bogus escapes; bogus escapes are treated as just plain characters. Not recommended; a hack to allow users to paste in URLs containing %'s.</param>
    /// <exception cref="URLEncodedFormatException">If the string is not validly encoded.</exception>
    public static string Decode(string s, bool tolerant)
    {
        if (s.Length == 0) return "";
        int len = s.Length;
        var decodedBytes = new MemoryStream();
        bool hasDecodedSomething = false;

        for (int i = 0; i < len; i++)
        {
            char c = s[i];
            if (c == '%')
            {
                if (i >= len - 2) throw new URLEncodedFormatException(s);
                string hexval = new string(new[] { s[++i], s[++i] });
                try
                {
                    long read = Fields.HexToLong(hexval);
                    if (read == 0) throw new URLEncodedFormatException("Can't encode" + " 00");
                    decodedBytes.WriteByte((byte)read);
                    hasDecodedSomething = true;
                }
                catch (FormatException)
                {
                    // Not encoded?
                    if (tolerant && !hasDecodedSomething)
                    {
                        byte[] buf = Java.GetUtf8Bytes('%' + hexval);
                        decodedBytes.Write(buf, 0, buf.Length);
                        continue;
                    }
                    throw new URLEncodedFormatException("Not a two character hex % escape: " + hexval + " in " + s);
                }
            }
            else
            {
                byte[] encoded = Java.CharToUtf8(c);
                decodedBytes.Write(encoded, 0, encoded.Length);
            }
        }
        return Java.Utf8.GetString(decodedBytes.ToArray());
    }
}

/// <summary>Converted from freenet.support.URLEncodedFormatException.</summary>
public class URLEncodedFormatException : Exception
{
    internal URLEncodedFormatException() { }
    internal URLEncodedFormatException(string s) : base(s) { }
}
