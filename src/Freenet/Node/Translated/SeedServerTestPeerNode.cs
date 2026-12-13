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

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 *
 * @author nextgens
 */
public partial class SeedServerTestPeerNode : SeedServerPeerNode {

	public SeedServerTestPeerNode(SimpleFieldSet fs, Freenet.Node.Node node2, NodeCrypto crypto, bool fromLocal) : base(fs, node2, crypto, fromLocal) {
	}
	
	public override SimpleFieldSet ExportFieldSet() {
		SimpleFieldSet sfs = base.ExportFieldSet();
		sfs.PutOverwrite("opennet", "true");
		return sfs;
	}

	public override bool ShouldDisconnectAndRemoveNow() {
		return false;
	}
	
	protected internal override void SendInitialMessages() {}
	
	public partial class FATE : JavaEnum<FATE> {
	public static readonly FATE NEVER_CONNECTED = new FATE(0, "NEVER_CONNECTED");
	public static readonly FATE CONNECTED_NO_PACKETS_RECEIVED = new FATE(1, "CONNECTED_NO_PACKETS_RECEIVED");
	public static readonly FATE CONNECTED_TOO_OLD = new FATE(2, "CONNECTED_TOO_OLD");
	public static readonly FATE CONNECTED_SUCCESS = new FATE(3, "CONNECTED_SUCCESS");
	public static readonly FATE CONNECTED_TIMEOUT_NO_PACKETS_RECEIVED = new FATE(4, "CONNECTED_TIMEOUT_NO_PACKETS_RECEIVED");
	public static readonly FATE CONNECTED_DISCONNECTED_UNKNOWN = new FATE(5, "CONNECTED_DISCONNECTED_UNKNOWN");

	internal FATE(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	
	public override void OnRemove() {
		long lastReceivedDataPacketTime = LastReceivedDataPacketTime();
		if(lastReceivedDataPacketTime <= 0 && TimeLastConnectionCompleted() > 0)
			Console.Error.WriteLine(this.GetIdentityString()+" : REMOVED: TIMEOUT: NO PACKETS RECEIVED AFTER SUCCESSFUL CONNECTION SETUP");
		else if(TimeLastConnectionCompleted() <= 0)
			Console.Error.WriteLine(this.GetIdentityString()+" : REMOVED: NEVER CONNECTED");
		else
			Console.Error.WriteLine(this.GetIdentityString()+" : REMOVED: UNKNOWN CAUSE");
		base.OnRemove();
	}
	
	public virtual FATE GetFate() {
		long lastReceivedDataPacketTime = LastReceivedDataPacketTime();
		if(IsConnected()) {
			if(lastReceivedDataPacketTime <= 0)
				return FATE.CONNECTED_NO_PACKETS_RECEIVED;
			else if(this.IsUnroutableOlderVersion())
				return FATE.CONNECTED_TOO_OLD;
			else
				return FATE.CONNECTED_SUCCESS;
		}
		long lastConnectionTime = TimeLastConnectionCompleted();
		if(lastConnectionTime <= 0)
			return FATE.NEVER_CONNECTED;
		if(lastReceivedDataPacketTime <= 0)
			return FATE.CONNECTED_TIMEOUT_NO_PACKETS_RECEIVED;
		return FATE.CONNECTED_DISCONNECTED_UNKNOWN;
	}
}
