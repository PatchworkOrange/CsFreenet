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
using Type = Freenet.Node.UserAlerts.IUserEvent.Type;

namespace Freenet.Node.UserAlerts;

public abstract partial class StoringUserEvent<T> : AbstractUserEvent where T : StoringUserEvent<T> {

	protected internal readonly IDictionary<string, T> events;

	protected internal StoringUserEvent(IDictionary<string, T> events) {
		this.events = events;
	}

	protected internal StoringUserEvent(Type eventType, bool userCanDismiss, string title, string text,
			string shortText, HTMLNode htmlText, short priorityClass,
			bool valid, string dismissButtonText,
			bool shouldUnregisterOnDismiss, object userIdentifier, IDictionary<string, T> events) : base(eventType, userCanDismiss, title, text, shortText, htmlText, priorityClass,
				valid, dismissButtonText, shouldUnregisterOnDismiss,
				userIdentifier) {
		this.events = events;
	}

	public abstract string GetEventText();
	public abstract HTMLNode GetEventHTMLText();

	public override HTMLNode GetHTMLText() {
		HTMLNode text = new HTMLNode("div");
		lock (events) {
			foreach (StoringUserEvent<T> @event in events.Values) {
				text.AddChild(@event.GetEventHTMLText());
			}
		}
		return text;
	}

	public override FCPMessage GetFCPMessage() {
		return new FeedMessage(GetEventText(), GetEventText(), GetEventText(), GetPriorityClass(), GetUpdatedTime());
	}

	public override void OnDismiss() {
		lock (events) {
			for(IRemovableIterator<T> iter = events.ValuesIterator(); iter.HasNext();) {
				T @event = iter.Next();
				@event.OnEventDismiss();
				iter.Remove();
			}
		}
	}

	public override bool IsValid() {
		bool valid;
		lock (events) {
			valid = !events.JIsEmpty();
		}
		return valid;
	}

	public abstract void OnEventDismiss();

}
