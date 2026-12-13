using Freenet.Compat;
using Freenet.Keys;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Filter;

public enum FilterOperation
{
    READ,
    WRITE,
    BOTH,
}

/// <summary>Thrown by URI processing when a URI must be replaced by a comment.</summary>
public class CommentException : Exception
{
    public CommentException(string msg) : base(msg) { }
}

/// <summary>Callback for URIs found while filtering (prefetch / web-pushing).</summary>
public interface IFoundURICallback
{
    /// <summary>Called when a Freenet URI is found.</summary>
    void FoundURI(FreenetURI uri);

    /// <summary>Called when a Freenet URI is found. inline: the URI is an inline image etc.</summary>
    void FoundURI(FreenetURI uri, bool inline);

    /// <summary>Called when some text is found (e.g. the contents of a title tag).</summary>
    void OnText(string text, string type, JavaURI baseURI);

    /// <summary>Called when the page has been completely filtered.</summary>
    void OnFinishedPage();
}

/// <summary>Processes URIs in filtered content (port of freenet.client.filter.URIProcessor).</summary>
public interface IURIProcessor
{
    /// <exception cref="CommentException"/>
    string? ProcessURI(string u, string? overrideType, bool noRelative, bool inline);

    /// <exception cref="URISyntaxException"/>
    string MakeURIAbsolute(string uri);
}

/// <summary>Replaces tags while filtering HTML (port of freenet.client.filter.TagReplacerCallback).</summary>
public interface ITagReplacerCallback
{
    /// <returns>The replacement for the tag, or null to leave it.</returns>
    string? ProcessTag(HTMLFilter.ParsedTag pt, IURIProcessor uriProcessor);
}

/// <summary>Links that are not filtered (port of freenet.client.filter.LinkFilterExceptionProvider).</summary>
public interface ILinkFilterExceptionProvider
{
    bool IsLinkExcepted(JavaURI link);
}

/// <summary>Callback used by the content filters to process links and forms (port of freenet.client.filter.FilterCallback).</summary>
public interface IFilterCallback
{
    /// <exception cref="CommentException"/>
    string? ProcessURI(string uri, string? overrideType);

    /// <exception cref="CommentException"/>
    string? ProcessURI(string uri, string? overrideType, bool noRelative, bool inline);

    /// <summary>Process a URI, prefixing forceSchemeHostAndPort if the result has no host.</summary>
    /// <exception cref="CommentException"/>
    string? ProcessURI(string uri, string? overrideType, string? forceSchemeHostAndPort, bool inline);

    /// <summary>Should be called when we hit a base href; returns the sanitized base href or null.</summary>
    string? OnBaseHref(string baseHref);

    /// <summary>Called when some text is found.</summary>
    void OnText(string s, string type);

    /// <summary>Process a form on the page. Returns the action URI, or null to delete the form.</summary>
    /// <exception cref="CommentException"/>
    string? ProcessForm(string? method, string? action);

    /// <summary>Processes a tag. Returns a replacement, or null for no change.</summary>
    string? ProcessTag(HTMLFilter.ParsedTag pt);

    /// <summary>Called when filtering has finished.</summary>
    void OnFinished();
}

/// <summary>A FilterCallback that does nothing (port of freenet.client.filter.NullFilterCallback).</summary>
public class NullFilterCallback : IFilterCallback
{
    public string? ProcessURI(string uri, string? overrideType) => null;

    public string? OnBaseHref(string baseHref) => null;

    public void OnText(string s, string type)
    {
    }

    public string? ProcessForm(string? method, string? action) => null;

    public string? ProcessURI(string uri, string? overrideType, bool noRelative, bool inline) => null;

    public string? ProcessURI(string uri, string? overrideType, string? forceSchemeHostAndPort, bool inline) => null;

    public string? ProcessTag(HTMLFilter.ParsedTag pt) => null;

    public void OnFinished()
    {
    }
}

/// <summary>Data filter for a specific MIME type (port of freenet.client.filter.ContentDataFilter).</summary>
public interface IContentDataFilter
{
    /// <summary>Filter data for reading (assuming we are going to read the data from Freenet).</summary>
    /// <exception cref="DataFilterException"/>
    /// <exception cref="IOException"/>
    void ReadFilter(Stream input, Stream output, string? charset, IDictionary<string, string>? otherParams, string? schemeHostAndPort, IFilterCallback? cb);
}

