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

namespace Freenet.Clients.Http.Updateableelements;

/** A manager class that manages all the pushing. All it's public method must be synchronized to maintain consistency. */
public partial class PushDataManager {

	private static volatile bool						logMINOR;


	/** What notifications are waiting for the leader */
	private IDictionary<string, IList<UpdateEvent>>				awaitingNotifications	= new JavaHashMap<string, IList<UpdateEvent>>();

	/** What elements are on the page */
	private IDictionary<string, IList<BaseUpdateableElement>>	pages					= new JavaHashMap<string, IList<BaseUpdateableElement>>();

	/** What pages are on the element. It is redundant with the pages map. */
	private IDictionary<string, IList<string>>					elements				= new JavaHashMap<string, IList<string>>();

	/** Stores whether a keepalive was received for a request since the Cleaner last run */
	private IDictionary<string, bool>						isKeepaliveReceived		= new JavaHashMap<string, bool>();
	
	private IDictionary<string, bool>						isFirstKeepaliveReceived		= new JavaHashMap<string, bool>();

	/** The Cleaner that runs periodically and cleanes the failing requests */
	private ITicker										cleaner;

	/** A task for the Cleaner that the Cleaner invokes */
	private CleanerTimerTask							cleanerTask;

	/** The Cleaner only runs when needed. If this field is true, then the Cleaner is scheduled to run */
	private bool										isScheduled;

	public PushDataManager(ITicker ticker) { this.cleanerTask = new CleanerTimerTask(this); this.isScheduled = false;
		cleaner = ticker;
	}

