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

/*
 * freenet - AbstractUserAlert.java Copyright © 2007 David Roden
 * 
 * This program is free software; you can redistribute it and/or modify it under
 * the terms of the GNU General Public License as published by the Free Software
 * Foundation; either version 2 of the License, or (at your option) any later
 * version.
 * 
 * This program is distributed in the hope that it will be useful, but WITHOUT
 * ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
 * FOR A PARTICULAR PURPOSE. See the GNU General Public License for more
 * details.
 * 
 * You should have received a copy of the GNU General Public License along with
 * this program; if not, write to the Free Software Foundation, Inc., 59 Temple
 * Place - Suite 330, Boston, MA 02111-1307, USA.
 */

/**
 * Abstract base implementation of a {@link UserAlert}.
 * 
 * @author David &lsquo;Bombe&rsquo; Roden &lt;bombe@freenetproject.org&gt;
 * @version $Id$
 */
public abstract partial class AbstractUserAlert : IUserAlert {

	private readonly bool userCanDismiss;
	private readonly string title;
	private readonly string text;
	private readonly string shortText;
	private readonly HTMLNode htmlText;
	private readonly short priorityClass;
	protected internal bool valid;
	private readonly string dismissButtonText;
	private readonly bool shouldUnregisterOnDismiss;
	private readonly object userIdentifier;
	private readonly long creationTime;

	protected internal AbstractUserAlert() {
		this.userCanDismiss = false;
		this.title = null;
		this.text = null;
		this.htmlText = null;
		this.priorityClass = 0;
		this.valid = true;
		this.dismissButtonText = null;
		this.shouldUnregisterOnDismiss = false;
		this.userIdentifier = null;
		this.shortText = null;
		creationTime = Java.CurrentTimeMillis();
	}

	protected internal AbstractUserAlert(bool userCanDismiss, string title, string text, string shortText, HTMLNode htmlText, short priorityClass, bool valid, string dismissButtonText, bool shouldUnregisterOnDismiss, object userIdentifier) {
		this.userCanDismiss = userCanDismiss;
		this.title = title;
		this.text = text;
		this.shortText = shortText;
		this.htmlText = htmlText;
		this.priorityClass = priorityClass;
		this.valid = valid;
		this.dismissButtonText = dismissButtonText;
		this.shouldUnregisterOnDismiss = shouldUnregisterOnDismiss;
		this.userIdentifier = userIdentifier;
		creationTime = Java.CurrentTimeMillis();
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual bool UserCanDismiss() {
		return userCanDismiss;
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual string GetTitle() {
		return title;
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual string GetText() {
		return text;
	}
	
	public virtual string GetShortText() {
		return shortText;
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual HTMLNode GetHTMLText() {
		return htmlText;
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual short GetPriorityClass() {
		return priorityClass;
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual bool IsValid() {
		return valid;
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual void IsValid(bool valid) {
		if (UserCanDismiss()) {
			this.valid = valid;
		}
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual string DismissButtonText() {
		return dismissButtonText;
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual bool ShouldUnregisterOnDismiss() {
		return shouldUnregisterOnDismiss;
	}

	/**
	 * {@inheritDoc}
	 */
	public virtual void OnDismiss() {
	}

	public virtual string Anchor() {
		return JavaString.ValueOf(GetHashCode());
	}

	public virtual bool IsEventNotification() {
		return false;
	}

	public virtual bool IsEvent() {
		return false;
	}

	public virtual long GetUpdatedTime() {
		return creationTime;
	}

	public virtual FCPMessage GetFCPMessage() {
		return new FeedMessage(GetTitle(), GetShortText(), GetText(), GetPriorityClass(), GetUpdatedTime());
	}

}
