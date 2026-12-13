using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Freenet.Client;
using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Keys;

/// <summary>
/// A Freenet URI: KEYTYPE@ROUTINGKEY,CRYPTOKEY,EXTRA/docname/metastrings. For CHKs there is no
/// docname; for SSKs the routing key is the public key hash; for USKs the edition follows the
/// site name; KSKs only have a keyword.
/// </summary>
public class FreenetURI : IComparable<FreenetURI>
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static FreenetURI()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(FreenetURI));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(FreenetURI));
        }));
    }

    private readonly string keyType;
    private readonly string? docName;
    private readonly string[]? metaStr;
    /// <summary>For SSKs this is the public key hash, not the node routing key.</summary>
    private readonly byte[]? routingKey;
    private readonly byte[]? cryptoKey;
    private readonly byte[]? extra;
    /// <summary>For USKs.</summary>
    private readonly long suggestedEdition;
    private bool hasHashCode;
    private int hashCode;

    internal static readonly string[] VALID_KEY_TYPES = ["CHK", "SSK", "KSK", "USK"];

    public override int GetHashCode()
    {
        lock (this)
        {
            if (hasHashCode) return hashCode;
            int x = Java.StringHashCode(keyType);
            if (docName != null) x ^= Java.StringHashCode(docName);
            if (metaStr != null)
                foreach (string s in metaStr) x ^= Java.StringHashCode(s);
            if (routingKey != null) x ^= Fields.HashCode(routingKey);
            if (cryptoKey != null) x ^= Fields.HashCode(cryptoKey);
            if (extra != null) x ^= Fields.HashCode(extra);
            if (keyType == "USK") x ^= (int)suggestedEdition;
            hashCode = x;
            hasHashCode = true;
            return x;
        }
    }

    public override bool Equals(object? o)
    {
        if (ReferenceEquals(o, this)) return true;
        if (o is not FreenetURI f) return false;
        if (keyType != f.keyType) return false;
        if (keyType == "USK" && suggestedEdition != f.suggestedEdition) return false;
        if ((docName == null) ^ (f.docName == null)) return false;
        if ((metaStr == null || metaStr.Length == 0) ^ (f.metaStr == null || f.metaStr.Length == 0)) return false;
        if ((routingKey == null) ^ (f.routingKey == null)) return false;
        if ((cryptoKey == null) ^ (f.cryptoKey == null)) return false;
        if ((extra == null) ^ (f.extra == null)) return false;
        if (docName != null && docName != f.docName) return false;
        if (metaStr != null && !Java.ArraysEquals(metaStr, f.metaStr)) return false;
        if (routingKey != null && !routingKey.AsSpan().SequenceEqual(f.routingKey)) return false;
        if (cryptoKey != null && !cryptoKey.AsSpan().SequenceEqual(f.cryptoKey)) return false;
        if (extra != null && !extra.AsSpan().SequenceEqual(f.extra)) return false;
        return true;
    }

    /// <summary>Whether both have the same routing and crypto keys (false if this has neither).</summary>
    public bool EqualsKeypair(FreenetURI u2)
    {
        if (routingKey != null && cryptoKey != null)
            return routingKey.AsSpan().SequenceEqual(u2.routingKey) && cryptoKey.AsSpan().SequenceEqual(u2.cryptoKey);
        return false;
    }

    public FreenetURI Clone() => new(this);

    public FreenetURI(FreenetURI uri)
    {
        keyType = uri.keyType ?? throw new NullReferenceException();
        docName = uri.docName;
        metaStr = (string[]?)uri.metaStr?.Clone();
        routingKey = (byte[]?)uri.routingKey?.Clone();
        cryptoKey = (byte[]?)uri.cryptoKey?.Clone();
        extra = (byte[]?)uri.extra?.Clone();
        suggestedEdition = uri.suggestedEdition;
        if (logDEBUG) Logger.Debug(this, "Copied: " + this + " from " + uri, new Exception("debug"));
    }

    [Obsolete("Strings are not interned any more.")]
    public FreenetURI Intern() => this;

    public FreenetURI(string keyType, string? docName) : this(keyType, docName, (string[]?)null, null, null, null) { }

    public static readonly FreenetURI EMPTY_CHK_URI = new("CHK", null, (string[]?)null, null, null, null);

    public FreenetURI(string keyType, string? docName, byte[]? routingKey, byte[]? cryptoKey, byte[]? extra2)
        : this(keyType, docName, (string[]?)null, routingKey, cryptoKey, extra2) { }

    public FreenetURI(string keyType, string? docName, string? metaStr, byte[]? routingKey, byte[]? cryptoKey)
        : this(keyType, docName, metaStr == null ? null : new[] { metaStr }, routingKey, cryptoKey, null) { }

    public FreenetURI(string keyType, string? docName, string[]? metaStr, byte[]? routingKey, byte[]? cryptoKey, byte[]? extra2)
        : this(keyType, docName, metaStr, routingKey, cryptoKey, extra2, -1) { }

    public FreenetURI(string keyType, string? docName, string[]? metaStr, byte[]? routingKey, byte[]? cryptoKey, byte[]? extra2, long suggestedEdition)
    {
        this.keyType = keyType.JavaTrim().ToUpperInvariant();
        this.docName = docName;
        this.metaStr = metaStr;
        this.routingKey = routingKey;
        if (routingKey != null && keyType == "CHK" && routingKey.Length != 32) throw new ArgumentException("Bad URI: Routing key should be 32 bytes");
        this.cryptoKey = cryptoKey;
        if (cryptoKey != null && cryptoKey.Length != 32) throw new ArgumentException("Bad URI: Crypto key should be 32 bytes");
        extra = extra2;
        this.suggestedEdition = suggestedEdition;
        if (logDEBUG) Logger.Minor(this, "Created from components: " + this, new Exception("debug"));
    }

    // Strip http(s):// and (web+|ext+)(freenet|hyphanet|hypha): prefixes.
    protected static readonly Regex URI_PREFIX = new(@"^(https?://[^/]+/+)?(((ext|web)\+)?(freenet|hyphanet|hypha):)?", RegexOptions.CultureInvariant);

    /// <summary>Parses a URI, as typed or as copied from a browser.</summary>
    public FreenetURI(string URI) : this(URI, false) { }

    public FreenetURI(string? URI, bool noTrim)
    {
        if (URI == null) throw new MalformedURLException("No URI specified");
        if (!noTrim) URI = URI.JavaTrim();
        // Strip ?max-size, ?type etc.
        int x = URI.IndexOf('?');
        if (x > -1) URI = URI.Substring(0, x);
        if (URI.IndexOf('@') < 0 || URI.IndexOf('/') < 0)
        {
            // Encoded URL?
            try
            {
                URI = URLDecoder.Decode(URI, false);
            }
            catch (URLEncodedFormatException)
            {
                throw new MalformedURLException("Invalid URI: no @ or /, or @ or / is escaped but there are invalid escapes");
            }
        }
        URI = URI_PREFIX.Replace(URI, "", 1);
        // Decode keyType.
        int atchar = URI.IndexOf('@');
        if (atchar == -1) throw new MalformedURLException("There is no @ in that URI! (" + URI + ')');
        string _keyType = URI.Substring(0, atchar).ToUpperInvariant();
        URI = URI.Substring(atchar + 1);
        bool validKeyType = false;
        foreach (string t in VALID_KEY_TYPES)
        {
            if (_keyType == t)
            {
                validKeyType = true;
                _keyType = t;
                break;
            }
        }
        keyType = _keyType;
        if (!validKeyType) throw new MalformedURLException("Invalid key type: " + keyType);
        bool isSSK = keyType == "SSK";
        bool isUSK = keyType == "USK";
        bool isKSK = keyType == "KSK";
        // Decode metaString.
        var sv = new List<string>();
        int slash2;
        if (isKSK) URI = "/" + URI; // ensure that KSK docNames are decoded
        while ((slash2 = URI.LastIndexOf('/')) != -1)
        {
            string s;
            try
            {
                s = URLDecoder.Decode(URI.Substring(slash2 + 1), true);
            }
            catch (URLEncodedFormatException e)
            {
                throw new MalformedURLException(e.ToString(), e);
            }
            if (s != null) sv.Add(s);
            URI = URI.Substring(0, slash2);
        }
        // sv is *backwards*: the last element is the first meta-string (or the docname).
        if (sv.Count == 0 && (isUSK || isKSK)) throw new MalformedURLException("No docname for " + keyType);
        if ((isSSK || isUSK || isKSK) && sv.Count > 0)
        {
            docName = sv[^1];
            sv.RemoveAt(sv.Count - 1);
            if (isUSK)
            {
                if (sv.Count == 0) throw new MalformedURLException("No suggested edition number for USK");
                string ed = sv[^1];
                sv.RemoveAt(sv.Count - 1);
                if (!TryParseJavaLong(ed, out suggestedEdition)) throw new MalformedURLException("Invalid suggested edition: java.lang.NumberFormatException: For input string: \"" + ed + "\"");
            }
            else
            {
                suggestedEdition = -1;
            }
        }
        else
        {
            // docName not necessary, nor is it supported, for CHKs.
            docName = null;
            suggestedEdition = -1;
        }
        if (sv.Count > 0)
        {
            metaStr = new string[sv.Count];
            for (int i = 0; i < metaStr.Length; i++) metaStr[i] = sv[metaStr.Length - 1 - i];
        }
        else
        {
            metaStr = null;
        }
        if (isKSK)
        {
            routingKey = extra = cryptoKey = null;
            return;
        }
        // Strip a file extension from CHKs (e.g. ".mp3").
        if (keyType == "CHK")
        {
            int idx = URI.LastIndexOf('.');
            if (idx != -1) URI = URI.Substring(0, idx);
        }
        // URI now contains: routingKey[,cryptoKey][,metaInfo]
        List<string> st = Java.Tokenize(URI, ",");
        try
        {
            if (st.Count > 0)
            {
                routingKey = Base64.Decode(st[0]);
                if (routingKey.Length != 32 && keyType == "CHK") throw new MalformedURLException("Bad URI: Routing key should be 32 bytes long");
            }
            else
            {
                if (isUSK || (isSSK && docName != null)) throw new MalformedURLException("Bad URI: Routing key missing");
                routingKey = cryptoKey = extra = null;
                return;
            }
            if (st.Count < 2)
            {
                cryptoKey = extra = null;
                return;
            }
            // Can be null. Can be SSK/USK with only routing key, used in e.g. GetSSK.
            cryptoKey = Base64.Decode(st[1]);
            if (cryptoKey.Length != 32) throw new MalformedURLException("Bad URI: Routing key should be 32 bytes long");
            if (st.Count < 3)
            {
                extra = null;
                return;
            }
            extra = Base64.Decode(st[2]);
        }
        catch (IllegalBase64Exception e)
        {
            throw new MalformedURLException("Invalid Base64 quantity: " + e);
        }
        if (logDEBUG) Logger.Debug(this, "Created from parse: " + this + " from " + URI, new Exception("debug"));
    }

    /// <summary>Java's Long.parseLong: an optional sign then ASCII digits.</summary>
    internal static bool TryParseJavaLong(string s, out long value)
    {
        value = 0;
        if (s.Length == 0) return false;
        int start = s[0] is '-' or '+' ? 1 : 0;
        if (start == s.Length) return false;
        for (int i = start; i < s.Length; i++)
            if (s[i] < '0' || s[i] > '9') return false;
        return long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Creates a USK URI.</summary>
    public FreenetURI(byte[] pubKeyHash, byte[] cryptoKey, byte[] extra, string siteName, long suggestedEdition2)
    {
        keyType = "USK";
        routingKey = pubKeyHash;
        this.cryptoKey = cryptoKey;
        if (cryptoKey != null && cryptoKey.Length != 32) throw new ArgumentException("Bad URI: Crypto key should be 32 bytes");
        this.extra = extra;
        docName = siteName;
        suggestedEdition = suggestedEdition2;
        metaStr = null;
        if (logDEBUG) Logger.Minor(this, "Created from components (USK): " + this, new Exception("debug"));
    }

    protected FreenetURI()
    {
        keyType = null!;
    }

    [Obsolete("Use GetDocName.")]
    public string? GetGuessableKey() => GetDocName();

    public string? GetDocName() => docName;

    /// <summary>The first meta-string, or null.</summary>
    public string? GetMetaString() => metaStr == null || metaStr.Length == 0 ? null : metaStr[0];

    public string? LastMetaString() => metaStr == null || metaStr.Length == 0 ? null : metaStr[^1];

    public string[]? GetAllMetaStrings() => metaStr;

    public bool HasMetaStrings() => !(metaStr == null || metaStr.Length == 0);

    public byte[]? GetRoutingKey() => routingKey;

    public byte[]? GetCryptoKey() => cryptoKey;

    public string GetKeyType() => keyType;

    /// <summary>A copy without the last meta-string.</summary>
    public FreenetURI PopMetaString()
    {
        string[]? newMetaStr = null;
        if (metaStr != null && metaStr.Length > 1) newMetaStr = Java.ArraysCopyOf(metaStr, metaStr.Length - 1);
        return SetMetaString(newMetaStr);
    }

    /// <summary>A copy without the last i meta-strings.</summary>
    public FreenetURI DropLastMetaStrings(int i)
    {
        string[]? newMetaStr = null;
        if (metaStr != null && metaStr.Length > i) newMetaStr = Java.ArraysCopyOf(metaStr, metaStr.Length - i);
        return SetMetaString(newMetaStr);
    }

    /// <summary>A copy with an extra meta-string at the end.</summary>
    public FreenetURI PushMetaString(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string[] newMetaStr;
        if (metaStr == null)
        {
            newMetaStr = [name];
        }
        else
        {
            newMetaStr = Java.ArraysCopyOf(metaStr, metaStr.Length + 1);
            newMetaStr[metaStr.Length] = name;
        }
        return SetMetaString(newMetaStr);
    }

    /// <summary>A copy with the given meta-strings appended.</summary>
    public FreenetURI AddMetaStrings(string[]? strs)
    {
        if (strs == null) return this; // legal noop, since getMetaStrings can return null
        for (int i = 0; i < strs.Length; i++)
            if (strs[i] == null) throw new NullReferenceException("element " + i + " of " + strs.Length + " is null");
        if (metaStr == null) return SetMetaString(strs);
        string[] newMetaStr = Java.ArraysCopyOf(metaStr, metaStr.Length + strs.Length);
        Array.Copy(strs, 0, newMetaStr, metaStr.Length, strs.Length);
        return SetMetaString(newMetaStr);
    }

    public FreenetURI AddMetaStrings(IList<string> metaStrings) => AddMetaStrings(metaStrings.ToArray());

    public FreenetURI SetDocName(string? name) => new(keyType, name, metaStr, routingKey, cryptoKey, extra, suggestedEdition);

    public FreenetURI SetMetaString(string[]? newMetaStr) => new(keyType, docName, newMetaStr, routingKey, cryptoKey, extra, suggestedEdition);

    protected string? toStringCache;

    public override string ToString() => toStringCache ??= ToString(false, false)!;

    [Obsolete("Use ToASCIIString.")]
    public string ToACIIString() => ToASCIIString();

    /// <summary>The URI with a "freenet:" prefix and only ASCII characters.</summary>
    public string ToASCIIString() => ToString(true, true)!;

    public string? ToString(bool prefix, bool pureAscii)
    {
        if (keyType == null)
        {
            // Not activated or something...
            if (logMINOR) Logger.Minor(this, "Not activated?? in toString(" + prefix + "," + pureAscii + ")");
            return null;
        }
        var b = prefix ? new StringBuilder("freenet:") : new StringBuilder();
        b.Append(keyType).Append('@');
        if (keyType != "KSK")
        {
            if (routingKey != null) b.Append(Base64.Encode(routingKey));
            if (cryptoKey != null) b.Append(',').Append(Base64.Encode(cryptoKey));
            if (extra != null) b.Append(',').Append(Base64.Encode(extra));
            if (docName != null) b.Append('/');
        }
        if (docName != null) b.Append(URLEncoder.Encode(docName, "/", pureAscii));
        if (keyType == "USK") b.Append('/').Append(suggestedEdition);
        if (metaStr != null)
            foreach (string s in metaStr) b.Append('/').Append(URLEncoder.Encode(s, "/", pureAscii));
        return b.ToString();
    }

    /// <summary>The URI without its keys, for display.</summary>
    public string ToShortString()
    {
        var b = new StringBuilder();
        b.Append(keyType).Append('@');
        if (keyType != "KSK")
        {
            b.Append("...");
            if (docName != null) b.Append('/');
        }
        if (docName != null) b.Append(URLEncoder.Encode(docName, "/", false, " "));
        if (keyType == "USK") b.Append('/').Append(suggestedEdition);
        if (metaStr != null)
            foreach (string s in metaStr) b.Append('/').Append(URLEncoder.Encode(s, "/", false, " "));
        return b.ToString();
    }

    public byte[]? GetExtra() => extra;

    public List<string> ListMetaStrings() => metaStr != null ? new List<string>(metaStr) : new List<string>(0);

    internal const byte CHK = 1;
    internal const byte SSK = 2;
    internal const byte KSK = 3;
    internal const byte USK = 4;

    public static FreenetURI ReadFullBinaryKeyWithLength(IDataInput dis)
    {
        int len = dis.ReadShort();
        byte[] buf = new byte[len];
        dis.ReadFully(buf);
        if (logMINOR) Logger.Minor(typeof(FreenetURI), "Read " + len + " bytes for key");
        return FromFullBinaryKey(buf);
    }

    public static FreenetURI FromFullBinaryKey(byte[] buf) => ReadFullBinaryKey(new DataInputStream(new MemoryStream(buf)));

    /// <summary>Reads a binary key: type byte, keys and extra (CHK/SSK), docname (not CHK), meta-strings.</summary>
    public static FreenetURI ReadFullBinaryKey(IDataInput dis)
    {
        byte type = dis.ReadByte();
        string keyType = type switch
        {
            CHK => "CHK",
            SSK => "SSK",
            KSK => "KSK",
            _ => throw new MalformedURLException("Unrecognized type " + (sbyte)type),
        };
        byte[]? routingKey = null, cryptoKey = null, extra = null;
        if (type == CHK || type == SSK)
        {
            // routingKey is a hash, so is exactly 32 bytes
            routingKey = new byte[32];
            dis.ReadFully(routingKey);
            // cryptoKey is a 256 bit AES key, so likewise
            cryptoKey = new byte[32];
            dis.ReadFully(cryptoKey);
            // Number of bytes of extra depends on key type
            extra = new byte[type == CHK ? ClientCHK.EXTRA_LENGTH : ClientSSK.EXTRA_LENGTH];
            dis.ReadFully(extra);
        }
        string? docName = null;
        if (type != CHK) docName = dis.ReadUTF();
        int count = dis.ReadInt();
        string[] metaStrings = new string[count];
        for (int i = 0; i < metaStrings.Length; i++) metaStrings[i] = dis.ReadUTF();
        return new FreenetURI(keyType, docName, metaStrings, routingKey, cryptoKey, extra);
    }

    public static void WriteFullBinaryKeyWithLength(FreenetURI? uri, DataOutputStream dos)
    {
        if (uri == null) dos.WriteShort(0);
        else uri.WriteFullBinaryKeyWithLength(dos);
    }

    /// <summary>Writes the binary key with a 2-byte length (USKs cannot be written).</summary>
    public void WriteFullBinaryKeyWithLength(DataOutputStream dos)
    {
        var baos = new MemoryStream();
        var ndos = new DataOutputStream(baos);
        WriteFullBinaryKey(ndos);
        ndos.Flush();
        byte[] data = baos.ToArray();
        if (data.Length > short.MaxValue) throw new MalformedURLException("Full key too long: " + data.Length + " - " + this);
        dos.WriteShort((short)data.Length);
        if (logMINOR) Logger.Minor(this, "Written " + data.Length + " bytes");
        dos.Write(data);
    }

    private void WriteFullBinaryKey(DataOutputStream dos)
    {
        switch (keyType)
        {
            case "CHK":
                dos.WriteByte(CHK);
                break;
            case "SSK":
                dos.WriteByte(SSK);
                break;
            case "KSK":
                dos.WriteByte(KSK);
                break;
            case "USK":
                throw new MalformedURLException("Cannot write USKs as binary keys");
            default:
                throw new MalformedURLException("Cannot write key of type " + keyType + " - do not know how");
        }
        if (keyType != "KSK")
        {
            if (routingKey!.Length != 32) throw new MalformedURLException("Routing key must be of length 32");
            dos.Write(routingKey);
            if (cryptoKey!.Length != 32) throw new MalformedURLException("Crypto key must be of length 32");
            dos.Write(cryptoKey);
            if (keyType == "CHK" && extra!.Length != ClientCHK.EXTRA_LENGTH) throw new MalformedURLException("Wrong number of extra bytes for CHK");
            if (keyType == "SSK" && extra!.Length != ClientSSK.EXTRA_LENGTH) throw new MalformedURLException("Wrong number of extra bytes for SSK");
            dos.Write(extra!);
        }
        if (keyType != "CHK") dos.WriteUTF(docName!);
        if (metaStr != null)
        {
            dos.WriteInt(metaStr.Length);
            foreach (string s in metaStr) dos.WriteUTF(s);
        }
        else
        {
            dos.WriteInt(0);
        }
    }

    /// <summary>The edition of a USK (throws for other key types).</summary>
    public long GetSuggestedEdition() => keyType == "USK" ? suggestedEdition : throw new ArgumentException("Not a USK requesting suggested edition");

    /// <summary>A sanitized file name for the content: docname, edition and meta-strings joined with '-'.</summary>
    public string GetPreferredFilename()
    {
        if (logMINOR) Logger.Minor(this, "Getting preferred filename for " + this);
        var names = new List<string>();
        if (keyType is "KSK" or "SSK" or "USK")
        {
            if (logMINOR) Logger.Minor(this, "Adding docName: " + docName);
            if (docName != null)
            {
                names.Add(docName);
                if (keyType == "USK") names.Add(suggestedEdition.ToString(CultureInfo.InvariantCulture));
            }
            else if (keyType != "SSK")
            {
                throw new InvalidOperationException("No docName for key of type " + keyType);
            }
        }
        if (metaStr != null)
        {
            foreach (string s in metaStr)
            {
                if (string.IsNullOrEmpty(s))
                {
                    if (logMINOR) Logger.Minor(this, "metaString \"" + s + "\": was null or empty");
                    continue;
                }
                if (logMINOR) Logger.Minor(this, "Adding metaString \"" + s + "\"");
                names.Add(s);
            }
        }
        var @out = new StringBuilder();
        for (int i = 0; i < names.Count; i++)
        {
            string s = FileUtil.Sanitize(names[i]);
            if (logMINOR) Logger.Minor(this, "Sanitized name " + i + " = " + s);
            if (s.Length > 0)
            {
                if (@out.Length > 0) @out.Append('-');
                @out.Append(s);
            }
        }
        if (logMINOR) Logger.Minor(this, "out = " + @out);
        if (@out.Length == 0)
        {
            if (routingKey != null)
            {
                if (logMINOR) Logger.Minor(this, "Returning base64 encoded routing key");
                return Base64.Encode(routingKey);
            }
            return "unknown";
        }
        return @out.ToString();
    }

    public FreenetURI SetSuggestedEdition(long newEdition) => new(keyType, docName, metaStr, routingKey, cryptoKey, extra, newEdition);

    public FreenetURI SetKeyType(string newKeyType) => new(newKeyType, docName, metaStr, routingKey, cryptoKey, extra, suggestedEdition);

    public FreenetURI SetRoutingKey(byte[]? newRoutingKey) => new(keyType, docName, metaStr, newRoutingKey, cryptoKey, extra, suggestedEdition);

    /// <summary>Throws an InsertException if there are meta-strings: they are not supported for inserts.</summary>
    public void CheckInsertURI()
    {
        if (metaStr != null && metaStr.Length > 0) throw new InsertException(InsertException.InsertExceptionMode.META_STRINGS_NOT_SUPPORTED, this);
    }

    public static void CheckInsertURI(FreenetURI uri) => uri.CheckInsertURI();

    /// <exception cref="Freenet.Compat.URISyntaxException"/>
    public Freenet.Compat.JavaURI ToRelativeURI() => new('/' + ToString(false, false));

    /// <exception cref="Freenet.Compat.URISyntaxException"/>
    public Freenet.Compat.JavaURI ToURI(string basePath) => new(basePath + ToString(false, false));

    public bool IsSSK() => keyType == "SSK";

    public bool IsUSK() => keyType == "USK";

    public bool IsCHK() => keyType == "CHK";

    public bool IsKSK() => keyType == "KSK";

    /// <summary>The SSK of the USK's suggested edition ("sitename-edition").</summary>
    public FreenetURI SskForUSK()
    {
        if (!keyType.Equals("USK", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
        long edition = System.Math.Abs(suggestedEdition);
        if (edition == long.MinValue) edition = long.MaxValue;
        return new FreenetURI("SSK", docName + "-" + edition, metaStr, routingKey, cryptoKey, extra, 0);
    }

    private static readonly Regex docNameWithEditionPattern = new(@"^(?:.*\-([0-9]+))$", RegexOptions.CultureInvariant);

    public bool IsSSKForUSK() => keyType.Equals("SSK", StringComparison.OrdinalIgnoreCase) && docName != null && docNameWithEditionPattern.IsMatch(docName);

    /// <summary>The USK for an SSK named "sitename-edition".</summary>
    public FreenetURI UskForSSK()
    {
        if (!keyType.Equals("SSK", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
        Match matcher = docNameWithEditionPattern.Match(docName!);
        if (!matcher.Success) throw new InvalidOperationException();
        int offset = matcher.Groups[1].Index - 1;
        string siteName = docName!.Substring(0, offset);
        if (!TryParseJavaLong(docName.Substring(offset + 1), out long edition)) throw new FormatException("For input string: \"" + docName.Substring(offset + 1) + "\"");
        return new FreenetURI("USK", siteName, metaStr, routingKey, cryptoKey, extra, edition);
    }

    /// <summary>The edition of a USK, or of an SSK named "sitename-edition".</summary>
    public long GetEdition()
    {
        if (keyType.Equals("USK", StringComparison.OrdinalIgnoreCase)) return suggestedEdition;
        if (keyType.Equals("SSK", StringComparison.OrdinalIgnoreCase))
        {
            if (docName == null) throw new InvalidOperationException();
            Match matcher = docNameWithEditionPattern.Match(docName);
            if (!matcher.Success) throw new InvalidOperationException();
            string ed = docName.Substring(matcher.Groups[1].Index);
            return TryParseJavaLong(ed, out long e) ? e : throw new FormatException("For input string: \"" + ed + "\"");
        }
        throw new InvalidOperationException();
    }

    public int CompareTo(FreenetURI? o)
    {
        if (ReferenceEquals(this, o)) return 0;
        int cmp = string.CompareOrdinal(keyType, o!.keyType);
        if (cmp != 0) return cmp;
        if (routingKey != null)
        {
            cmp = Fields.CompareBytes(routingKey, o.routingKey!);
            if (cmp != 0) return cmp;
        }
        if (cryptoKey != null)
        {
            cmp = Fields.CompareBytes(cryptoKey, o.cryptoKey!);
            if (cmp != 0) return cmp;
        }
        if (docName == null && o.docName != null) return -1;
        if (docName != null && o.docName == null) return 1;
        if (docName != null && o.docName != null)
        {
            cmp = string.CompareOrdinal(docName, o.docName);
            if (cmp != 0) return cmp;
        }
        if (extra != null)
        {
            cmp = Fields.CompareBytes(extra, o.extra!);
            if (cmp != 0) return cmp;
        }
        if (metaStr != null && o.metaStr == null) return 1;
        if (metaStr == null && o.metaStr != null) return -1;
        if (metaStr != null && o.metaStr != null)
        {
            if (metaStr.Length > o.metaStr.Length) return 1;
            if (metaStr.Length < o.metaStr.Length) return -1;
            for (int i = 0; i < metaStr.Length; i++)
            {
                cmp = string.CompareOrdinal(metaStr[i], o.metaStr[i]);
                if (cmp != 0) return cmp;
            }
        }
        if (suggestedEdition > o.suggestedEdition) return 1;
        if (suggestedEdition < o.suggestedEdition) return -1;
        return 0;
    }

    /// <summary>The request URI for an insert URI (SSKs and USKs derive the public key; CHKs and KSKs are the same).</summary>
    public FreenetURI DeriveRequestURIFromInsertURI()
    {
        FreenetURI originalURI = this;
        if (originalURI.IsCHK()) return originalURI;
        if (originalURI.IsSSK() || originalURI.IsUSK())
        {
            FreenetURI newURI = originalURI;
            if (originalURI.IsUSK()) newURI = newURI.SskForUSK();
            InsertableClientSSK issk = InsertableClientSSK.Create(newURI);
            newURI = issk.GetURI();
            if (originalURI.IsUSK())
            {
                newURI = newURI.UskForSSK();
                newURI = newURI.SetSuggestedEdition(originalURI.GetSuggestedEdition());
            }
            // docName will be preserved; any meta-strings will be preserved.
            return newURI;
        }
        if (originalURI.IsKSK()) return originalURI;
        throw new ArgumentException("Not implemented yet for this key type: " + GetKeyType());
    }

    public static readonly IComparer<FreenetURI> FAST_COMPARATOR = Comparer<FreenetURI>.Create((uri0, uri1) =>
    {
        int hash0 = uri0.GetHashCode();
        int hash1 = uri1.GetHashCode();
        if (hash0 > hash1) return 1;
        if (hash1 > hash0) return -1;
        return uri0.CompareTo(uri1);
    });

    public static FreenetURI GenerateRandomCHK(JavaRandom rand)
    {
        byte[] rkey = new byte[32];
        rand.NextBytes(rkey);
        byte[] ckey = new byte[32];
        rand.NextBytes(ckey);
        byte[] extra = ClientCHK.GetExtra(Key.ALGO_AES_CTR_256_SHA256, -1, false);
        return new FreenetURI("CHK", null, rkey, ckey, extra);
    }
}
