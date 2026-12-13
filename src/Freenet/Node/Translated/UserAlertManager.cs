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

namespace Freenet.Node.UserAlerts;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Collection of UserAlert's.
 */
public partial class UserAlertManager : IComparer<IUserAlert> {
	// No point keeping them sorted as some alerts can change priority.
	private readonly ISet<IUserAlert> alerts;
	private readonly NodeClientCore core;
	private readonly ISet<FCPConnectionHandler> subscribers;
	private readonly IDictionary<IUserEvent.Type, IUserEvent> events;
	private readonly ISet<IUserEvent.Type> unregisteredEventTypes;
	private long lastUpdated;

	public UserAlertManager(NodeClientCore core) {
		this.core = core;
		alerts = new HashSet<IUserAlert>();
		subscribers = new CopyOnWriteArraySet<FCPConnectionHandler>();
		events = new JavaHashMap<IUserEvent.Type, IUserEvent>();
		unregisteredEventTypes = new HashSet<IUserEvent.Type>();
		lastUpdated = Java.CurrentTimeMillis();
	}

	public virtual void Register(IUserAlert alert) {
		if(alert is IUserEvent)
			Register((IUserEvent) alert);
		lock (alerts) {
			if (!alerts.JContains(alert)) {
				alerts.JAdd(alert);
				lastUpdated = Java.CurrentTimeMillis();
				NotifySubscribers(alert);
			}
		}
	}

	public virtual void Register(IUserEvent @event) {
		// The event is ignored if it has been indefinitely unregistered
		lock (unregisteredEventTypes) {
			if(unregisteredEventTypes.JContains(@event.GetEventType()))
				return;
		}
		// Only the latest event is displayed as an alert
		lock (events) {
			IUserEvent lastEvent = events.JGet(@event.GetEventType());
			lock (alerts) {
				if (lastEvent != null)
					alerts.JRemove(lastEvent);
				alerts.JAdd(@event);
			}
			events.JPut(@event.GetEventType(), @event);
			lastUpdated = Java.CurrentTimeMillis();
			NotifySubscribers(@event);
		}
	}

	private void NotifySubscribers(IUserAlert alert) {
		// Run off-thread, because of locking, and because client
		// callbacks may take some time
		core.GetClientContext().GetMainExecutor().Execute(new Runnable(() => {
				foreach (FCPConnectionHandler subscriber in subscribers)
					subscriber.Send(alert.GetFCPMessage());
			}), "UserAlertManager callback executor");
	}

	public virtual void Unregister(IUserAlert alert) {
		if(alert == null) return;
		if(alert is IUserEvent)
			Unregister(((IUserEvent)alert).GetEventType());
		lock (alerts) {
			alerts.JRemove(alert);
		}
	}

	public virtual void Unregister(IUserEvent.Type eventType) {
		if(eventType.UnregisterIndefinitely())
			lock (unregisteredEventTypes) {
				unregisteredEventTypes.JAdd(eventType);
			}
		lock (events) {
			IUserEvent latestEvent;
			latestEvent = events.JRemove(eventType);
			if(latestEvent != null)
				lock (alerts) {
					alerts.JRemove(latestEvent);
				}
		}
	}

	/**
	 * Tries to find the user alert with the given hash code and dismisses it,
	 * if found.
	 * 
	 * @see #unregister(UserAlert)
	 * @param alertHashCode
	 *            The hash code of the user alert to dismiss
	 */
	public virtual void DismissAlert(int alertHashCode) {
		IUserAlert[] userAlerts = GetAlerts();
		foreach (IUserAlert userAlert in userAlerts) {
			if (userAlert.GetHashCode() == alertHashCode) {
				if (userAlert.UserCanDismiss()) {
					if (userAlert.ShouldUnregisterOnDismiss()) {
						userAlert.OnDismiss();
						Unregister(userAlert);
					} else {
						userAlert.IsValid(false);
					}
				}
			}
		}
	}

	public virtual IUserAlert[] GetAlerts() {
		IUserAlert[] a;
		lock (alerts) {
			a = alerts.JToArray<IUserAlert>();
		}
		JavaArrays.Sort(a, this);
		return a;
	}

	public virtual int Compare(IUserAlert a0, IUserAlert a1) {
		if(a0 == a1) return 0; // common case, also we should be consistent with == even with proxyuseralert's
		short prio0 = a0.GetPriorityClass();
		short prio1 = a1.GetPriorityClass();
		if(prio0 - prio1 == 0) {
			bool isEvent0 = a0.IsEventNotification();
			bool isEvent1 = a1.IsEventNotification();
			if(isEvent0 && !isEvent1) return 1;
			if((!isEvent0) && isEvent1) return -1;
			// First go by class
			int classHash0 = a0.GetType().GetHashCode();
			int classHash1 = a1.GetType().GetHashCode();
			if(classHash0 > classHash1) return 1;
			else if(classHash0 < classHash1) return -1;
			// Then go by time (newest first)
			if(a0.GetUpdatedTime() < a1.GetUpdatedTime()) return 1;
			else if(a0.GetUpdatedTime() > a1.GetUpdatedTime()) return -1;
			// And finally by object hashCode
			int hash0 = a0.GetHashCode();
			int hash1 = a1.GetHashCode();
			if(hash0 > hash1) return 1;
			if(hash1 > hash0) return -1;
			return 0;
		} else {
			if(prio0 > prio1) return 1;
			else return -1;
		}
	}

