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

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class SimpleProgressMessage : FCPMessage {

    private readonly string ident;
	private readonly bool global;
	private readonly SplitfileProgressEvent @event;
	
	public SimpleProgressMessage(string identifier, bool global, SplitfileProgressEvent @event) {
		this.ident = identifier;
		this.@event = @event;
		this.global = global;
	}
	
	protected internal SimpleProgressMessage() {
	    // For serialization.
	    ident = null;
	    global = false;
	    @event = null;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.JPut("Total", @event.totalBlocks);
		fs.JPut("Required", @event.minSuccessfulBlocks);
		fs.JPut("Failed", @event.failedBlocks);
		fs.JPut("FatallyFailed", @event.fatallyFailedBlocks);
		/* FIXME: This field has been disabled since it will always be 0 (= "never") even if
		 * parts of the file transfer failed due to temporary reasons such as "data not found" /
		 * "route not found" / etc. This is due to shortcomings in the underlying event framework.
		 * Please re-enable it once the underlying issue is fixed:
		 * http://bugs.hyphanet.org/view.php?id=6526 */
		// fs.put("LastFailure", event.latestFailure != null ? event.latestFailure.getTime() : 0);
		fs.JPut("Succeeded",@event.succeedBlocks);
		fs.JPut("LastProgress", @event.latestSuccess != null ? @event.latestSuccess.GetTime() : 0);
		fs.JPut("FinalizedTotal", @event.finalizedTotal);
		if(@event.minSuccessFetchBlocks != 0)
			fs.JPut("MinSuccessFetchBlocks", @event.minSuccessFetchBlocks);
		fs.PutSingle("Identifier", ident);
		fs.JPut("Global", global);
		return fs;
	}

	public override string GetName() {
		return "SimpleProgress";
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "SimpleProgress goes from server to client not the other way around", ident, global);
	}

	public virtual double GetFraction() {
		return (double) @event.succeedBlocks / (double) @event.totalBlocks;
	}
	
	public virtual double GetMinBlocks() {
		return @event.minSuccessfulBlocks;
	}
	
	public virtual double GetTotalBlocks(){
		return @event.totalBlocks;
	}
	
	public virtual double GetFetchedBlocks(){
		return @event.succeedBlocks;
	}
	
	public virtual JavaDate GetLatestSuccess() {
		// clone() because Date is mutable
		return @event.latestSuccess != null ? (JavaDate)@event.latestSuccess.Clone() : null;
	}
	
	public virtual double GetFailedBlocks(){
		return @event.failedBlocks;
	}
	
	public virtual double GetFatalyFailedBlocks(){
		return @event.fatallyFailedBlocks;
	}
	
	public virtual JavaDate GetLatestFailure() {
		// clone() because Date is mutable
		return @event.latestFailure != null ? (JavaDate)@event.latestFailure.Clone() : null;
	}

	public virtual bool IsTotalFinalized() {
		return @event.finalizedTotal;
	}

	internal virtual SplitfileProgressEvent GetEvent() {
		return @event;
	}

}
