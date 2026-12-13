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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class SubscribeUSK : IUSKProgressCallback {

	// FIXME allow client to specify priorities
	internal FCPConnectionHandler handler;
	internal string identifier;
	internal NodeClientCore core;
	internal bool dontPoll;
	internal short prio;
	internal short prioProgress;
	internal USK usk;
	internal IUSKCallback toUnsub;
	
	public SubscribeUSK(SubscribeUSKMessage message, NodeClientCore core, FCPConnectionHandler handler) {
		this.handler = handler;
		this.dontPoll = message.dontPoll;
		this.identifier = message.identifier;
		this.core = core;
		this.usk = message.key;
		prio = message.prio;
		prioProgress = message.prioProgress;
		handler.AddUSKSubscription(identifier, this);
		if((!message.dontPoll) && message.sparsePoll)
			toUnsub = core.GetUskManager().SubscribeSparse(message.key, this, message.ignoreUSKDatehints,
					handler.GetRebootClient().LowLevelClient(message.realTimeFlag));
		else {
			core.GetUskManager().Subscribe(message.key, this, !message.dontPoll, message.ignoreUSKDatehints,
					handler.GetRebootClient().LowLevelClient(message.realTimeFlag));
			toUnsub = this;
		}
	}

	public virtual void OnFoundEdition(long l, USK key, ClientContext context, bool wasMetadata, short codec, byte[] data, bool newKnownGood, bool newSlotToo) {
		if(handler.IsClosed()) {
			core.GetUskManager().Unsubscribe(key, toUnsub);
			return;
		}
		//if(newKnownGood && !newSlotToo) return;
		FCPMessage msg = new SubscribedUSKUpdate(identifier, l, key, newKnownGood, newSlotToo);
		handler.Send(msg);
	}

	public virtual short GetPollingPriorityNormal() {
		return prio;
	}

	public virtual short GetPollingPriorityProgress() {
		return prioProgress;
	}

	public virtual void Unsubscribe() {
		core.GetUskManager().Unsubscribe(usk, toUnsub);
	}

	public virtual void OnSendingToNetwork(ClientContext context) {
		handler.Send(new SubscribedUSKSendingToNetworkMessage(identifier));
	}

	public virtual void OnRoundFinished(ClientContext context) {
		handler.Send(new SubscribedUSKRoundFinishedMessage(identifier));
	}

}