/// <summary>Detects the charset of content (port of freenet.client.filter.CharsetExtractor).</summary>
public interface ICharsetExtractor
{
    /// <exception cref="DataFilterException"/>
    string? GetCharset(byte[] input, int length, string parseCharset);

    /// <exception cref="DataFilterException"/>
    BOMDetection? GetCharsetByBOM(byte[] input, int length);

    int GetCharsetBufferSize();
}

public class BOMDetection
{
    internal readonly string charset;
    internal readonly bool mustHaveCharset;

    internal BOMDetection(string charset, bool mustHaveCharset)
    {
        this.charset = charset;
        this.mustHaveCharset = mustHaveCharset;
    }
}

/// <summary>A codec packet (port of freenet.client.filter.CodecPacket).</summary>
public class CodecPacket
{
    protected internal byte[] payload;

    internal CodecPacket(byte[] payload) => this.payload = payload;

    public virtual byte[] ToArray() => payload;

    public override int GetHashCode()
    {
        // Arrays.hashCode
        int result = 1;
        foreach (byte b in payload) result = 31 * result + (sbyte)b;
        return 31 + result;
    }

    public override bool Equals(object? obj) => ReferenceEquals(this, obj) || (obj is CodecPacket other && payload.AsSpan().SequenceEqual(other.payload));
}

/// <summary>Port of freenet.client.filter.CodecPacketFilter.</summary>
public interface ICodecPacketFilter
{
    /// <exception cref="IOException"/>
    CodecPacket? Parse(CodecPacket packet);
}

/// <summary>A MIME type and its filtering properties (port of freenet.client.filter.FilterMIMEType).</summary>
public class FilterMIMEType
{
    public readonly string primaryMimeType;
    public readonly string[]? alternateMimeTypes;
    public readonly string? primaryExtension;
    public readonly string[]? alternateExtensions;
    /// <summary>Is the data safe to read as-is? This is true for text/plain.</summary>
    public readonly bool safeToRead;
    /// <summary>Is the data safe to write as-is?</summary>
    public readonly bool safeToWrite;
    /// <summary>Filter to sanitize the data when reading, or null.</summary>
    public readonly IContentDataFilter? readFilter;
    public readonly bool dangerousLinks;
    public readonly bool dangerousInlines;
    public readonly bool dangerousScripting;
    public readonly bool dangerousReadMetadata;
    public readonly bool dangerousWriteMetadata;
    public readonly bool dangerousToWriteEvenWithFilter;
    public readonly string? readDescription;
    /// <summary>If true, the type takes a charset parameter.</summary>
    public readonly bool takesACharset;
    /// <summary>Default charset; if null, we must detect it.</summary>
    public readonly string? defaultCharset;
    public readonly ICharsetExtractor? charsetExtractor;
    public readonly bool useMaybeCharset;

    internal FilterMIMEType(string type, string? ext, string[]? extraTypes, string[]? extraExts, bool safeToRead, bool safeToWrite, IContentDataFilter? readFilter,
        bool dangerousLinks, bool dangerousInlines, bool dangerousScripting, bool dangerousReadMetadata, bool dangerousWriteMetadata, bool dangerousToWriteEvenWithFilter,
        string? readDescription, bool takesACharset, string? defaultCharset, ICharsetExtractor? charsetExtractor, bool useMaybeCharset)
    {
        primaryMimeType = type;
        primaryExtension = ext;
        alternateMimeTypes = extraTypes;
        alternateExtensions = extraExts;
        this.safeToRead = safeToRead;
        this.safeToWrite = safeToWrite;
        this.readFilter = readFilter;
        this.dangerousLinks = dangerousLinks;
        this.dangerousInlines = dangerousInlines;
        this.dangerousScripting = dangerousScripting;
        this.dangerousReadMetadata = dangerousReadMetadata;
        this.dangerousWriteMetadata = dangerousWriteMetadata;
        this.dangerousToWriteEvenWithFilter = dangerousToWriteEvenWithFilter;
        this.readDescription = readDescription;
        this.takesACharset = takesACharset;
        this.defaultCharset = defaultCharset;
        this.charsetExtractor = charsetExtractor;
        this.useMaybeCharset = useMaybeCharset;
    }

    /// <exception cref="KnownUnsafeContentTypeException"/>
    public void ThrowUnsafeContentTypeException() => throw new KnownUnsafeContentTypeException(this);
}

