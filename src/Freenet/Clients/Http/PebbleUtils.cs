// Replaces freenet.clients.http.utils.PebbleUtils and L10nExtension: fred renders its few HTML
// templates (freenet/clients/http/templates/*.html) with the Pebble engine. This renders the
// subset of Pebble they use: {{ expr }} (HTML-escaped, as Pebble's default autoescaping),
// {% if expr %} / {% if expr is null %} / {% if expr is not null %} ... {% else %} ... {% endif %},
// with expr a variable, a dotted map lookup, a quoted string, or l10n("key").
using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http.Utils;

public static class PebbleUtils
{
    private const string TEMPLATE_ROOT_PATH = "freenet/clients/http/templates/";
    private const string TEMPLATE_NAME_SUFFIX = ".html";

    private static BaseL10n? l10nOverride;
    private static readonly Dictionary<string, string> cache = new();

    public static void AddChild(HTMLNode parent, string templateName, IDictionary<string, object> model, string l10nPrefix)
    {
        model["l10nPrefix"] = l10nPrefix;
        string template = Load(templateName);
        parent.AddChild("%", Render(template, model));
    }

    /// <summary>For tests: use another BaseL10n for l10n("...").</summary>
    internal static void SetBaseL10n(BaseL10n l10n) => l10nOverride = l10n;

    private static string Load(string name)
    {
        lock (cache)
        {
            if (cache.TryGetValue(name, out var t)) return t;
            string res = TEMPLATE_ROOT_PATH + name + TEMPLATE_NAME_SUFFIX;
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res)
                ?? throw new IOException("Template not found: " + res);
            using var r = new StreamReader(s, Encoding.UTF8);
            t = r.ReadToEnd();
            cache[name] = t;
            return t;
        }
    }

    private static readonly Regex Tag = new(@"\{\{(.*?)\}\}|\{%\s*(if|else|endif)\b(.*?)%\}", RegexOptions.Singleline);

    internal static string Render(string template, IDictionary<string, object> model)
    {
        var sb = new StringBuilder();
        var active = new Stack<(bool Parent, bool Cond, bool InElse)>();
        bool Emitting() => active.All(f => f.Parent && (f.InElse ? !f.Cond : f.Cond));
        int pos = 0;
        foreach (Match m in Tag.Matches(template))
        {
            if (Emitting()) sb.Append(template, pos, m.Index - pos);
            pos = m.Index + m.Length;
            if (m.Groups[1].Success)
            {
                if (Emitting()) sb.Append(Escape(Str(Eval(m.Groups[1].Value.Trim(), model))));
                continue;
            }
            switch (m.Groups[2].Value)
            {
                case "if":
                    bool parent = Emitting();
                    active.Push((parent, parent && Test(m.Groups[3].Value.Trim(), model), false));
                    break;
                case "else":
                    var f = active.Pop();
                    active.Push((f.Parent, f.Cond, true));
                    break;
                case "endif":
                    active.Pop();
                    break;
            }
        }
        sb.Append(template, pos, template.Length - pos);
        return sb.ToString();
    }

    private static bool Test(string expr, IDictionary<string, object> model)
    {
        var m = Regex.Match(expr, @"^(.*?)\s+is\s+(not\s+)?null$");
        if (m.Success) return (Eval(m.Groups[1].Value.Trim(), model) == null) != m.Groups[2].Success;
        object? v = Eval(expr, model);
        return v switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            ICollection c => c.Count > 0,
            _ => true,
        };
    }

    private static object? Eval(string expr, IDictionary<string, object> model)
    {
        var call = Regex.Match(expr, @"^l10n\(\s*""([^""]*)""\s*\)$");
        if (call.Success)
        {
            BaseL10n l10n = l10nOverride ?? NodeL10n.GetBase();
            return l10n.GetString(Str(model.TryGetValue("l10nPrefix", out var p) ? p : "") + call.Groups[1].Value);
        }
        if (expr.Length >= 2 && expr[0] == '"' && expr[^1] == '"') return expr[1..^1];
        object? cur = model;
        foreach (string part in expr.Split('.'))
        {
            cur = cur switch
            {
                IDictionary<string, object> d => d.TryGetValue(part, out var x) ? x : null,
                IDictionary<string, string> d => d.TryGetValue(part, out var x) ? x : null,
                IDictionary d => d.Contains(part) ? d[part] : null,
                _ => null,
            };
            if (cur == null) return null;
        }
        return cur;
    }

    private static string Str(object? v) => v switch
    {
        null => "",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    /// <summary>Pebble's "html" escaping strategy.</summary>
    private static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            sb.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => c.ToString(),
            });
        }
        return sb.ToString();
    }
}
