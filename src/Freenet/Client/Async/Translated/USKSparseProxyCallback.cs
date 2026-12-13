using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/** Proxy class to only pass through latest-slot updates after an onRoundFinished().
 * Note that it completely ignores last-known-good updates.
 * @author toad
 */
public class USKSparseProxyCallback : IUSKProgressCallback {

	internal IUSKCallback target;
	internal USK key;

	private long lastEdition;
	private long lastSent;
	private bool lastMetadata;
	private short lastCodec;
	private byte[] lastData;
	private bool lastWasKnownGoodToo;
	private bool roundFinished;
	
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(USKSparseProxyCallback));


	public USKSparseProxyCallback(IUSKCallback cb, USK key) {
		target = cb;
		lastEdition = -1; // So we see the first one even if it's 0
		lastSent = -1;
		this.key = key;
		if(logMINOR) Logger.Minor(this, "Creating sparse proxy callback "+this+" for "+cb+" for "+key);
	}

	public virtual void OnFoundEdition(long l, USK key, 
			ClientContext context, bool metadata, short codec, byte[] data,
			bool newKnownGood, bool newSlotToo) {
		lock (this) {
			if(l < lastEdition) {
				if(!roundFinished) return;
				if(!newKnownGood) return;
			} else if(l == lastEdition) {
				if(newKnownGood) lastWasKnownGoodToo = true;
			} else {
				lastEdition = l;
				lastMetadata = metadata;
				lastCodec = codec;
				lastData = data;
				lastWasKnownGoodToo = newKnownGood;
			}
			if(!roundFinished) return;
		}
		target.OnFoundEdition(l, key, context, metadata, codec, data, newKnownGood, newSlotToo);
	}

	public virtual short GetPollingPriorityNormal() {
		return target.GetPollingPriorityNormal();
	}

	public virtual short GetPollingPriorityProgress() {
		return target.GetPollingPriorityProgress();
	}

	public virtual void OnSendingToNetwork(ClientContext context) {
		InnerRoundFinished(context, false);
	}

	public virtual void OnRoundFinished(ClientContext context) {
		InnerRoundFinished(context, true);
	}
	
	private void InnerRoundFinished(ClientContext context, bool finishedRound) {
		long ed;
		bool meta;
		short codec;
		byte[] data;
		bool wasKnownGood;
		lock (this) {
			if(finishedRound)
				roundFinished = true;
			if(lastSent == lastEdition) return;
			lastSent = ed = lastEdition;
			meta = lastMetadata;
			codec = lastCodec;
			data = lastData;
			wasKnownGood = lastWasKnownGoodToo;
		}
		if(ed == -1) {
			ed = context.uskManager.LookupLatestSlot(key);
			if(ed == -1) return;
			meta = false;
			codec = -1;
			data = null;
			wasKnownGood = false;
		}
		if(ed == -1) return;
		target.OnFoundEdition(ed, key, context, meta, codec, data, wasKnownGood, wasKnownGood);
	}

}
