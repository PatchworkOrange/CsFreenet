// The Atom feed of the node's alerts (UserAlertManager.getAtom). fred builds it with the JDK's
// DOM and Transformer (indent 2); this writes the same document with XmlWriter.
using System.Globalization;
using System.Text;
using System.Xml;
using Freenet.Support;

namespace Freenet.Node.UserAlerts;

public partial class UserAlertManager
{
    private const string AtomNs = "http://www.w3.org/2005/Atom";

    /// <summary>RFC 3339 local time, as fred's "yyyy-MM-dd'T'HH:mm:ssZ" with a colon put in the offset.</summary>
    private static string FormatTime(long time)
    {
        var t = DateTimeOffset.FromUnixTimeMilliseconds(time).ToLocalTime();
        return t.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + t.ToString("zzz", CultureInfo.InvariantCulture);
    }

    public virtual string GetAtom(string startURI)
    {
        string messagesURI = startURI + "/alerts/";
        string feedURI = startURI + "/feed/";
        var sb = new StringBuilder();
        var settings = new XmlWriterSettings { Indent = true, IndentChars = "  ", Encoding = new UTF8Encoding(false), NewLineChars = "\n" };
        using (var sw = new Utf8StringWriter(sb))
        using (var w = XmlWriter.Create(sw, settings))
        {
            w.WriteStartDocument(false); // standalone="no", as the JDK writes it
            w.WriteStartElement("feed", AtomNs);
            w.WriteElementString("title", AtomNs, L10n("feedTitle"));
            w.WriteStartElement("link", AtomNs);
            w.WriteAttributeString("rel", "self");
            w.WriteAttributeString("href", feedURI);
            w.WriteEndElement();
            w.WriteStartElement("link", AtomNs);
            w.WriteAttributeString("href", startURI);
            w.WriteEndElement();
            w.WriteElementString("id", AtomNs, "urn:node:" + Base64.Encode(core.GetNode().GetDarknetPubKeyHash()));
            w.WriteElementString("updated", AtomNs, FormatTime(lastUpdated));
            w.WriteElementString("logo", AtomNs, "/favicon.ico");
            foreach (var alert in GetAlerts())
            {
                if (!alert.IsValid()) continue;
                w.WriteStartElement("entry", AtomNs);
                w.WriteElementString("id", AtomNs, "urn:feed:" + alert.Anchor());
                w.WriteStartElement("link", AtomNs);
                w.WriteAttributeString("href", messagesURI + "#" + alert.Anchor());
                w.WriteEndElement();
                w.WriteElementString("updated", AtomNs, FormatTime(alert.GetUpdatedTime()));
                w.WriteElementString("title", AtomNs, alert.GetTitle());
                w.WriteElementString("summary", AtomNs, alert.GetShortText());
                w.WriteStartElement("content", AtomNs);
                w.WriteAttributeString("type", "text");
                w.WriteString(alert.GetText());
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndDocument();
        }
        return sb.ToString();
    }

    private sealed class Utf8StringWriter(StringBuilder sb) : StringWriter(sb)
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}
