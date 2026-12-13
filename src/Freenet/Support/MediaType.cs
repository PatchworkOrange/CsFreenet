using System.Text;
using Freenet.Client;
using Freenet.Compat;

namespace Freenet.Support;

/// <summary>
/// A media type denotes the content type of a document. A media type consists of a type, a
/// subtype, and an arbitrary number of parameters. Immutable: the setters return new instances.
/// Converted from freenet.support.MediaType.
/// </summary>
public class MediaType
{
    private readonly string type;
    private readonly string subtype;
    // LinkedHashMap: keeps insertion order for toString().
    private readonly OrderedDictionary<string, string> parameters = new();

    /// <summary>Creates a new media type by parsing the given string.</summary>
    /// <exception cref="ArgumentNullException">If mediaType is null.</exception>
    /// <exception cref="MalformedURLException">If mediaType is incorrectly formatted.</exception>
    public MediaType(string mediaType)
    {
        if (mediaType == null) throw new ArgumentNullException(nameof(mediaType), "contentType must not be null");
        if (!DefaultMIMETypes.IsPlausibleMIMEType(mediaType)) throw new MalformedURLException("Doesn't look like a MIME type");
        int slash = mediaType.IndexOf('/');
        if (slash == -1) throw new MalformedURLException("mediaType does not contain ‘/’!");
        type = mediaType.Substring(0, slash);
        int semicolon = mediaType.IndexOf(';');
        if (semicolon == -1)
        {
            subtype = mediaType.Substring(slash + 1);
            return;
        }
        subtype = mediaType.Substring(slash + 1, semicolon - slash - 1).JavaTrim();
        string[] parameterArray = mediaType.Substring(semicolon + 1).JavaSplit(';');
        foreach (string parameter in parameterArray)
        {
            int equals = parameter.IndexOf('=');
            if (equals == -1) throw new MalformedURLException($"Illegal parameter: “{parameter}”");
            string name = parameter.Substring(0, equals).JavaTrim().ToLowerInvariant();
            string value = parameter.Substring(equals + 1).JavaTrim();
            if (value.StartsWith('"') && value.EndsWith('"'))
            {
                // Java's substring(1, 0) throws for a lone quote; Substring does the same here.
                value = value.Substring(1, value.Length - 2).JavaTrim();
            }
            parameters[name] = value;
        }
    }

    /// <summary>Creates a new media type. Parameters are name/value pairs.</summary>
    /// <exception cref="ArgumentException">If an odd number of parameter strings is given.</exception>
    public MediaType(string type, string subtype, params string[] parameters)
    {
        if ((parameters.Length & 1) != 0) throw new ArgumentException("Invalid number of parameters given!");
        this.type = type;
        this.subtype = subtype;
        for (int index = 0; index < parameters.Length; index += 2) this.parameters[parameters[index]] = parameters[index + 1];
    }

    /// <summary>Creates a new media type with the given parameters.</summary>
    public MediaType(string type, string subtype, IEnumerable<KeyValuePair<string, string>> parameters)
    {
        this.type = type;
        this.subtype = subtype;
        foreach (var kv in parameters) this.parameters[kv.Key] = kv.Value;
    }

    /// <summary>The top-level type of this media type (Java's getType(), renamed to avoid object.GetType()).</summary>
    public string Type => type;

    /// <summary>Returns the top-level type of this media type (Java's getType()).</summary>
    public string GetTopLevelType() => type;

    public MediaType SetType(string type) => new(type, subtype, parameters);

    public string GetSubtype() => subtype;

    public MediaType SetSubtype(string subtype) => new(type, subtype, parameters);

    /// <summary>Returns the value of the parameter with the given name (case-insensitive), or null.</summary>
    public string GetParameter(string name) => parameters.TryGetValue(name.ToLowerInvariant(), out var v) ? v : null;

    /// <summary>Returns a new media type with the parameter set (or removed, if value is null).</summary>
    public MediaType SetParameter(string name, string value)
    {
        var newMediaType = new MediaType(type, subtype, parameters);
        if (value == null) newMediaType.parameters.Remove(name.ToLowerInvariant());
        else newMediaType.parameters[name.ToLowerInvariant()] = value;
        return newMediaType;
    }

    public MediaType RemoveParameter(string name)
    {
        if (!parameters.ContainsKey(name.ToLowerInvariant())) return this;
        var newMediaType = new MediaType(type, subtype, parameters);
        newMediaType.parameters.Remove(name.ToLowerInvariant());
        return newMediaType;
    }

    /// <summary>Formats as type/subtype; name="value"; ...</summary>
    public override string ToString()
    {
        var mediaType = new StringBuilder();
        mediaType.Append(type).Append('/').Append(subtype);
        foreach (var parameter in parameters)
        {
            if (parameter.Value == null) continue;
            mediaType.Append("; ").Append(parameter.Key).Append("=\"").Append(parameter.Value).Append('"');
        }
        return mediaType.ToString();
    }

    /// <summary>Get the charset parameter, or null if it is not present or the type cannot be parsed.</summary>
    public static string GetCharsetRobust(string expectedMimeType)
    {
        try
        {
            if (expectedMimeType == null) return null;
            var t = new MediaType(expectedMimeType);
            return t.GetParameter("charset");
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string GetCharsetRobustOrUTF(string expectedMimeType) => GetCharsetRobust(expectedMimeType) ?? "UTF-8";

    /// <returns>A copy of the parameters, in insertion order.</returns>
    public OrderedDictionary<string, string> GetParameters() => new(parameters);

    /// <returns>type/subtype without parameters.</returns>
    public string GetPlainType() => type + '/' + subtype;
}
