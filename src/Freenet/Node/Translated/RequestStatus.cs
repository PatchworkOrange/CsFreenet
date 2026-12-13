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
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/** The status of a request. Cached copy i.e. can be accessed outside the database thread
 * even for a persistent request.
 * 
 * Methods that change the status should be package-local, and called either
 * within freenet.clients.fcp, or via RequestStatusCache. Hence we should be 
 * able to lock the RequestStatusCache and be confident that nothing is going
 * to change under us.
 * 
 * @author toad 
 */
public abstract partial class RequestStatus {
	
	private readonly string identifier;
	private bool hasStarted;
	private bool hasFinished;
	private bool hasSucceeded;
	private short priority;
	private int totalBlocks;
	private int minBlocks;
	private int fetchedBlocks;
	/** @see ClientRequester#latestSuccess */
	private JavaDate latestSuccess;
	private int fatallyFailedBlocks;
	private int failedBlocks;
	/* @see ClientRequester#latestFailure */
	private JavaDate latestFailure;
	private bool isTotalFinalized;
	private readonly Persistence persistence;
	
	/** The download or upload has finished.
	 * @param success Did it succeed? */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void SetFinished(bool success) {
		this.latestSuccess = new JavaDate();
		this.hasFinished = true;
		this.hasSucceeded = success;
		this.hasStarted = true;
		this.isTotalFinalized = true;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void Restart(bool started) {
		// See ClientRequester.getLatestSuccess() for why this defaults to current time.
		this.latestSuccess = new JavaDate();
		this.hasFinished = false;
		this.hasSucceeded = false;
		this.hasStarted = started;
		this.isTotalFinalized = false;
	}
	
	/** Constructor for creating a status from a request that has already started, e.g. on
	 * startup. We will also create status when a request is created. */
	internal RequestStatus(string identifier, Persistence persistence, bool started, bool finished, 
			bool success, int total, int min, int fetched, JavaDate latestSuccess, int fatal,
			int failed, JavaDate latestFailure, bool totalFinalized, short prio) {
		this.identifier = identifier;
		this.hasStarted = started;
		this.hasFinished = finished;
		this.hasSucceeded = success;
		this.priority = prio;
		this.totalBlocks = total;
		this.minBlocks = min;
		this.fetchedBlocks = fetched;
		// clone() because Date is mutable
		this.latestSuccess
			= latestSuccess != null ? (JavaDate)latestSuccess.Clone() : null;
		this.fatallyFailedBlocks = fatal;
		this.failedBlocks = failed;
		// clone() because Date is mutable
		this.latestFailure
			= latestFailure != null ? (JavaDate)latestFailure.Clone() : null;
		this.isTotalFinalized = totalFinalized;
		this.persistence = persistence;
	}
	
	public virtual bool HasSucceeded() {
		return hasSucceeded;
	}

	public virtual bool HasFinished() {
		return hasFinished;
	}

	public virtual short GetPriority() {
		return priority;
	}

	public virtual string GetIdentifier() {
		return identifier;
	}

	public virtual int GetTotalBlocks() {
		return totalBlocks;
	}

	public virtual bool IsTotalFinalized() {
		return isTotalFinalized;
	}

	public virtual int GetMinBlocks() {
		return minBlocks;
	}

	public virtual int GetFetchedBlocks() {
		return fetchedBlocks;
	}

	/** @deprecated Use {@link #getLastSuccess()} instead. */
	public virtual long GetLastActivity() {
		return latestSuccess != null ? latestSuccess.GetTime() : 0;
	}

	public virtual JavaDate GetLastSuccess() {
		// clone() because Date is mutable.
		return latestSuccess != null ? (JavaDate)latestSuccess.Clone() : null;
	}
	
	public virtual JavaDate GetLastFailure() {
		// clone() because Date is mutable.
		return latestFailure != null ? (JavaDate)latestFailure.Clone() : null;
	}

	/** Get the original URI for a fetch or the final URI for an insert. */
	public abstract FreenetURI GetURI();

	public abstract long GetDataSize();

	public virtual bool IsPersistentForever() {
		return persistence == Persistence.FOREVER;
	}

	public virtual bool IsPersistent() {
		return persistence != Persistence.CONNECTION;
	}

	public virtual int GetFatalyFailedBlocks() {
		return fatallyFailedBlocks;
	}

	public virtual int GetFailedBlocks() {
		return failedBlocks;
	}

	public virtual bool IsStarted() {
		return hasStarted;
	}

	public abstract string GetFailureReason(bool longDescription);

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UpdateStatus(SplitfileProgressEvent @event) {
		this.failedBlocks = @event.failedBlocks;
		this.fatallyFailedBlocks = @event.fatallyFailedBlocks;
		// clone() because Date is mutable
		this.latestFailure = @event.latestFailure != null ? (JavaDate)@event.latestFailure.Clone() : null;
		this.fetchedBlocks = @event.succeedBlocks;
		// clone() because Date is mutable
		this.latestSuccess = @event.latestSuccess != null ? (JavaDate)@event.latestSuccess.Clone() : null;
		this.isTotalFinalized = @event.finalizedTotal;
		this.minBlocks = @event.minSuccessfulBlocks;
		this.totalBlocks = @event.totalBlocks;
	}
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetPriority(short newPriority) {
		this.priority = newPriority;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetStarted(bool started) {
		this.hasStarted = started;
	}

	/** Get the preferred filename, from the URI, the filename, etc. 
	 * @return A filename or null if not enough information to give one. */
	public abstract string GetPreferredFilename();

	/** Get the preferred filename, from the URI or the filename etc.
	 * @return A filename, including the localised version of "unknown" if
	 * we don't know enough.
	 */
	public virtual string GetPreferredFilenameSafe() {
		string ret = GetPreferredFilename();
		if(ret == null)
			return NodeL10n.GetBase().GetString("RequestStatus.unknownFilename");
		else
			return ret;
	}

	public virtual RequestStatus Clone() {
		try {
			return (RequestStatus)MemberwiseClone();
		} catch (InvalidOperationException e) {
			throw new Exception(e.Message, e);
		}
	}

}
