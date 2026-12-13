using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/** This is just documentation, it will be replaced with a plugin wizard eventually. */
public partial class InsertFreesiteToadlet : Toadlet {

	protected internal InsertFreesiteToadlet(IHighLevelSimpleClient client) : base(client) {
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx) {
		PageNode page = ctx.GetPageMaker().GetPageNode(L10n("title"), ctx);
		HTMLNode contentNode = page.GetContentNode();
		
		contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
		
		HTMLNode contentBox = ctx.GetPageMaker().GetInfobox("infobox-information", L10n("title"), contentNode, "freesite-insert", true);
		
		contentBox.AddChild("p", L10n("content1"));
		
		NodeL10n.GetBase().AddL10nSubstitution(contentBox.AddChild("p"), "InsertFreesiteToadlet.contentFlogHelper", new string[] { "plugins" }, new HTMLNode[] { HTMLNode.Link(PproxyToadlet.PATH) }); 
		
		NodeL10n.GetBase().AddL10nSubstitution(contentBox.AddChild("p"), "InsertFreesiteToadlet.content2",
		        new string[] { "jsite-http", "jsite-freenet", "jsite-freenet-version", "jsite-info" },
				new HTMLNode[] {
						HTMLNode.Link(Freenet.Clients.Http.ExternalLinkToadlet.Escape("http://downloads.freenetproject.org/alpha/jSite/")),
						HTMLNode.Link("/SSK@1waTsw46L9-JEQ8yX1khjkfHcn--g0MlMsTlYHax9zQ,oYyxr5jyFnaTsVGDQWk9e3ddOWGKnqEASxAk08MHT2Y,AQACAAE/jSite-15/jSite-0.14-jar-with-dependencies.jar"),
						HTMLNode.Text("0.14"),
						HTMLNode.Link("/SSK@1waTsw46L9-JEQ8yX1khjkfHcn--g0MlMsTlYHax9zQ,oYyxr5jyFnaTsVGDQWk9e3ddOWGKnqEASxAk08MHT2Y,AQACAAE/jSite-15/"),
				});
		contentBox.AddChild("p", L10n("content3"));
		HTMLNode ul = contentBox.AddChild("ul");
		HTMLNode li = ul.AddChild("li");
		li.AddChild("a", "href", "/SSK@940RYvj1-aowEHGsb5HeMTigq8gnV14pbKNsIvUO~-0,FdTbR3gIz21QNfDtnK~MiWgAf2kfwHe-cpyJXuLHdOE,AQACAAE/publish-3/", "Publish!");
		li.AddChild("#", " - "+L10n("publishExplanation"));
		li = ul.AddChild("li");
		li.AddChild("a", "href", "/SSK@8r-uSRcJPkAr-3v3YJR16OCx~lyV2XOKsiG4MOQQBMM,P42IgNemestUdaI7T6z3Og6P-Hi7g9U~e37R3kWGVj8,AQACAAE/freesite-HOWTO-4/", "Freesite HOWTO");
		li.AddChild("#", " - "+L10n("freesiteHowtoExplanation"));
		
		NodeL10n.GetBase().AddL10nSubstitution(contentBox.AddChild("p"), "InsertFreesiteToadlet.contentThingamablog",
		        new string[] { "thingamablog", "thingamablog-freenet" },
		        new HTMLNode[] { HTMLNode.Link(Freenet.Clients.Http.ExternalLinkToadlet.Escape("http://downloads.freenetproject.org/alpha/thingamablog/thingamablog.zip")),
		                HTMLNode.Link("/CHK@o8j9T2Ghc9cfKMLvv9aLrHbvW5XiAMEGwGDqH2UANTk,sVxLdxoNL-UAsvrlXRZtI5KyKlp0zv3Ysk4EcO627V0,AAIC--8/thingamablog.zip") });
		
		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private static string L10n(string @string) {
		return NodeL10n.GetBase().GetString("InsertFreesiteToadlet." + @string);
	}

	public override string Path() {
		return "/insertsite/";
	}
}
