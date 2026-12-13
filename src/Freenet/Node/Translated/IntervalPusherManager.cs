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

/** This manager object will push elements at a fixed interval */
public partial class IntervalPusherManager {

	/** The interval when the elements will be pushed */
	private static readonly int			REFRESH_PERIOD	= 10000;

	/** The PushDataManager object */
	private readonly PushDataManager		pushDataManager;

	/** The Ticker to schedule the interval */
	private readonly ITicker				ticker;

	/** The job, that will refresh the elements */
	private IRunnable					refresherJob;
	
	/** The elements that are pushed at a fixed interval */
	private IList<BaseUpdateableElement>	elements		= new CopyOnWriteArrayList<BaseUpdateableElement>();

	/**
	 * Constructor
	 * 
	 * @param ticker
	 *            - The Ticker
	 * @param pushDataManager
	 *            - The PushDataManager
	 */
	public IntervalPusherManager(ITicker ticker, PushDataManager pushDataManager) { this.refresherJob = 
		new Runnable_Anon1(this);
		this.ticker = ticker;
		this.pushDataManager = pushDataManager;
	}

	/**
	 * Registers an element to be pushed at a fixed interval
	 * 
	 * @param element
	 *            - The element
	 */
	public virtual void RegisterUpdateableElement(BaseUpdateableElement element) {
		bool needsStart = false;
		if (elements.JIsEmpty()) {
			needsStart = true;
		}
		elements.JAdd(element);
		// If this is the first element, then it starts the ticker
		if (needsStart) {
			ticker.QueueTimedJob(refresherJob, "Stats refresher", REFRESH_PERIOD, false, true);
		}
	}

	/**
	 * Removes the element from interval pushing
	 * 
	 * @param element
	 *            - The element to be removed
	 */
	public virtual void DeregisterUpdateableElement(BaseUpdateableElement element) {
		elements.JRemove(element);
	}


	public partial class Runnable_Anon1 : IRunnable {
	internal IntervalPusherManager outer;

		internal Runnable_Anon1(IntervalPusherManager outer) : base() { this.outer = outer; }

		
		public virtual void Run() {
			// Updating
			foreach (BaseUpdateableElement element in outer.elements) {
				outer.pushDataManager.UpdateElement(element.GetUpdaterId(null));
			}
			
			// If there are more elements, it reschedules
			if (!outer.elements.JIsEmpty()) {
				outer.ticker.QueueTimedJob(this, "Stats refresher", REFRESH_PERIOD, false, true);
			}
		}
	
	}
}
