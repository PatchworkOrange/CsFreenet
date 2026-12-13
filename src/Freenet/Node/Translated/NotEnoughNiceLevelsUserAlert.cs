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

namespace Freenet.Node.UserAlerts;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */

/**
 * Tell the user about the lack of room nice-level wise
 * 
 * @see{freenet/support/io/NativeThread.java}
 * @author Florent Daigni&egrave;re &lt;nextgens@freenetproject.org&gt;
 */
public partial class NotEnoughNiceLevelsUserAlert : AbstractUserAlert {
	public NotEnoughNiceLevelsUserAlert() : base(true, null, null, null, null, IUserAlert.WARNING, true, NodeL10n.GetBase().GetString("UserAlert.hide"), true, null) {
	}
	
	public override string GetTitle() {
		return NodeL10n.GetBase().GetString("NotEnoughNiceLevelsUserAlert.title");
	}
	
	public override string GetText() {
		return NodeL10n.GetBase().GetString("NotEnoughNiceLevelsUserAlert.content",
			new string[] { "available", "required" },
			new string[] { 
				JavaString.ValueOf(NativeThread.NATIVE_PRIORITY_RANGE),
				JavaString.ValueOf(NativeThread.ENOUGH_NICE_LEVELS) 
			});
	}
	
	public override string GetShortText() {
		return NodeL10n.GetBase().GetString("NotEnoughNiceLevelsUserAlert.short");
	}

	public override HTMLNode GetHTMLText() {
		return new HTMLNode("div", GetText());
	}

}
