using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Freenet.Support;

/// <summary>
/// A node of an HTML document tree, used to build the web interface. Name "#" is a text node
/// (content is HTML-encoded), "%" is raw HTML. Converted from freenet.support.HTMLNode.
/// Attributes are emitted in insertion order (Java emitted them in HashMap order).
/// </summary>
public class HTMLNode
{
    private static readonly Regex namePattern = new("^[" + XMLCharacterClasses.NAME + "]*$", RegexOptions.CultureInvariant);
    private static readonly Regex simpleNamePattern = new("^[A-Za-z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);

    public static readonly HTMLNode STRONG = new HTMLNode("strong").SetReadOnly();

    protected readonly string name;
    private bool readOnly;
    private string content;
    private readonly Dictionary<string, string> attributes = new();
    protected internal readonly List<HTMLNode> children = new();

    public HTMLNode SetReadOnly()
    {
        readOnly = true;
        return this;
    }

    public HTMLNode(string name) : this(name, (string)null) { }

    private static readonly HashSet<string> EmptyTag = new() { "area", "base", "br", "col", "hr", "img", "input", "link", "meta", "param" };
    private static readonly HashSet<string> OpenTags = new() { "body", "div", "form", "head", "html", "input", "ol", "script", "table", "td", "tr", "ul" };
    private static readonly HashSet<string> CloseTags = new() { "h1", "h2", "h3", "h4", "h5", "h6", "li", "link", "meta", "noscript", "option", "title" };

    private static bool IsEmptyElement(string name) => EmptyTag.Contains(name);

    internal static bool NewlineOpen(string name) => OpenTags.Contains(name);

    private static bool NewlineClose(string name) => NewlineOpen(name) || CloseTags.Contains(name);

    private static string OpenSuffix(string name) => IsEmptyElement(name) ? " />" : ">";

    private static string CloseTag(string name) => IsEmptyElement(name) ? "" : "</" + name + ">";

    private static string IndentString(int indentDepth) => new('\t', indentDepth + 1);

    public HTMLNode(string name, string content) : this(name, (string[])null, (string[])null, content) { }

    public HTMLNode(string name, string attributeName, string attributeValue) : this(name, attributeName, attributeValue, null) { }

    public HTMLNode(string name, string attributeName, string attributeValue, string content)
        : this(name, new[] { attributeName }, new[] { attributeValue }, content) { }

    public HTMLNode(string name, string[] attributeNames, string[] attributeValues) : this(name, attributeNames, attributeValues, null) { }

    protected HTMLNode(HTMLNode node, bool clearReadOnly)
    {
        foreach (var kv in node.attributes) attributes[kv.Key] = kv.Value;
        children.AddRange(node.children);
        content = node.content;
        name = node.name;
        readOnly = !clearReadOnly && node.readOnly;
    }

    /// <summary>Shallow copy (children are shared), not read-only.</summary>
    public virtual HTMLNode Clone() => new(this, true);

    protected bool CheckNamePattern(string str)
    {
        if (str.Length == 0) return false;
        // Workaround buggy java regexes, also speed up a bit.
        char c = str[0];
        if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
        {
            bool simpleMatch = true;
            for (int i = 1; i < str.Length; i++)
            {
                c = str[i];
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')))
                {
                    simpleMatch = false;
                    break;
                }
            }
            if (simpleMatch) return true;
        }
        return simpleNamePattern.IsMatch(str) || namePattern.IsMatch(str);
    }

    public HTMLNode(string name, string[] attributeNames, string[] attributeValues, string content)
    {
        if (name == null || (name != "#" && name != "%" && !CheckNamePattern(name)))
            throw new ArgumentException("element name is not legal");
        if (attributeNames != null && attributeValues != null)
        {
            if (attributeNames.Length != attributeValues.Length)
                throw new ArgumentException("attribute names and values differ in length");
            for (int i = 0; i < attributeNames.Length; i++)
            {
                if (attributeNames[i] == null || !CheckNamePattern(attributeNames[i]))
                    throw new ArgumentException("attributeName is not legal");
                AddAttribute(attributeNames[i], attributeValues[i]);
            }
        }
        this.name = name.ToLower(CultureInfo.InvariantCulture);
        if (content != null && name != "#" && name != "%")
        {
            AddChild(new HTMLNode("#", content));
            this.content = null;
        }
        else
        {
            this.content = content;
        }
    }

    /// <returns>The content of this node (only set for "#" and "%" nodes).</returns>
    public string GetContent() => content;

    public void AddAttribute(string attributeName, string attributeValue)
    {
        if (readOnly) throw new ArgumentException("Read only");
        if (attributeName == null) throw new ArgumentException("Cannot add an attribute with a null name");
        if (attributeValue == null) throw new ArgumentException("Cannot add an attribute with a null value");
        attributes[attributeName] = attributeValue;
    }

    public IReadOnlyDictionary<string, string> GetAttributes() => attributes;

    public string GetAttribute(string attributeName) => attributes.TryGetValue(attributeName, out var v) ? v : null;

    public HTMLNode AddChild(HTMLNode childNode)
    {
        if (readOnly) throw new ArgumentException("Read only");
        if (childNode == null) throw new NullReferenceException();
        // since an efficient algorithm to check the loop presence is not present, at least it checks if we are trying to add the node itself as a child
        if (childNode == this) throw new ArgumentException("A HTMLNode cannot be child of himself");
        if (children.Contains(childNode)) throw new ArgumentException("Cannot add twice the same HTMLNode as child");
        children.Add(childNode);
        return childNode;
    }

    public void AddChildren(HTMLNode[] childNodes) => AddChildren((IEnumerable<HTMLNode>)childNodes);

    public void AddChildren(IEnumerable<HTMLNode> childNodes)
    {
        if (readOnly) throw new ArgumentException("Read only");
        foreach (var childNode in childNodes) AddChild(childNode);
    }

    public HTMLNode AddChild(string nodeName) => AddChild(nodeName, (string)null);

    public HTMLNode AddChild(string nodeName, string content) => AddChild(nodeName, (string[])null, (string[])null, content);

    public HTMLNode AddChild(string nodeName, string attributeName, string attributeValue) => AddChild(nodeName, attributeName, attributeValue, null);

    public HTMLNode AddChild(string nodeName, string attributeName, string attributeValue, string content) =>
        AddChild(nodeName, new[] { attributeName }, new[] { attributeValue }, content);

    public HTMLNode AddChild(string nodeName, string[] attributeNames, string[] attributeValues) => AddChild(nodeName, attributeNames, attributeValues, null);

    public HTMLNode AddChild(string nodeName, string[] attributeNames, string[] attributeValues, string content) =>
        AddChild(new HTMLNode(nodeName, attributeNames, attributeValues, content));

    /// <summary>Returns the name of the first "real" tag found in the hierarchy below this node.</summary>
    public string GetFirstTag()
    {
        if (name != "#") return name;
        foreach (var childNode in children)
        {
            string tag = childNode.GetFirstTag();
            if (tag != null) return tag;
        }
        return null;
    }

    public string Generate() => Generate(new StringBuilder()).ToString();

    public virtual StringBuilder Generate(StringBuilder tagBuffer) => Generate(tagBuffer, 0);

    public StringBuilder Generate(StringBuilder tagBuffer, int indentDepth)
    {
        if (name == "#")
        {
            if (content != null)
            {
                HTMLEncoder.EncodeToBuffer(content, tagBuffer);
                return tagBuffer;
            }
            // Recurse.
            foreach (var childNode in children) childNode.Generate(tagBuffer);
            return tagBuffer;
        }
        // Perhaps this should be something else, but since I don't know if '#' was not just arbitrary chosen, I'll just pick '%'
        // This allows non-encoded text to be appended to the tag buffer
        if (name == "%")
        {
            tagBuffer.Append(content);
            return tagBuffer;
        }
        tagBuffer.Append('<').Append(name);
        foreach (var attributeEntry in attributes)
        {
            tagBuffer.Append(' ');
            HTMLEncoder.EncodeToBuffer(attributeEntry.Key, tagBuffer);
            tagBuffer.Append("=\"");
            HTMLEncoder.EncodeToBuffer(attributeEntry.Value, tagBuffer);
            tagBuffer.Append('"');
        }
        tagBuffer.Append(OpenSuffix(name));
        if (children.Count == 0)
        {
            if (content != null) HTMLEncoder.EncodeToBuffer(content, tagBuffer);
        }
        else
        {
            if (NewlineOpen(name))
            {
                tagBuffer.Append('\n');
                tagBuffer.Append(IndentString(indentDepth + 1));
            }
            foreach (var childNode in children) childNode.Generate(tagBuffer, indentDepth + 1);
        }
        if (NewlineOpen(name))
        {
            tagBuffer.Append('\n');
            tagBuffer.Append(IndentString(indentDepth));
        }
        tagBuffer.Append(CloseTag(name));
        if (NewlineClose(name))
        {
            tagBuffer.Append('\n');
            tagBuffer.Append(IndentString(indentDepth));
        }
        return tagBuffer;
    }

    public string GenerateChildren()
    {
        if (content != null) return content;
        var tagBuffer = new StringBuilder();
        foreach (var childNode in children) childNode.Generate(tagBuffer);
        return tagBuffer.ToString();
    }

    public void SetContent(string newContent)
    {
        if (readOnly) throw new ArgumentException("Read only");
        content = newContent;
    }

    public List<HTMLNode> GetChildren() => children;

    /// <summary>Special HTML node for the DOCTYPE declaration. This node differs from a normal HTML node in that it has no closing tag.</summary>
    public class HTMLDoctype : HTMLNode
    {
        private readonly string systemUri;

        public HTMLDoctype(string doctype, string systemUri) : base(doctype)
        {
            this.systemUri = systemUri;
        }

        public override StringBuilder Generate(StringBuilder tagBuffer)
        {
            tagBuffer.Append("<!DOCTYPE ").Append(name).Append(" PUBLIC \"").Append(systemUri).Append("\">\n");
            // TODO A meaningful exception should be raised when trying to call the method for a HTMLDoctype with number of child != 1
            return children[0].Generate(tagBuffer);
        }
    }

    public static HTMLNode Link(string path) => new("a", "href", path);

    public static HTMLNode LinkInNewWindow(string path) =>
        new("a", new[] { "href", "target", "rel" }, new[] { path, "_blank", "noreferrer noopener" });

    public static HTMLNode Text(string text) => new("#", text);

    public static HTMLNode Text(int count) => new("#", count.ToString(CultureInfo.InvariantCulture));

    public static HTMLNode Text(long count) => new("#", count.ToString(CultureInfo.InvariantCulture));

    public static HTMLNode Text(short count) => new("#", count.ToString(CultureInfo.InvariantCulture));

    public void RemoveChildren()
    {
        if (readOnly) throw new ArgumentException("Read only");
        children.Clear();
    }
}

/// <summary>Encodes strings for HTML/XML output. Converted from freenet.support.HTMLEncoder.</summary>
public static class HTMLEncoder
{
    public static string Encode(string s)
    {
        var sb = new StringBuilder(s.Length);
        EncodeToBuffer(s, sb);
        return sb.ToString();
    }

