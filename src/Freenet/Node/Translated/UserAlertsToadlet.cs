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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * A page consisting entirely of useralerts.
 * @author toad
 */
public partial class UserAlertsToadlet : Toadlet {

	private const string DISMISS_ALL_ALERTS_PART = "dismissAllAlerts";
	private const string DELETE_ALL_MESSAGES_PART = "deleteAllMessages";
	private const string REALLY_DELETE_AFFIRMED = "reallyDeleteAffirmed";

	internal UserAlertsToadlet(IHighLevelSimpleClient client) : base(client) {
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
		if(!ctx.CheckFullAccess(this))
			return;

		PageNode page = ctx.GetPageMaker().GetPageNode(L10n("title"), ctx);
		HTMLNode contentNode = page.GetContentNode();
		HTMLNode alertsNode = ctx.GetAlertManager().CreateAlerts(false);
		if (alertsNode.GetFirstTag() == null) {
			alertsNode = new HTMLNode("div", "class", "infobox");
			alertsNode.AddChild("div", "class", "infobox-content").AddChild("div", NodeL10n.GetBase().GetString("UserAlertsToadlet.noMessages"));
		} else {
			AddDismissAllButtons(ctx, contentNode);
		}
		contentNode.AddChild(alertsNode);

		WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private void AddDismissAllButtons(IToadletContext ctx, HTMLNode contentNode) {
		HTMLNode dismissAlertsContainer = contentNode.AddChild("div", "class", "dismiss-all-alerts-container");
		HTMLNode dismissAlertsForm = ctx.AddFormChild(dismissAlertsContainer, "", "deleteAllNotificationsForm");
		dismissAlertsForm.AddChild("input",
				new string[]{"name", "type", "title", "value"},
				new string[]{ DISMISS_ALL_ALERTS_PART, "submit", L10n("dismissAlertsButtonTitle"), L10n("dismissAlertsButtonContent")});
		HTMLNode deleteMessagesForm = ctx.AddFormChild(dismissAlertsContainer, "", "deleteAllNotificationsForm");
		deleteMessagesForm.AddChild("input",
				new string[]{"name", "type", "title", "value"},
				new string[]{ DELETE_ALL_MESSAGES_PART, "submit", L10n("deleteMessagesButtonTitle"), L10n("deleteMessagesButtonContent")});
		string deleteMessagesReallyCheckboxId = "reallyDeleteAllMessagesCheckbox";
		deleteMessagesForm.AddChild(
				"input",
				new string[]{ "type", "name", "id", "required" },
				new string[]{ "checkbox", REALLY_DELETE_AFFIRMED, deleteMessagesReallyCheckboxId, "true" });
		deleteMessagesForm.AddChild("label", "for", deleteMessagesReallyCheckboxId, L10n("deleteMessagesButtonReallyDeleteLabel"));
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
		if (request.IsPartSet("dismiss-user-alert")) {
			int userAlertHashCode = request.GetIntPart("disable", -1);
			ctx.GetAlertManager().DismissAlert(userAlertHashCode);
		}
		if (request.IsPartSet(DISMISS_ALL_ALERTS_PART)) {
			foreach (IUserAlert alert in ctx.GetAlertManager().GetAlerts()) {
				if (!alert.UserCanDismiss()) {
					continue;
				}
				if (alert is INodeToNodeMessageUserAlert) {
					continue; // keep all node to node messages
				}
				ctx.GetAlertManager().DismissAlert(alert.GetHashCode());
			}
		}

		if (request.IsPartSet(DELETE_ALL_MESSAGES_PART) && request.IsPartSet(REALLY_DELETE_AFFIRMED)) {
			foreach (IUserAlert alert in ctx.GetAlertManager().GetAlerts()) {
				if (!(alert is INodeToNodeMessageUserAlert)) {
					continue;
				}
				if (alert is AbstractNodeToNodeFileOfferUserAlert) {
					continue; // not deleting file offers, because these need a decision
				}
				if (!alert.UserCanDismiss()) {
					continue;
				}
				ctx.GetAlertManager().DismissAlert(alert.GetHashCode());
			}
		}

		string redirect;
		try {
			redirect = request.GetPartAsStringThrowing("redirectToAfterDisable", 1024);
		} catch (Exception e) when (e is SizeLimitExceededException || e is NoSuchElementException) {
			redirect = ".";
		}
		// hard whitelist of allowed origins to avoid https://www.owasp.org/index.php/Unvalidated_Redirects_and_Forwards_Cheat_Sheet
		// TODO: Parse the URL to ensure that it is a valid fproxy URL
		if (!("/alerts/".JEquals(redirect) ||
			  "/".JEquals(redirect) ||
			  "/#bookmarks".JEquals(redirect))) {
			redirect = ".";
		}
		MultiValueTable<string, string> headers = MultiValueTable.From("Location", redirect);
		ctx.SendReplyHeaders(302, "Found", headers, null, 0);
	}


	protected internal virtual string L10n(string name) {
		return NodeL10n.GetBase().GetString("UserAlertsToadlet."+name);
	}

	public override string Path() {
		return "/alerts/";
	}

}