	/**
	 * An element is updated and needs to be pushed to all requests.
	 * 
	 * @param id
	 *            - The id of the element that changed
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void UpdateElement(string id) {
		if (logMINOR) {
			Logger.Minor(this, "Element updated id:" + id);
		}
		bool needsUpdate = false;
		if(elements.ContainsKey(id)==false){
			if(logMINOR){
				Logger.Minor(this, "Element is updating, but not present on elements! elements:"+elements+" pages:"+pages+" awaitingNotifications:"+awaitingNotifications);
			}
		}
		if (elements.ContainsKey(id)) foreach (string reqId in elements.JGet(id)) {
			if(logMINOR){
				Logger.Minor(this, "Element is present on page:"+reqId+". Adding an UpdateEvent for all notification list.");
			}
			foreach (KeyValuePair<string, IList<UpdateEvent>> entry in awaitingNotifications) {
//			for (List<UpdateEvent> notificationList : awaitingNotifications.values()) {
				IList<UpdateEvent> notificationList = entry.GetValue();
				UpdateEvent updateEvent = new UpdateEvent(this, reqId, id);
				if (notificationList.JContains(updateEvent) == false) {
					notificationList.JAdd(updateEvent);
					if (logMINOR) {
						Logger.Minor(this, "Notification("+updateEvent+") added to a notification list for "+entry.GetKey());
					}
				} else {
					if (logMINOR)
						Logger.Minor(this, "Not notifying "+entry.GetKey()+" because already on list");
				}
			}
			needsUpdate = true;
		}
		if (needsUpdate) {
			if(logMINOR){
				Logger.Minor(this, "Waking up notification polls");
			}
			Monitor.PulseAll(this);
		}
	}

	/**
	 * A pushed element is rendered and needs to be tracked.
	 * 
	 * @param requestUniqueId
	 *            - The requestId that rendered the element
	 * @param element
	 *            - The element that is rendered
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void ElementRendered(string requestUniqueId, BaseUpdateableElement element) {
		if(logMINOR){
			Logger.Minor(this, "Element is rendered in page:"+requestUniqueId+" element:"+element);
		}
		// Add to the pages
		if (pages.ContainsKey(requestUniqueId) == false) {
			pages.JPut(requestUniqueId, new List<BaseUpdateableElement>());
		}
		pages.JGet(requestUniqueId).JAdd(element);
		// Add to the elements
		string id = element.GetUpdaterId(requestUniqueId);
		if (elements.ContainsKey(id) == false) {
			elements.JPut(id, new List<string>());
		}
		elements.JGet(id).JAdd(requestUniqueId);
		// The request needs to be tracked
		isKeepaliveReceived.JPut(requestUniqueId, true);

		if (awaitingNotifications.ContainsKey(requestUniqueId) == false) {
			awaitingNotifications.JPut(requestUniqueId, new List<UpdateEvent>());
		}
		// If the Cleaner isn't running, then we schedule it to clear this request if failing
		if (isScheduled == false) {
			if (logMINOR) {
				Logger.Minor(this, "Cleaner is queued(1) time:" + Java.CurrentTimeMillis());
			}
			cleaner.QueueTimedJob(cleanerTask, "cleanerTask", GetDelayInMs(), false, true);
			isScheduled = true;
		}
	}

	/**
	 * Returns the element's current state.
	 * 
	 * @param requestId
	 *            - The requestId that needs the element.
	 * @param id
	 *            - The element's id
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual BaseUpdateableElement GetRenderedElement(string requestId, string id) {
		if(logMINOR){
			Logger.Minor(this, "Getting element data for element:"+id+" in page:"+requestId);
		}
		if (pages.JGet(requestId) != null) foreach (BaseUpdateableElement element in pages.JGet(requestId)) {
			if (element.GetUpdaterId(requestId).JCompareTo(id) == 0) {
				element.UpdateState(false);
				return element;
			}
		}
		Logger.Error(this, "Could not find data for the element requested. requestId:"+requestId+" id:"+id+" pages:"+pages+" keepaliveReceived:"+isKeepaliveReceived);
		return null;
	}

	/**
	 * Fails a request and copies all notifications directed to it to another request. It is invoked when a leadership change occurs.
	 * 
	 * @param originalRequestId
	 *            - The failing leader's id
	 * @param newRequestId
	 *            - The new leader's id
	 * @return Was the failover successful?
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool Failover(string originalRequestId, string newRequestId) {
		if (logMINOR) {
			Logger.Minor(this, "Failover, original:" + originalRequestId + " new:" + newRequestId);
		}
		if (awaitingNotifications.ContainsKey(originalRequestId)) {
			awaitingNotifications.JPut(newRequestId, awaitingNotifications.JRemove(originalRequestId));
			if (logMINOR) {
				Logger.Minor(this, "copied " + awaitingNotifications.JGet(newRequestId).Size() + " notification:" + awaitingNotifications.JGet(newRequestId));
			}
			Monitor.PulseAll(this);
			return true;
		} else {
			if (logMINOR) {
				Logger.Minor(this, "Does not contains key");
			}
			return false;
		}
	}

	/**
	 * The request leaves, so it needs to be deleted
	 * 
	 * @param requestId
	 *            - The id of the request that is leaving
	 * @return Was a request deleted?
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool Leaving(string requestId) {
		return DeleteRequest(requestId);
	}

	/**
	 * A keepalive received.
	 * 
	 * @param requestId
	 *            - The id of the request that sent the keepalive
	 * @return Was it successful?
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool KeepAliveReceived(string requestId) {
		if(logMINOR){
			Logger.Minor(this, "Keepalive is received for page:"+requestId);
		}
		// If the request is already deleted, then fail
		if (isKeepaliveReceived.ContainsKey(requestId) == false) {
			if(logMINOR){
				Logger.Minor(this, "Keepalive failed");
			}
			return false;
		}
		isKeepaliveReceived.JPut(requestId, true);
		isFirstKeepaliveReceived.JPut(requestId, true);
		Monitor.PulseAll(this);
		return true;
	}

	/**
	 * Waits and return the next notification. Calling this method setup the notification list.
	 * 
	 * @param requestId
	 *            - The id of the request
	 * @return The next notification when present
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual UpdateEvent GetNextNotification(string requestId) {
		if (logMINOR) {
			Logger.Minor(this, "Polling for notification:" + requestId);
		}
		while (awaitingNotifications.JGet(requestId) != null && awaitingNotifications.JGet(requestId).JIsEmpty() || // No notifications
				(awaitingNotifications.JGet(requestId) != null && !awaitingNotifications.JGet(requestId).JIsEmpty() && isFirstKeepaliveReceived.ContainsKey(awaitingNotifications.JGet(requestId).JGet(0).requestId)==false)) { // Not asked us yet
			try {
				Monitor.Wait(this);
			} catch (ThreadInterruptedException ie) {
				return null;
			}
		}
		if (awaitingNotifications.JGet(requestId) == null) {
			return null;
		}
		if (logMINOR) {
			Logger.Minor(this, "Getting notification, notification:" + awaitingNotifications.JGet(requestId).JGet(0) + ",remaining:" + (awaitingNotifications.JGet(requestId).Size() - 1));
		}
		return awaitingNotifications.JGet(requestId).JRemove(0);
	}

	/** Returns the cleaner's delay in ms */
	private int GetDelayInMs() {
		return (int) (UpdaterConstants.KEEPALIVE_INTERVAL_SECONDS * 1000 * 2.1);
	}

