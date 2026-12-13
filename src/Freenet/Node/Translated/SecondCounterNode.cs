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

namespace Freenet.Clients.Http.Complexhtmlnodes;

/** This Node displays a timer with a text, and the timer is ascending/decreasing every second at the client-side if Javascript is enabled. */
public partial class SecondCounterNode : HTMLNode {
	public SecondCounterNode(long initialValue, bool ascending, string text) : base("span", "class", ascending ? "needsIncrement" : "needsDecrement") {
		AddChild("input", new string[] { "type", "value" }, new string[] { "hidden", JavaString.ValueOf(initialValue) });
		// If the text has {0}, then it will be replaced by the time. This way text can be present both before and after the counter
		if (text.JContains("{0}") == false) {
			AddChild("span", text);
			AddChild("span", TimeUtil.FormatTime(initialValue));
		} else {
			AddChild("span", text.JSubstring(0, text.JIndexOf("{0}")));
			AddChild("span", TimeUtil.FormatTime(initialValue));
			AddChild("span", text.JSubstring(text.JIndexOf("{0}") + "{0}".Length));
		}
	}
}
