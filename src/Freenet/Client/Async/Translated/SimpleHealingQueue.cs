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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public class SimpleHealingQueue : BaseClientPutter, IHealingQueue, IPutCompletionCallback {
	internal int maxRunning;
	internal int counter;
	internal InsertContext ctx;
	private readonly HealingDecisionSupplier healingDecisionSupplier;
	IDictionary<IBucket, SingleBlockInserter> runningInserters;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SimpleHealingQueue));


	internal static readonly IRequestClient REQUEST_CLIENT = new RequestClientBuilder().Build();

	public SimpleHealingQueue(InsertContext context, short prio, int maxRunning, HealingDecisionSupplier healingDecisionSupplier) : base(prio, REQUEST_CLIENT) {
		this.ctx = context;
		this.healingDecisionSupplier = healingDecisionSupplier;
		this.runningInserters = new JavaHashMap<IBucket, SingleBlockInserter>();
		this.maxRunning = maxRunning;
	}

	public virtual bool InnerQueue(IBucket data, byte[] cryptoKey, byte cryptoAlgorithm, ClientContext context) {
		SingleBlockInserter sbi;
		int ctr;
		lock (this) {
			ctr = counter++;
			if(runningInserters.Size() > maxRunning) return false;
			try {
				sbi = new SingleBlockInserter(this, data, (short)-1,
							FreenetURI.EMPTY_CHK_URI, ctx, realTimeFlag, this, false,
							CHKBlock.DATA_LENGTH, ctr, false, false, data, context, false, true, 0, cryptoAlgorithm, cryptoKey);
			} catch (Exception e) {
				Logger.Error(this, "Caught trying to insert healing block: "+e, e);
				return false;
			}
			if (IsHealingThisBlockSimilarToForwarding(context, sbi)) {
				runningInserters.JPut(data, sbi);
			}
		}
		try {
			sbi.Schedule(context);
			if(logMINOR)
				Logger.Minor(this, "Started healing insert "+ctr+" for "+data);
			return true;
		} catch (Exception e) {
			Logger.Error(this, "Caught trying to insert healing block: "+e, e);
			return false;
		}
	}

	private bool IsHealingThisBlockSimilarToForwarding(
			ClientContext context,
			SingleBlockInserter sbi) {
		// ensure that we have a routing key
		sbi.TryEncode(context);
		double keyLocation = sbi.GetKeyNoEncode().GetNodeKey().ToNormalizedDouble();
		return healingDecisionSupplier.ShouldHeal(keyLocation);
	}

	public virtual void Queue(IBucket data, byte[] cryptoKey, byte cryptoAlgorithm, ClientContext context) {
		if(!InnerQueue(data, cryptoKey, cryptoAlgorithm, context))
			data.Free();
	}

	public override FreenetURI GetURI() {
		return FreenetURI.EMPTY_CHK_URI;
	}

	public override bool IsFinished() {
		return false;
	}

	protected override void InnerNotifyClients(ClientContext context) {
		// Do nothing
	}

	public virtual void OnSuccess(IClientPutState state, ClientContext context) {
		SingleBlockInserter sbi = (SingleBlockInserter)state;
		IBucket data = (IBucket) sbi.GetToken();
		lock (this) {
			runningInserters.JRemove(data);
		}
		if(logMINOR)
			Logger.Minor(this, "Successfully inserted healing block: "+sbi.GetURINoEncode()+" for "+data+" ("+sbi.token+ ')');
		data.Free();
	}

	public virtual void OnFailure(InsertException e, IClientPutState state, ClientContext context) {
		SingleBlockInserter sbi = (SingleBlockInserter)state;
		IBucket data = (IBucket) sbi.GetToken();
		lock (this) {
			runningInserters.JRemove(data);
		}
		if(logMINOR)
			Logger.Minor(this, "Failed to insert healing block: "+sbi.GetURINoEncode()+" : "+e+" for "+data+" ("+sbi.token+ ')', e);
		data.Free();
	}

	public virtual void OnEncode(BaseClientKey usk, IClientPutState state, ClientContext context) {
		// Ignore
	}

	public override void OnTransition(IClientPutState oldState, IClientPutState newState, ClientContext context) {
		// Should never happen
		Logger.Error(this, "impossible: onTransition on SimpleHealingQueue from "+oldState+" to "+newState, new Exception("debug"));
	}

	public virtual void OnMetadata(Metadata m, IClientPutState state, ClientContext context) {
		// Should never happen
		Logger.Error(this, "Got metadata on SimpleHealingQueue from "+state+": "+m, new Exception("debug"));
	}

	public virtual void OnBlockSetFinished(IClientPutState state, ClientContext context) {
		// Ignore
	}

	public virtual void OnFetchable(IClientPutState state) {
		// Ignore
	}

	public override void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
		// Ignore
	}

	protected override void InnerToNetwork(ClientContext context) {
		// Ignore
	}

	public override void Cancel(ClientContext context) {
		base.Cancel();
	}

	public override int GetMinSuccessFetchBlocks() {
		return 0;
	}

	public virtual void OnMetadata(IBucket meta, IClientPutState state,
			ClientContext context) {
		Logger.Error(this, "onMetadata() in SimpleHealingQueue - impossible", new Exception("error"));
		meta.Free();
	}

    protected override void InnerOnResume(ClientContext context) {
        // Do nothing. Not persisted.
    }

    protected override IClientBaseCallback GetCallback() {
        return null;
    }
}
