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

/**
 * ProxyUserAlert - a UserAlert implementation that has a pointer to another UA.
 * It can be set to null, in which case it is disabled, or to another UA. Thus we can
 * have a bunch of UAs and switch between them knowing that more than one will never
 * be displayed at the same time.
 */
public partial class ProxyUserAlert : AbstractUserAlert {

	private IUserAlert alert;
	private readonly UserAlertManager uam;
	private readonly bool autoRegister;
	
	public ProxyUserAlert(UserAlertManager uam, bool autoRegister) {
		this.uam = uam;
		this.autoRegister = autoRegister;
	}
	
	public virtual void SetAlert(IUserAlert a) {
		IUserAlert old = alert;
		alert = a;
		if(autoRegister) {
			if(old == null && alert != null)
				uam.Register(this);
		}
		if(autoRegister) {
			if(alert == null)
				uam.Unregister(this);
		}
	}
	
	public override bool UserCanDismiss() {
		return alert.UserCanDismiss();
	}

	public override string GetTitle() {
		return alert.GetTitle();
	}

	public override string GetText() {
		return alert.GetText();
	}

	public override HTMLNode GetHTMLText() {
		return alert.GetHTMLText();
	}

	public override short GetPriorityClass() {
		return alert.GetPriorityClass();
	}

	public override bool IsValid() {
		return alert != null && alert.IsValid();
	}

	public override void IsValid(bool validity) {
		if(alert != null)
			alert.IsValid(validity);
	}

	public override string DismissButtonText() {
		return alert.DismissButtonText();
	}

	public override bool ShouldUnregisterOnDismiss() {
		return alert.ShouldUnregisterOnDismiss();
	}

	public override void OnDismiss() {
		if(alert != null) alert.OnDismiss();
	}

	public override string Anchor() {
		return "anchor:"+JavaString.ValueOf(GetHashCode());
	}

	public override string GetShortText() {
		return alert.GetShortText();
	}

	public override bool IsEventNotification() {
		if(alert == null) return false;
		return alert.IsEventNotification();
	}

}
