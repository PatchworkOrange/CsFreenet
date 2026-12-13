using System.Text;
using Freenet.Compat;

namespace Freenet.Support;

/// <summary>Encodes characters that should have been encoded in a URI (port of freenet.support.URIPreEncoder).</summary>
public static class URIPreEncoder
{
    /// <summary>'%' is included so already-encoded text is untouched; '#' allows anchors.</summary>
    public const string allowedChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-!.~'()*,;:$&+=?/@%#";

    public static string Encode(string s)
    {
        var output = new StringBuilder(s.Length * 2);
        foreach (char c in s)
        {
            if (allowedChars.IndexOf(c) >= 0) output.Append(c);
            else
            {
                // Each char separately, as fred does (an unpaired surrogate half encodes as '?').
                foreach (byte u in JavaURI.JavaUtf8(c.ToString()))
                {
                    output.Append('%');
                    output.Append(u.ToString("x2"));
                }
            }
        }
        return output.ToString();
    }

    /// <summary>Create a URI from a string which may contain characters that should have been encoded.</summary>
    /// <exception cref="URISyntaxException"/>
    public static JavaURI EncodeURI(string s) => new(Encode(s));
}
