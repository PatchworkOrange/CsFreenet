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
 * If the send fails, queue the given message for the given node.
 * Otherwise do nothing.
 */
public partial class UnqueueMessageOnAckCallback : IAsyncMessageCallback {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(UnqueueMessageOnAckCallback));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

    public override string ToString() {
	return base.ToString() + ": " +dest + ' ' + JavaString.ValueOf(extraPeerDataFileNumber);
    }

    internal DarknetPeerNode dest;
    internal int extraPeerDataFileNumber;

    public UnqueueMessageOnAckCallback(DarknetPeerNode pn, int extraPeerDataFileNumber) {
	this.dest = pn;
	this.extraPeerDataFileNumber = extraPeerDataFileNumber;
	if(logMINOR) {
		Logger.Minor(this, "Created "+this);
	}
    }

    public virtual void Sent() {
	// Ignore
    }

    public virtual void Acknowledged() {
	// the message was received, no need to try again.
	dest.UnqueueN2NM(extraPeerDataFileNumber);
    }

    public virtual void Disconnected() {
	// ignore
    }

    public virtual void FatalError() {
	// ignore
    }

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