	/**
	 * Deletes a request either because of failing or leaving
	 * 
	 * @param requestId
	 *            - The id of the request
	 * @return Was a request deleted?
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool DeleteRequest(string requestId) {
		if (logMINOR) {
			Logger.Minor(this, "DeleteRequest with requestId:" + requestId);
		}
		if (isKeepaliveReceived.ContainsKey(requestId) == false) {
			if (logMINOR) {
				Logger.Minor(this, "Request already cleaned, doing nothing");
			}			
			return false;
		}
		isKeepaliveReceived.JRemove(requestId);
		isFirstKeepaliveReceived.JRemove(requestId);
		// Iterate over all the pushed elements present on the page
		foreach (BaseUpdateableElement element in new List<BaseUpdateableElement>(pages.JGet(requestId))) {
			pages.JGet(requestId).JRemove(element);
			// FIXME why can't we just unconditionally remove(requestId) at the end?
			if (pages.JGet(requestId).JIsEmpty()) {
				pages.JRemove(requestId);
			}
			string id = element.GetUpdaterId(requestId);
			elements.JGet(id).JRemove(requestId);
			if (elements.JGet(id).JIsEmpty()) {
				elements.JRemove(id);
			}
			element.Dispose();
			// Delete all notification originated from the deleted element
			foreach (string events in awaitingNotifications.Keys) {
				foreach (UpdateEvent updateEvent in new List<UpdateEvent>(awaitingNotifications.JGet(events))) {
					if (updateEvent.requestId.JCompareTo(requestId) == 0) {
						awaitingNotifications.JGet(events).JRemove(updateEvent);
					}
				}
			}
		}
		awaitingNotifications.JRemove(requestId);
		return true;
	}

	/** An event that tells the client what and how it should be updated */
	public partial class UpdateEvent {
	internal PushDataManager outer;

		internal string	requestId;
		internal string	elementId;

		internal UpdateEvent(PushDataManager outer, string requestId, string elementId) { this.outer = outer;
			this.requestId = requestId;
			this.elementId = elementId;
		}

		public virtual string GetRequestId() {
			return requestId;
		}

		public virtual string GetElementId() {
			return elementId;
		}

		public bool Equals(object obj) {
			if (obj == this) return true;
			if (obj is UpdateEvent) {
				UpdateEvent o = (UpdateEvent) obj;
				if (o.GetRequestId().JCompareTo(requestId) == 0 && o.GetElementId().JCompareTo(elementId) == 0) {
					return true;
				}
			}
			return false;
		}
		
		public int GetHashCode() {
			return requestId.GetHashCode() + elementId.GetHashCode();
		}

		public override string ToString() {
			return "UpdateEvent[requestId=" + requestId + ",elementId=" + elementId + "]";
		}
	}

	/** A task for the Cleaner, that periodically checks for failed requests. */
	public partial class CleanerTimerTask : IRunnable {
	internal PushDataManager outer;
	internal CleanerTimerTask(PushDataManager outer) { this.outer = outer; }

		public virtual void Run() {
			lock (outer) {
				if (logMINOR) {
					Logger.Minor(this, "Cleaner running:" + outer.isKeepaliveReceived);
				}
				outer.isScheduled = false;
				foreach (KeyValuePair<string, bool> entry in new JavaHashMap<string, bool>(outer.isKeepaliveReceived)) {
					if (entry.GetValue() == false) {
						if (logMINOR) {
							Logger.Minor(this, "Cleaner cleaned request:" + entry.GetKey());
						}
						outer.DeleteRequest(entry.GetKey());
					} else {
						if (logMINOR) {
							Logger.Minor(this, "Cleaner reseted request:" + entry.GetKey());
						}
						outer.isKeepaliveReceived.JPut(entry.GetKey(), false);
					}
				}
				if (!outer.isKeepaliveReceived.JIsEmpty()) {
					if (logMINOR) {
						Logger.Minor(this, "Cleaner is queued(2) time:" + Java.CurrentTimeMillis());
					}
					outer.cleaner.QueueTimedJob(outer.cleanerTask, "cleanerTask", outer.GetDelayInMs(), false, true);
					outer.isScheduled = true;
				}
			}
		}
	}
}
