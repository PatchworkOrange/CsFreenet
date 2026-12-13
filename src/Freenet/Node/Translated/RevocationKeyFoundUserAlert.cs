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
public partial class RevocationKeyFoundUserAlert : AbstractUserAlert {
	public RevocationKeyFoundUserAlert(string msg, bool disabledNotBlown) : base(false,
				GetTitle(disabledNotBlown),
				GetText(disabledNotBlown, msg),
				GetText(disabledNotBlown, msg),
				GetHTML(disabledNotBlown, msg), 
				IUserAlert.CRITICAL_ERROR, true, null, false, null) {
	}
	
	private static HTMLNode GetHTML(bool disabledNotBlown, string msg) {
		HTMLNode div = new HTMLNode("div");
		if(disabledNotBlown) {
			div.AddChild("p", NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.textDisabled"));
			div.AddChild("p", NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.textDisabledDetail", "message", msg));
		} else {
			div.AddChild("p", NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.text"));
			div.AddChild("p", NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.textDetail", "message", msg));
		}
		return div;
	}

	private static string GetText(bool disabledNotBlown, string msg) {
		if(disabledNotBlown) {
			return NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.textDisabled") + " " +
				NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.textDisabledDetail", "message", msg);
		} else {
			return NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.text") + " " +
				NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.textDetail", "message", msg);
		}
	}

	private static string GetTitle(bool disabledNotBlown) {
		if(disabledNotBlown)
			return NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.titleDisabled");
		else
			return NodeL10n.GetBase().GetString("RevocationKeyFoundUserAlert.title");
	}

	public override void IsValid(bool b){
		// We ignore it : it's ALWAYS valid !
	}
	
}
