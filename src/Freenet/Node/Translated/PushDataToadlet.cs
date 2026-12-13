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

namespace Freenet.Clients.Http.Ajaxpush;

/** A toadlet that provides the current data of pushed elements. It requires the requestId and the elementId parameters. */
public partial class PushDataToadlet : Toadlet {

	private static volatile bool	logMINOR;


	public PushDataToadlet(IHighLevelSimpleClient client) : base(client) {
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx) {
		string requestId = req.GetParam("requestId");
		string elementId = req.GetParam("elementId");
		elementId = elementId.JReplace(" ", "+");// This is needed, because BASE64 has '+', but it is a HTML escape for ' '
		if (logMINOR) {
			Logger.Minor(this, "Getting data for element:" + elementId);
		}
		BaseUpdateableElement node = ((SimpleToadletServer) ctx.GetContainer()).GetPushDataManager().GetRenderedElement(requestId, elementId);
		if (logMINOR) {
			Logger.Minor(this, "Data got element:" + node.GenerateChildren());
		}
		WriteHTMLReply(ctx, 200, "OK", UpdaterConstants.SUCCESS + ":" + Base64.EncodeStandard(node.GetUpdaterType().JGetBytesUtf8()) + ":" + Base64.EncodeStandard(node.GenerateChildren().JGetBytesUtf8()));
	}

	public override string Path() {
		return UpdaterConstants.dataPath;
	}

}