	public virtual HTMLNode CreateAlerts() {
		return CreateAlerts(true);
	}

	/**
	 * Write the alerts as HTML.
	 */
	public virtual HTMLNode CreateAlerts(bool showOnlyErrors) {
		HTMLNode alertsNode = new HTMLNode("div");
		int totalNumber = 0;
		foreach (IUserAlert alert in GetAlerts()) {
			if(showOnlyErrors && alert.GetPriorityClass() > IUserAlert.ERROR)
				continue;
			if (!alert.IsValid())
				continue;
			totalNumber++;
			alertsNode.AddChild("a", "name", alert.Anchor());
			if(showOnlyErrors) {
				// Paranoia. Don't break the web interface no matter what.
				try {
					alertsNode.AddChild(RenderAlert(alert));
				} catch (Exception t) {
					Logger.Error(this, "FAILED TO RENDER ALERT: "+alert+" : "+t, t);
				}
			} else {
				// Alerts toadlet itself can error, that's OK.
				alertsNode.AddChild(RenderAlert(alert));
			}
		}
		if (totalNumber == 0) {
			return new HTMLNode("#", "");
		}
		return alertsNode;
	}
	
	/**
	 * Renders the given alert and returns the rendered HTML node.
	 * 
	 * @param userAlert
	 *            The user alert to render
	 * @return The rendered HTML node
	 */
	public virtual HTMLNode RenderAlert(IUserAlert userAlert) {
		HTMLNode userAlertNode = null;
		short level = userAlert.GetPriorityClass();
		userAlertNode = new HTMLNode("div", "class", "infobox infobox-"+GetAlertLevelName(level));

		userAlertNode.AddChild("div", "class", "infobox-header", userAlert.GetTitle());
		HTMLNode alertContentNode = userAlertNode.AddChild("div", "class", "infobox-content");
		alertContentNode.AddChild(userAlert.GetHTMLText());
		alertContentNode.AddChild(RenderDismissButton(userAlert, null));

		return userAlertNode;
	}

