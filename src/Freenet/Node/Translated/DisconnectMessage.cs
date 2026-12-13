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

namespace Freenet.Clients.Fcp;

/*
 * This code is part of Freenet. It is distributed under the GNU General Public
 * License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL.
 */
/**
 * Message that disconnects a client.
 *
 * @author <a href="mailto:bombe@freenetproject.org">David ‘Bombe’ Roden</a>
 */
public partial class DisconnectMessage : FCPMessage {

	/** The name of this message. */
	public const string NAME = "Disconnect";

	/**
	 * Creates a new disconnect message.
	 *
	 * @param simpleFieldSet
	 *            The field set to create the message from
	 */
	public DisconnectMessage(SimpleFieldSet simpleFieldSet) {
		/* do nothing. */
	}

	/**
	 * {@inheritDoc}
	 *
	 * @see freenet.clients.fcp.FCPMessage#getFieldSet()
	 */
	public override SimpleFieldSet GetFieldSet() {
		return new SimpleFieldSet(true);
	}

	/**
	 * {@inheritDoc}
	 *
	 * @see freenet.clients.fcp.FCPMessage#getName()
	 */
	public override string GetName() {
		return NAME;
	}

	/**
	 * {@inheritDoc}
	 *
	 * @see freenet.clients.fcp.FCPMessage#run(freenet.clients.fcp.FCPConnectionHandler,
	 *      freenet.node.Node)
	 */
	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		handler.Close();
	}

}
