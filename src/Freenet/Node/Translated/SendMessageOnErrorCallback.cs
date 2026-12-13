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
 * If the send fails, send the given message to the given node.
 * Otherwise do nothing.
 */
public partial class SendMessageOnErrorCallback : IAsyncMessageCallback {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SendMessageOnErrorCallback));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

    public override string ToString() {
        return base.ToString() + ": "+msg+ ' ' +dest;
    }
    
    internal Message msg;
    internal PeerNode dest;
    internal IByteCounter ctr;
    
    public SendMessageOnErrorCallback(Message message, PeerNode pn, IByteCounter ctr) {
        this.msg = message;
        this.dest = pn;
        this.ctr = ctr;
        if(logMINOR)
        	Logger.Minor(this, "Created "+this);
    }

    public virtual void Sent() {
        // Ignore
    }

    public virtual void Acknowledged() {
        // All done
    }

    public virtual void Disconnected() {
    	if(logMINOR)
    		Logger.Minor(this, "Disconnect trigger: "+this);
        try {
            dest.SendAsync(msg, null, ctr);
        } catch (NotConnectedException e) {
        	if(logMINOR)
        		Logger.Minor(this, "Both source and destination disconnected: "+msg+" for "+this);
        }
    }

    public virtual void FatalError() {
        Disconnected();
    }

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
