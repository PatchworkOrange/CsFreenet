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

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Simple SendableInsert implementation. No feedback, no retries, just insert the
 * block. Not designed for use by the client layer (and not persistent). Used by the node layer 
 * for the 1 in every 200 successful requests which starts an insert.
 */
public class SimpleSendableInsert : SendableInsert {
    public readonly IKeyBlock block;
	public readonly short prioClass;
	private bool finished;
	public readonly IRequestClient client;
	public readonly ClientRequestScheduler scheduler;
	      
        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SimpleSendableInsert));


	public SimpleSendableInsert(NodeClientCore core, IKeyBlock block, short prioClass) : base(false, false) {
		this.block = block;
		this.prioClass = prioClass;
		this.client = core.GetNode().GetNonPersistentClientBulk();
		if(block is CHKBlock)
			scheduler = core.GetRequestStarters().chkPutSchedulerBulk;
		else if(block is SSKBlock)
			scheduler = core.GetRequestStarters().sskPutSchedulerBulk;
		else
			throw new ArgumentException("Don't know what to do with "+block);
		if(!scheduler.IsInsertScheduler())
			throw new InvalidOperationException("Scheduler "+scheduler+" is not an insert scheduler!");
	}
	
	public SimpleSendableInsert(IKeyBlock block, short prioClass, IRequestClient client, ClientRequestScheduler scheduler) : base(false, false) {
		this.block = block;
		this.prioClass = prioClass;
		this.client = client;
		this.scheduler = scheduler;
	}
	
	public override void OnSuccess(ISendableRequestItem keyNum, ClientKey key, ClientContext context) {
		// Yay!
		if(logMINOR)
			Logger.Minor(this, "Finished insert of "+block);
	}

	public override void OnFailure(LowLevelPutException e, ISendableRequestItem keyNum, ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Failed insert of "+block+": "+e);
	}

	public override short GetPriorityClass() {
		return prioClass;
	}

	public override ISendableRequestSender GetSender(ClientContext context) {
		return Anon.Of(new Anon_SendableRequestSender(), __a => { __a.send_ = (core, sched, context, req) => {
				// Ignore keyNum, key, since this is a single block
				try {
					if(logMINOR) Logger.Minor(__a, "Starting request: "+__a);
					// FIXME bulk flag
					core.RealPut(block, req.canWriteClientCache, Node.FORK_ON_CACHEABLE_DEFAULT, Node.PREFER_INSERT_DEFAULT, Node.IGNORE_LOW_BACKOFF_DEFAULT, false);
				} catch (LowLevelPutException e) {
					OnFailure(e, req.token, context);
					if(logMINOR) Logger.Minor(__a, "Request failed: "+__a+" for "+e);
					return true;
				} finally {
					finished = true;
				}
				if(logMINOR) Logger.Minor(__a, "Request succeeded: "+__a);
				OnSuccess(req.token, null, context);
                sched.RemoveRunningInsert(this, req.token.GetKey());
				return true;
			}; __a.sendIsBlocking_ = () => {
				return true;
			}; });
	}

	public override IRequestClient GetClient() {
		return client;
	}

	public override ClientRequester GetClientRequest() {
		return null;
	}

	public override IClientRequestSchedulerGroup GetSchedulerGroup() {
	    return null;
	}

	public override bool IsCancelled() {
		return finished;
	}
	
	public override bool IsEmpty() {
		return finished;
	}

	public virtual void Schedule() {
		finished = false; // can reschedule
		scheduler.RegisterInsert(this, false);
	}

	public virtual void Cancel(ClientContext context) {
		lock (this) {
			if(finished) return;
			finished = true;
		}
		base.Unregister(context, prioClass);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override long CountAllKeys(ClientContext context) {
		if(finished) return 0;
		return 1;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override long CountSendableKeys(ClientContext context) {
		if(finished) return 0;
		return 1;
	}
	
	// FIXME share with SingleBlockInserter???
	public class MySendableRequestItem : ISendableRequestItem, ISendableRequestItemKey {
	    
	    internal SimpleSendableInsert parent;

        public MySendableRequestItem(SimpleSendableInsert parent) {
            this.parent = parent;
        }

        public virtual void Dump() {
            // Ignore.
        }

        public virtual ISendableRequestItemKey GetKey() {
            return this;
        }
        
        public virtual bool equals(object o) {
            if(o is MySendableRequestItem) {
                return ((MySendableRequestItem)o).parent == parent;
            } else return false;
        }
        
        public int GetHashCode() {
            return parent.GetHashCode();
        }
	    
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override ISendableRequestItem ChooseKey(IKeysFetchingLocally keys, ClientContext context) {
	    MySendableRequestItem mine = new MySendableRequestItem(this);
		if(keys.HasInsert(mine))
			return null;
		if(finished) return null;
		else
			return mine;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override long GetWakeupTime(ClientContext context, long now) {
	    if(IsEmpty()) return -1;
	    if(scheduler.FetchingKeys().HasInsert(new MySendableRequestItem(this)))
	        return long.MaxValue;
	    return 0;
	}

	public override bool IsSSK() {
		return block is SSKBlock;
	}

	public override bool CanWriteClientCache() {
		return false;
	}

	public override bool ForkOnCacheable() {
		return Node.FORK_ON_CACHEABLE_DEFAULT;
	}

	public override void OnEncode(ISendableRequestItem token, ClientKey key, ClientContext context) {
		// Ignore.
	}

	public override bool LocalRequestOnly() {
		return false;
	}

    protected override void InnerOnResume(ClientContext context) {
        // Do nothing.
    }

	public bool JIsEmpty() => IsEmpty();
}
