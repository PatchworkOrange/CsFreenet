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
 * The External Link Toadlet 
 */
public partial class ExternalLinkToadlet : Toadlet {

	private static readonly int MAX_URL_LENGTH = 1024 * 1024;
	public const string PATH = "/external-link/";
	public const string magicHTTPEscapeString = "_CHECKED_HTTP_";

	private readonly Freenet.Node.Node node;

	internal ExternalLinkToadlet(IHighLevelSimpleClient client, Freenet.Node.Node node) : base(client) {
		this.node = node;
	}

	public override string Path() {
		return PATH;
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
		string url = request.GetPartAsStringFailsafe(magicHTTPEscapeString, MAX_URL_LENGTH);
		//If the user clicked cancel, or the URL is not defined, return to the main page.
		//TODO: This will mean the beginning of the first time wizard if it's still in progress.
		//TODO: Is it worth it to fix that?
		if (request.GetPartAsStringFailsafe("Go", 32).JIsEmpty() || url.JIsEmpty()) {
			url = WelcomeToadlet.PATH;
		}
		MultiValueTable<string, string> headers = MultiValueTable.From("Location", url);
		ctx.SendReplyHeaders(302, "Found", headers, null, 0);
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {

		//Unexpected: a URL should have been specified.
		if (request.GetParam(magicHTTPEscapeString).JIsEmpty()) {
			MultiValueTable<string, string> headers = MultiValueTable.From("Location", WelcomeToadlet.PATH);
			ctx.SendReplyHeaders(302, "Found", headers, null, 0);
			return;
		}

		//Confirm whether the user really means to access an HTTP link.
		//Only render status and navigation bars if the user has completed the wizard.
		bool renderBars = node.GetClientCore().GetToadletContainer().FproxyHasCompletedWizard();
		PageNode page = ctx.GetPageMaker().GetPageNode(L10n("confirmExternalLinkTitle"), ctx, new RenderParameters().RenderNavigationLinks(renderBars).RenderStatus(renderBars));
		HTMLNode contentNode = page.GetContentNode();
		HTMLNode warnboxContent = ctx.GetPageMaker().GetInfobox("infobox-warning",
			L10n("confirmExternalLinkSubTitle"), contentNode, "confirm-external-link", true);
		HTMLNode externalLinkForm = ctx.AddFormChild(warnboxContent, PATH, "confirmExternalLinkForm");

		string target = request.GetParam(magicHTTPEscapeString);
		externalLinkForm.AddChild("#", L10n("confirmExternalLinkWithURL", "url", target));
		externalLinkForm.AddChild("br");
		externalLinkForm.AddChild("input",
			new string[]{"type", "name", "value"},
			new string[]{"hidden", magicHTTPEscapeString, target});
		externalLinkForm.AddChild("input",
			new string[]{"type", "name", "value"},
			new string[]{"submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel")});
		externalLinkForm.AddChild("input",
			new string[]{"type", "name", "value"},
			new string[]{"submit", "Go", L10n("goToExternalLink")});

		this.WriteHTMLReply(ctx, 200, "OK", null, page.Generate(), true);
	}

	/**
	 * Prepends a given URI with the path and parameter names to get this external link confirmation page.
	 * @param uri URI to prompt for confirmation.
	 * @return String appropriate for a link.
	 */
	public static string Escape(string uri) {
		return Freenet.Clients.Http.ExternalLinkToadlet.PATH+"?" + magicHTTPEscapeString + '=' + uri;
	}

	private static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("WelcomeToadlet." + key, new string[]{pattern}, new string[]{value});
	}

	private static string L10n(string key) {
		return NodeL10n.GetBase().GetString("WelcomeToadlet." + key);
	}
}
