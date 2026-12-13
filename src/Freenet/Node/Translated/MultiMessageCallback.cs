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

/** Groups a set of message sends together so that we get a single sent(boolean)
 * callback after all the messages have been sent, and then later a finished(boolean).
 * None of the callbacks will be called until after you call arm(). Typical usage:
 * <pre>Message m1 = ...;
 * Message m2 = ...;
 * PeerNode pn = ...;
 * MultiMessageCallback mcb = new MultiMessageCallback() {
 *   protected void finish(boolean success) {
 *     // Messages have finished.
 *   }
 *   protected void sent(boolean success) {
 *     // Messages have been sent.
 *   }
 * }
 * pn.sendAsync(m1, mcb.make(), ctr);
 * pn.sendAsync(m2, mcb.make(), ctr);
 * mcb.arm();</pre> */
public abstract partial class MultiMessageCallback {
	
    /** Number of messages that have not yet completed */
	private int waiting;
	/** Number of messages that have not yet been sent */
	private int waitingForSend;
	
	/** True if arm() has been called. finish(boolean) and sent(boolean) will 
	 * only be called after arming the callback. */
	private bool armed;
	
	/** True if some messages have failed to send (e.g. disconnected). */
	private bool someFailed;
	
	/** This is called when all messages have been acked, or failed */
	internal abstract void Finish(bool success);
	
	/** This is called when all messages have been sent (but not acked) or failed to send */
	internal abstract void Sent(bool success);

	/** Add another message. You should call arm() after you have added all messages. */
	public virtual IAsyncMessageCallback Make() {
		lock (this) {
		    ; // Assert(!armed)
			IAsyncMessageCallback cb = new AsyncMessageCallback_Anon1(this);
			waiting++;
			waitingForSend++;
			return cb;
		}
	}

	/** Enable the callback. The callbacks sent(boolean) and finish(boolean)
	 * will only be called after this method has been called, so you should 
	 * use this to indicate that you won't add any more messages. */
	public virtual void Arm() {
		bool success;
		bool callSent = false;
		bool complete = false;
		lock (this) {
			armed = true;
			complete = waiting == 0;
			if(waitingForSend == 0) callSent = true;
			success = !someFailed;
		}
		if(callSent) Sent(success);
		if(complete) Finish(success);
	}
	
	/** @return True if the callbacck has finished (and is armed) */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual bool Finished() {
		return armed && waiting == 0;
	}


	public partial class AsyncMessageCallback_Anon1 : IAsyncMessageCallback {
	internal MultiMessageCallback outer;

		internal AsyncMessageCallback_Anon1(MultiMessageCallback outer) { this.outer = outer; }


				internal bool finished;
				internal bool sent;
				
				public virtual void Sent() {
					bool success;
					lock (outer) {
						if(finished || sent) return;
						sent = true;
						outer.waitingForSend--;
						if(outer.waitingForSend > 0) return;
                        if(!outer.armed) return;
						success = !outer.someFailed;
					}
					outer.Sent(success);
				}

				public virtual void Acknowledged() {
					Complete(true);
				}

				public virtual void Disconnected() {
					Complete(false);
				}

				public virtual void FatalError() {
					Complete(false);
				}
				
				internal virtual void Complete(bool success) {
					bool callSent = false;
					lock (outer) {
						if(finished) return;
						if(!sent) {
							sent = true;
							outer.waitingForSend--;
							if(outer.waitingForSend == 0)
								callSent = true;
						}
						if(!success) outer.someFailed = true;
						finished = true;
						outer.waiting--;
						if(!outer.Finished()) return;
						if(outer.someFailed) success = false;
					}
					if(callSent)
						outer.Sent(success);
					outer.Finish(success);
				}
				
			
	}
}
