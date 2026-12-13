using System.Text.RegularExpressions;
using Freenet.Support;

namespace Freenet.L10n;

/// <summary>HTML helpers of BaseL10n (getHTMLNode / addL10nSubstitution), converted from freenet.l10n.BaseL10n.</summary>
public partial class BaseL10n
{
    /// <summary>The URL of the translation page (TranslationToadlet.TOADLET_URL).</summary>
    internal const string TranslationToadletUrl = "/translation/";

    /// <summary>Get a localized HTML node; if the key is untranslated, show the default text plus a "translate it" link.</summary>
    public HTMLNode GetHTMLNode(string key) => GetHTMLNode(key, null, null);

    public HTMLNode GetHTMLNode(string key, string[] patterns, string[] values)
    {
        string value = GetString(key, true);
        if (value != null)
        {
            return patterns != null ? new HTMLNode("#", GetString(key, patterns, values)) : new HTMLNode("#", value);
        }
        var translationField = new HTMLNode("span", "class", "translate_it");
        if (patterns != null) translationField.AddChild("#", GetDefaultString(key, patterns, values));
        else translationField.AddChild("#", GetDefaultString(key));
        translationField.AddChild("a", "href", TranslationToadletUrl + "?translate=" + key).AddChild("small", " (translate it in your native language!)");
        return translationField;
    }

    /// <summary>Add the localized string, HTML-encoded, with ${pattern} replaced by raw values.</summary>
    [Obsolete("Use the HTMLNode[] overload")]
    public void AddL10nSubstitution(HTMLNode node, string key, string[] patterns, string[] values)
    {
        string result = HTMLEncoder.Encode(GetString(key));
        System.Diagnostics.Debug.Assert(patterns.Length == values.Length);
        for (int i = 0; i < patterns.Length; i++) result = ReplacePattern(result, patterns[i], values[i]);
        node.AddChild("%", result);
    }

    /// <summary>
    /// Add the localized string to the node, replacing ${name} with a clone of the matching value node,
    /// and ${name}inner text${/name} with the value node containing the (recursively substituted) inner text.
    /// </summary>
    public void AddL10nSubstitution(HTMLNode node, string key, string[] patterns, HTMLNode[] values)
    {
        List<HTMLNode> newContent = GetHTMLWithSubstitutions(key, patterns, values);
        node.AddChildren(newContent);
    }

    /// <summary>Checks that a translated value can be parsed for HTML substitution.</summary>
    internal void AttemptParse(string value) => PerformHTMLSubstitutions(value, [], []);

    private List<HTMLNode> GetHTMLWithSubstitutions(string key, string[] patterns, HTMLNode[] values)
    {
        foreach (string value in GetStrings(key, FallbackState.CURRENT_LANG))
        {
            try
            {
                return PerformHTMLSubstitutions(value, patterns, values);
            }
            catch (L10nParseException e)
            {
                Logger.Error(this, "Error in l10n value \"" + value + "\" for " + key, e);
            }
        }
        return [new HTMLNode("#")];
    }

    private List<HTMLNode> PerformHTMLSubstitutions(string value, string[] patterns, HTMLNode[] values)
    {
        var tempNode = new HTMLNode("#");
        AddHTMLSubstitutions(tempNode, value, patterns, values);
        return tempNode.GetChildren();
    }

    private void AddHTMLSubstitutions(HTMLNode node, string value, string[] patterns, HTMLNode[] values)
    {
        int x;
        while (value.Length != 0 && (x = value.IndexOf("${", StringComparison.Ordinal)) != -1)
        {
            string before = value.Substring(0, x);
            if (before.Length != 0) node.AddChild("#", before);
            value = value.Substring(x);
            int y = value.IndexOf('}');
            if (y == -1) throw new L10nParseException("Unclosed braces");
            string lookup = value.Substring(2, y - 2);
            value = value.Substring(y + 1);
            if (lookup.StartsWith('/')) throw new L10nParseException("Starts with /");
            HTMLNode subnode = null;
            for (int i = 0; i < patterns.Length; i++)
            {
                if (patterns[i] == lookup)
                {
                    subnode = values[i];
                    break;
                }
            }
            string searchFor = "${/" + lookup + "}";
            x = value.IndexOf(searchFor, StringComparison.Ordinal);
            if (x == -1)
            {
                // It goes up to the end of the tag. It has no inner text.
                if (subnode != null) node.AddChild(subnode.Clone());
            }
            else
            {
                // It has inner text.
                string inner = value.Substring(0, x);
                string rest = value.Substring(x + searchFor.Length);
                if (subnode != null)
                {
                    subnode = subnode.Clone();
                    node.AddChild(subnode);
                }
                else
                {
                    subnode = node;
                }
                AddHTMLSubstitutions(subnode, inner, patterns, values);
                value = rest;
            }
        }
        if (value.Length != 0) node.AddChild("#", value);
    }
}