	public virtual HTMLNode RenderDismissButton(IUserAlert userAlert, string redirectToAfterDisable) {
		HTMLNode result = new HTMLNode("div");
		if (userAlert.UserCanDismiss()) {
			HTMLNode dismissFormNode = result.AddChild("form", new string[] { "action", "method" }, new string[] { "/alerts/", "post" }).AddChild("div");
			dismissFormNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "disable", JavaString.ValueOf(userAlert.GetHashCode()) });
			dismissFormNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "formPassword", core.GetFormPassword() });
			dismissFormNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "dismiss-user-alert", userAlert.DismissButtonText() });
			
			if (redirectToAfterDisable != null) {
				dismissFormNode.AddChild("input",
					new string[] { "type", "name", "value" },
					new string[] { "hidden", "redirectToAfterDisable", redirectToAfterDisable });
			}
		}
		return result;
	}

	private string GetAlertLevelName(short level) {
		if (level <= IUserAlert.CRITICAL_ERROR)
			return "error";
		else if (level <= IUserAlert.ERROR)
			return "alert";
		else if (level <= IUserAlert.WARNING)
			return "warning";
		else if (level <= IUserAlert.MINOR)
			return "minor";
		else {
			Logger.Error(this, "Unknown alert level: "+level, new Exception("debug"));
			return "error";
		}
	}

	public virtual HTMLNode CreateSummary() {
		// This method is called by the toadlets when they want to show
		// a summary of alerts. With a status bar, we only show full errors here.
		return CreateAlerts(true);
	}
	
	internal static readonly HTMLNode ALERTS_LINK = new HTMLNode("a", "href", "/alerts/").SetReadOnly();

	/**
	 * Write the alert summary as HTML to a StringBuilder
	 */
	public virtual HTMLNode CreateSummary(bool oneLine) {
		short highestLevel = 99;
		int numberOfCriticalError = 0;
		int numberOfError = 0;
		int numberOfWarning = 0;
		int numberOfMinor = 0;
		int totalNumber = 0;
		foreach (IUserAlert alert in GetAlerts()) {
			if (!alert.IsValid())
				continue;
			short level = alert.GetPriorityClass();
			if (level < highestLevel)
				highestLevel = level;
			if (level <= IUserAlert.CRITICAL_ERROR)
				numberOfCriticalError++;
			else if (level <= IUserAlert.ERROR)
				numberOfError++;
			else if (level <= IUserAlert.WARNING)
				numberOfWarning++;
			else if (level <= IUserAlert.MINOR)
				numberOfMinor++;
			totalNumber++;
		}

		if(numberOfMinor == 0 && numberOfWarning == 0 && oneLine)
			return null;

		if (totalNumber == 0)
			return new HTMLNode("#", "");

		bool separatorNeeded = false;
		string separator = oneLine?", ":" | ";
		int messageTypes=0;
		StringBuilder alertSummaryString = new StringBuilder(1024);
		if (numberOfCriticalError != 0 && !oneLine) {
			alertSummaryString.Append(L10n("criticalErrorCountLabel")).Append(' ').Append(numberOfCriticalError);
			separatorNeeded = true;
			messageTypes++;
		}
		if (numberOfError != 0 && !oneLine) {
			if (separatorNeeded)
				alertSummaryString.Append(separator);
			alertSummaryString.Append(L10n("errorCountLabel")).Append(' ').Append(numberOfError);
			separatorNeeded = true;
			messageTypes++;
		}
		if (numberOfWarning != 0) {
			if (separatorNeeded)
				alertSummaryString.Append(separator);
			if(oneLine) {
			alertSummaryString.Append(numberOfWarning).Append(' ').Append(L10n("warningCountLabel").JReplace(":", ""));
			} else {
				alertSummaryString.Append(L10n("warningCountLabel")).Append(' ').Append(numberOfWarning);
			}
			separatorNeeded = true;
			messageTypes++;
		}
		if (numberOfMinor != 0) {
			if (separatorNeeded)
				alertSummaryString.Append(separator);
			if(oneLine) {
				alertSummaryString.Append(numberOfMinor).Append(' ').Append(L10n("minorCountLabel").JReplace(":", ""));
			} else {
				alertSummaryString.Append(L10n("minorCountLabel")).Append(' ').Append(numberOfMinor);
			}
			separatorNeeded = true;
			messageTypes++;
		}
		if (messageTypes != 1 && !oneLine) {
			if (separatorNeeded)
				alertSummaryString.Append(separator);
			alertSummaryString.Append(L10n("totalLabel")).Append(' ').Append(totalNumber);
		}
		HTMLNode summaryBox = null;

		string classes = oneLine?"alerts-line contains-":"infobox infobox-";

		if (highestLevel <= IUserAlert.CRITICAL_ERROR && !oneLine)
			summaryBox = new HTMLNode("div", "class", classes + "error");
		else if (highestLevel <= IUserAlert.ERROR && !oneLine)
			summaryBox = new HTMLNode("div", "class", classes + "alert");
		else if (highestLevel <= IUserAlert.WARNING)
			summaryBox = new HTMLNode("div", "class", classes + "warning");
		else if (highestLevel <= IUserAlert.MINOR)
			summaryBox = new HTMLNode("div", "class", classes + "information");
		summaryBox.AddChild("div", "class", "infobox-header", L10n("alertsTitle"));
		HTMLNode summaryContent = summaryBox.AddChild("div", "class", "infobox-content");
		if(!oneLine) {
			summaryContent.AddChild("#", alertSummaryString.ToString() + separator + " ");
			NodeL10n.GetBase().AddL10nSubstitution(summaryContent, "UserAlertManager.alertsOnAlertsPage",
				new string[] { "link" }, new HTMLNode[] { ALERTS_LINK });
		} else {
			summaryContent.AddChild("a", "href", "/alerts/", NodeL10n.GetBase().GetString("StatusBar.alerts") + " " + alertSummaryString.ToString());
		}
		summaryBox.AddAttribute("id", "messages-summary-box");
		return summaryBox;
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("UserAlertManager."+key);
	}

	public virtual void DumpEvents(HashSet<string> toDump) {
		// An iterator might be faster, but we don't want to call methods on the alert within the lock.
		foreach (IUserAlert alert in GetAlerts()) {
			if(!alert.IsEventNotification()) continue;
			if(!toDump.JContains(alert.Anchor())) continue;
			Unregister(alert);
			alert.OnDismiss();
		}
	}

	public virtual void Watch(FCPConnectionHandler subscriber) {
		subscribers.JAdd(subscriber);
		// Run off-thread, because of locking, and because client
		// callbacks may take some time
		core.GetClientContext().GetMainExecutor().Execute(new Runnable(() => {
				foreach (IUserAlert alert in GetAlerts())
					if(alert.IsValid())
						subscriber.Send(alert.GetFCPMessage());
			}), "UserAlertManager callback executor");
		subscribers.JAdd(subscriber);
	}

	public virtual void Unwatch(FCPConnectionHandler subscriber) {
		subscribers.JRemove(subscriber);
	}

	//Formats a Unix timestamp according to RFC 3339
	

	

	

	

}
