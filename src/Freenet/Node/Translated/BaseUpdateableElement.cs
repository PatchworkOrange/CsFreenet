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

/** This abstract Node is the ancestor of all pushed elements. */
public abstract partial class BaseUpdateableElement : HTMLNode {

	/** The context of the request */
	protected internal IToadletContext	ctx;

	public BaseUpdateableElement(string name, IToadletContext ctx) : this(name, new string[] {}, new string[] {}, ctx) {
	}

	public BaseUpdateableElement(string name, string attributeName, string attributeValue, IToadletContext ctx) : this(name, new string[] { attributeName }, new string[] { attributeValue }, ctx) {
	}

	public BaseUpdateableElement(string name, string[] attributeNames, string[] attributeValues, IToadletContext ctx) : base(name, attributeNames, attributeValues) {
		this.ctx = ctx;
	}

	/** Initializes the Node. It needs to be invoked from the constructor */
	protected internal virtual void Init(bool pushed) {
		// We set the id to easily find the element
		AddAttribute("id", GetUpdaterId(ctx.GetUniqueId()));
		// Updates the state, so the resulting page will have the actual state and content
		UpdateState(true);
		// Notifies the manager that the element has been rendered
		if(pushed)
			((SimpleToadletServer) ctx.GetContainer()).GetPushDataManager().ElementRendered(ctx.GetUniqueId(), this);
	}

	/**
	 * Updates the state of the Node. The children should be removed and recreated.
	 * 
	 * @param initial
	 *            - If this is the first update
	 */
	public abstract void UpdateState(bool initial);

	/** Returns the id, that identifies the element. It can depend on the request, but it might not use it. 
	 * It should not change e.g. when we follow a redirect as it is used in internal structures to identify the element. */
	public abstract string GetUpdaterId(string requestId);

	/** Returns the type of the client-side updater. */
	public abstract string GetUpdaterType();

	/** Disposes the Node */
	public abstract void Dispose();
}
