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

namespace Freenet.Pluginmanager;

/**
 * A public Internet Protocol port on the node which needs to be forwarded if the
 * node is NATed.
 * @author toad
 */
public partial class ForwardPort {

	/** Name of the interface e.g. "opennet" */
	public readonly string name;
	/** IPv4 vs IPv6? */
	public readonly bool isIP6;
	/** Protocol number. See constants. */
	public readonly int protocol;
	public const int PROTOCOL_UDP_IPV4 = 17;
	public const int PROTOCOL_TCP_IPV4 = 6;
	/** Port number to forward */
	public readonly int portNumber;
	// We don't currently support binding to a specific internal interface.
	// It would be complicated: Different interfaces may be on different LANs,
	// and an IGD is normally on only one LAN.
	private readonly int hashCode;
	
	public ForwardPort(string name, bool isIP6, int protocol, int portNumber) {
		this.name = name;
		this.isIP6 = isIP6;
		this.protocol = protocol;
		this.portNumber = portNumber;
		hashCode = name.GetHashCode() | (isIP6 ? 1 : 0) | protocol | portNumber;
	}
	
	public int GetHashCode() {
		return hashCode;
	}
	
	public bool Equals(object o) {
		if(o == this) return true;
		if(!(o is ForwardPort)) return false;
		ForwardPort f = (ForwardPort) o;
		return (f.name.JEquals(name)) && f.isIP6 == isIP6 && f.protocol == protocol && f.portNumber == portNumber;
	}
}
