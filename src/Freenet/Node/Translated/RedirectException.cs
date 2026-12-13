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
 * If thrown, the ToadletContainer re-runs the request with the new URI.
 * Note that it DOES NOT change the method to "GET"! So you can redirect to another toadlet
 * and expect the other toadlet to deal with a POST. However if you want to dump the contents
 * of the POST, you need to actually write a redirect.
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 * @author xor <xor@freenetproject.org>
 */
public partial class RedirectException : Exception {
	private const long serialVersionUID = -1;
	internal JavaURI newuri;

	public RedirectException(string newURI) {
		this.newuri = new JavaURI(newURI);
	}
	
	public RedirectException(JavaURI newURI) {
		this.newuri = newURI;
	}
	
	/**
	 * @return The URI to which this Exception shall redirect.
	 */
	public virtual JavaURI GetTarget() {
	    return newuri;
	}

}