    public static void EncodeToBuffer(string s, StringBuilder sb)
    {
        foreach (char c in s)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c); // only special characters need checking
            else if (HTMLEntities.encodeMap.TryGetValue(c, out var entity)) sb.Append('&').Append(entity).Append(';');
            else sb.Append(c);
        }
    }

    /// <summary>Encode String so it is safe to be used in XML attribute value and text.</summary>
    public static string EncodeXML(string s)
    {
        // Must escape '&' first
        s = s.Replace("&", "&#38;");
        s = s.Replace("\"", "&#34;");
        s = s.Replace("'", "&#39;");
        s = s.Replace("<", "&#60;");
        s = s.Replace(">", "&#62;"); // CharData can't contain ']]>'
        return s;
    }
}

/// <summary>Decodes HTML character entities. Converted from freenet.support.HTMLDecoder.</summary>
public static class HTMLDecoder
{
    internal static IReadOnlyDictionary<string, char> charTable = HTMLEntities.decodeMap;

    public static string Decode(string s)
    {
        int maxPos = s.Length;
        var sb = new StringBuilder(maxPos);
        int curPos = 0;
        while (curPos < maxPos)
        {
            char c = s[curPos++];
            if (c == '&')
            {
                int tmpPos = curPos;
                if (tmpPos < maxPos)
                {
                    char d = s[tmpPos++];
                    if (d == '#')
                    {
                        // REDFLAG: FIXME: We might want to prevent control characters from beeing created here...
                        if (tmpPos < maxPos)
                        {
                            d = s[tmpPos++];
                            if (d == 'x' || d == 'X')
                            {
                                if (tmpPos < maxPos)
                                {
                                    d = s[tmpPos++];
                                    if (IsHexDigit(d))
                                    {
                                        while (tmpPos < maxPos)
                                        {
                                            d = s[tmpPos++];
                                            if (!IsHexDigit(d))
                                            {
                                                if (d == ';')
                                                {
                                                    string t = s.Substring(curPos + 2, tmpPos - 1 - (curPos + 2));
                                                    if (TryParse(t, 16, out int i) && i >= 0 && i < 65536)
                                                    {
                                                        c = (char)i;
                                                        curPos = tmpPos;
                                                    }
                                                }
                                                break;
                                            }
                                        }
                                    }
                                }
                            }
                            else if (IsDigit(d))
                            {
                                while (tmpPos < maxPos)
                                {
                                    d = s[tmpPos++];
                                    if (!IsDigit(d))
                                    {
                                        if (d == ';')
                                        {
                                            string t = s.Substring(curPos + 1, tmpPos - 1 - (curPos + 1));
                                            if (TryParse(t, 10, out int i) && i >= 0 && i < 65536)
                                            {
                                                c = (char)i;
                                                curPos = tmpPos;
                                            }
                                        }
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    else if (IsLetter(d))
                    {
                        while (tmpPos < maxPos)
                        {
                            d = s[tmpPos++];
                            if (!IsLetterOrDigit(d))
                            {
                                if (d == ';')
                                {
                                    string t = s.Substring(curPos, tmpPos - 1 - curPos);
                                    if (charTable.TryGetValue(t, out char ch))
                                    {
                                        c = ch;
                                        curPos = tmpPos;
                                    }
                                }
                                break;
                            }
                        }
                    }
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool TryParse(string t, int radix, out int value)
    {
        try
        {
            value = Compat.Java.ParseInt(t, radix);
            return true;
        }
        catch (FormatException)
        {
            value = 0;
            return false;
        }
    }

    private static bool IsLetterOrDigit(char c) => IsLetter(c) || IsDigit(c);
    private static bool IsHexDigit(char c) => IsHexLetter(c) || IsDigit(c);
    private static bool IsLetter(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
    private static bool IsHexLetter(char c) => (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    private static bool IsDigit(char c) => c >= '0' && c <= '9';

    /// <summary>Collapses runs of whitespace into a single space.</summary>
    public static string Compact(string s)
    {
        int maxPos = s.Length;
        var sb = new StringBuilder(maxPos);
        int curPos = 0;
        while (curPos < maxPos)
        {
            char c = s[curPos++];
            if (IsWhitespace(c))
            {
                while (curPos < maxPos && IsWhitespace(s[curPos])) curPos++;
                c = ' ';
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>HTML whitespace (includes zero-width space).</summary>
    public static bool IsWhitespace(char ch) =>
        ch == ' ' || ch == '\r' || ch == '\n' || ch == '\u0009' || ch == '\u000c' || ch == '​';
}
