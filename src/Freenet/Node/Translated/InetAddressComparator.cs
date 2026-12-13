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

namespace Freenet.Support.IO;

/** Fast non-lexical Comparator for IP addresses for cases where an 
 * attacker might forge IP addresses to try to exhaust a hashtable, so we 
 * need to use a TreeMap, but we don't actually care whether similar IPs 
 * are close together.
 * @author toad */
public partial class InetAddressComparator : IComparer<InetAddress> {

	public static readonly InetAddressComparator COMPARATOR =
		new InetAddressComparator();
	
	public virtual int Compare(InetAddress arg0, InetAddress arg1) {
		if(arg0 == arg1) return 0;
		int a = arg0.GetHashCode();
		int b = arg1.GetHashCode();
		// By hash code first. Works really fast for IPv4.
		if(a > b) return 1;
		else if(b > a) return -1;
		byte[] bytes0 = arg0.GetAddress();
		byte[] bytes1 = arg1.GetAddress();
		// Fields.compareBytes doesn't go first by length, so check it here.
		if(bytes0.Length > bytes1.Length)
			return -1; // IPv6 < IPv4. => prefer IPv6 over IPv4
		if(bytes1.Length > bytes0.Length)
			return 1; // IPv4 < IPv6.
		return Fields.CompareBytes(bytes0, bytes1);
		// Hostnames in InetAddress are merely cached, equals() only operates on the byte[].
	}

}
