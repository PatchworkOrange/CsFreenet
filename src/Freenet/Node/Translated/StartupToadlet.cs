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
using RenderParameters = Freenet.Clients.Http.PageMaker.RenderParameters;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/**
 * Toadlet for "Freenet is starting up" page.
 */
public partial class StartupToadlet : Toadlet {

	private StaticToadlet staticToadlet;
	private volatile bool isPRNGReady = false;

	public StartupToadlet(StaticToadlet staticToadlet) : base(null) {
		this.staticToadlet = staticToadlet;
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx) {
		// If we don't disconnect we will have pipelining issues
		ctx.ForceDisconnect();

		string path = uri.GetPath();
		if(path.JStartsWith(Freenet.Clients.Http.StaticToadlet.ROOT_URL) && staticToadlet != null)
			staticToadlet.HandleMethodGET(uri, req, ctx);
		else {
			string desc = NodeL10n.GetBase().GetString("StartupToadlet.title");
			PageNode page = ctx.GetPageMaker().GetPageNode(desc, ctx, new RenderParameters().RenderStatus(false).RenderNavigationLinks(false).RenderModeSwitch(false));
			HTMLNode headNode = page.GetHeadNode();
			headNode.AddChild("meta", new string[]{"http-equiv", "content"}, new string[]{"refresh", "1; url="});
			HTMLNode contentNode = page.GetContentNode();

			if(!isPRNGReady) {
				HTMLNode prngInfoboxContent = ctx.GetPageMaker().GetInfobox("infobox-error", NodeL10n.GetBase().GetString("StartupToadlet.entropyErrorTitle"), contentNode, null, true);
				prngInfoboxContent.AddChild("#", NodeL10n.GetBase().GetString("StartupToadlet.entropyErrorContent"));
			}

			HTMLNode infoboxContent = ctx.GetPageMaker().GetInfobox("infobox-error", desc, contentNode, null, true);
			infoboxContent.AddChild("#", NodeL10n.GetBase().GetString("StartupToadlet.isStartingUp"));

			WelcomeToadlet.MaybeDisplayWrapperLogfile(ctx, contentNode);

			//TODO: send a Retry-After header ?
			WriteHTMLReply(ctx, 503, desc, page.Generate());
		}
	}

	public virtual void SetIsPRNGReady() {
		isPRNGReady = true;
	}

	public override string Path() {
		return "/";
	}
}
