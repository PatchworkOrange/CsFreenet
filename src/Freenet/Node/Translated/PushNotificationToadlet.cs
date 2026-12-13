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

/** This toadlet provides notifications for clients. It will block until one is present. It requires the requestId parameter. */
public partial class PushNotificationToadlet : Toadlet {

	private static volatile bool	logMINOR;


	public PushNotificationToadlet(IHighLevelSimpleClient client) : base(client) {
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx) {
		string requestId = req.GetParam("requestId");
		PushDataManager.UpdateEvent @event = ((SimpleToadletServer) ctx.GetContainer()).GetPushDataManager().GetNextNotification(requestId);
		if (@event != null) {
			string elementRequestId = @event.GetRequestId();
			string elementId = @event.GetElementId();
			WriteHTMLReply(ctx, 200, "OK", UpdaterConstants.SUCCESS + ":" + Base64.EncodeStandard(elementRequestId.JGetBytesUtf8()) + UpdaterConstants.SEPARATOR + elementId);
			if (logMINOR) {
				Logger.Minor(this, "Notification got:" + @event);
			}
		} else {
			WriteHTMLReply(ctx, 200, "OK", UpdaterConstants.FAILURE);
		}
	}

	public override string Path() {
		return UpdaterConstants.notificationPath;
	}

}