/// <summary>A charset that the JVM (here: .NET) does not know.</summary>
public class UnknownCharsetException : DataFilterException
{
    public readonly string charset;

    private UnknownCharsetException(string warning, string warning2, string @string, string charset) : base(warning, warning2, @string) => this.charset = charset;

    public static UnknownCharsetException Create(Exception e, string charset)
    {
        string explTitle = L10nDF("unknownCharsetTitle");
        string expl = L10nDF("unknownCharset");
        string warning = NodeL10n.GetBase().GetString("ContentDataFilter.warningUnknownCharsetTitle", "charset", charset);
        return new UnknownCharsetException(warning, warning, explTitle + " " + expl, charset);
    }

    private static string L10nDF(string key) => NodeL10n.GetBase().GetString("ContentDataFilter." + key);
}

public class UnsupportedCharsetInFilterException : UnsafeContentTypeException
{
    internal readonly string charset;

    public UnsupportedCharsetInFilterException(string @string) => charset = @string;

    public override string Message => L10n("explanation");

    public override string GetHTMLEncodedTitle() => L10n("title", "charset", charset);

    public override string GetRawTitle() => L10n("title", "charset", charset);

    public string L10n(string message) => NodeL10n.GetBase().GetString("UnsupportedCharsetInFilterException." + message);

    public string L10n(string message, string key, string value) => NodeL10n.GetBase().GetString("UnsupportedCharsetInFilterException." + message, key, value);
}

public class UndetectableCharsetException : UnsafeContentTypeException
{
    internal readonly string charset;

    public UndetectableCharsetException(string @string) => charset = @string;

    public override string Message => L10n("explanation");

    public override string GetHTMLEncodedTitle() => L10n("title", "charset", charset);

    public override string GetRawTitle() => L10n("title", "charset", charset);

    public string L10n(string message) => NodeL10n.GetBase().GetString("UndetectableCharsetException." + message);

    public string L10n(string message, string key, string value) => NodeL10n.GetBase().GetString("UndetectableCharsetException." + message, key, value);
}

public class UnknownContentTypeException : UnsafeContentTypeException
{
    internal readonly string type;
    internal readonly string encodedType;

    public UnknownContentTypeException(string typeName)
    {
        type = typeName;
        encodedType = HTMLEncoder.Encode(type);
    }

    public string GetType_() => type;

    public override string GetHTMLEncodedTitle() => L10n("title", "type", encodedType);

    public override string GetRawTitle() => L10n("title", "type", type);

    public override string Message => L10n("explanation", "type", type);

    private static string L10n(string key, string pattern, string value) => NodeL10n.GetBase().GetString("UnknownContentTypeException." + key, pattern, value);

    public override FetchException.FetchExceptionMode GetFetchErrorCode() => FetchException.FetchExceptionMode.CONTENT_VALIDATION_UNKNOWN_MIME;
}

public class KnownUnsafeContentTypeException : UnsafeContentTypeException
{
    internal readonly FilterMIMEType type;

    public KnownUnsafeContentTypeException(FilterMIMEType type) => this.type = type;

    public override string Message => L10n("knownUnsafe") + L10n("noFilter");

    public override List<string>? Details()
    {
        var details = new List<string>();
        if (type.dangerousInlines) details.Add(L10n("dangerousInlinesLabel") + L10n("dangerousInlines"));
        if (type.dangerousLinks) details.Add(L10n("dangerousLinksLabel") + L10n("dangerousLinks"));
        if (type.dangerousScripting) details.Add(L10n("dangerousScriptsLabel") + L10n("dangerousScripts"));
        if (type.dangerousScripting) details.Add(L10n("dangerousMetadataLabel") + L10n("dangerousMetadata"));
        return details;
    }

    public override string GetHTMLEncodedTitle() => L10n("title", "type", HTMLEncoder.Encode(type.primaryMimeType));

    public override string GetRawTitle() => L10n("title", "type", type.primaryMimeType);

    private static string L10n(string key) => NodeL10n.GetBase().GetString("KnownUnsafeContentTypeException." + key);

    private static string L10n(string key, string pattern, string value) => NodeL10n.GetBase().GetString("KnownUnsafeContentTypeException." + key, pattern, value);

    public override FetchException.FetchExceptionMode GetFetchErrorCode() => FetchException.FetchExceptionMode.CONTENT_VALIDATION_BAD_MIME;
}

