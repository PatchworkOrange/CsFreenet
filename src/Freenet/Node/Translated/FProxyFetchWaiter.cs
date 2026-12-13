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

/** An fproxy fetch which is stalled waiting for either the data or a progress screen. */
public partial class FProxyFetchWaiter {
	
	public FProxyFetchWaiter(FProxyFetchInProgress progress2) {
		this.progress = progress2;
		if(progress.Finished()) finished = true;
		hasWaited = progress.HasWaited();
	}

	internal FProxyFetchInProgress progress;
	
	private bool hasWaited;
	private bool finished;
	private bool awoken;
	
	public virtual FProxyFetchResult GetResult() {
		return GetResult(false);
	}
	
	public virtual FProxyFetchResult GetResult(bool waitForever) {
		bool waited;
		lock (this) {
			if(waitForever) {
				// FIXME findbugs thinks this will never exit. It should given wakeUp().
				while(!finished) {
					try {
						Monitor.Wait(this);
						hasWaited = true;
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}
			} else {
				/* Wait for 5 seconds or until something happens. The
				 * most common something other than finishing is a callback
				 * because the request has finished checking the datastore
				 * and has been sent to the network, in which case we want
				 * to show the progress bar. */
				if(!(finished || hasWaited || awoken)) {
					awoken = false;
					try {
						Monitor.Wait(this, (int)Math.Min(int.MaxValue, 5000));
					} catch (ThreadInterruptedException e) { 
						// Not likely
					}
					hasWaited = true;
				}
			}
			waited = hasWaited;
		}
		progress.SetHasWaited();
		return progress.InnerGetResult(waited);
	}
	
	/** Returns the result, without waiting*/
	public virtual FProxyFetchResult GetResultFast(){
		return progress.InnerGetResult(false);
	}
	
	public virtual FProxyFetchInProgress GetProgress() {
		return progress;
	}

	public virtual void Close() {
		progress.Close(this);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void WakeUp(bool fin) {
		if(fin)
			this.finished = true;
		else
			this.awoken = true;
		Monitor.PulseAll(this);
	}
	
	public virtual bool HasWaited() {
		return hasWaited;
	}
	
}
