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
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

public class MultiPutCompletionCallback : IPutCompletionCallback, IClientPutState{
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(MultiPutCompletionCallback));

	
	// ArrayLists rather than HashSet's for memory reasons.
	// This class will not be used with large sets, so O(n) is cheaper than O(1) -
	// at least it is on memory!
	private readonly List<IClientPutState> waitingFor;
	private readonly List<IClientPutState> waitingForBlockSet;
	private readonly List<IClientPutState> waitingForFetchable;
	private readonly IPutCompletionCallback cb;
	private IClientPutState generator;
	private readonly BaseClientPutter parent;
	private InsertException e;
	private bool cancelling;
	private bool finished;
	private bool started;
	private bool calledFetchable;
	public readonly object token;
	private readonly bool persistent;
	private readonly bool collisionIsOK;
	private readonly bool finishOnFailure;
	private bool resumed;
	private BaseClientKey encodedKey;
	
	public MultiPutCompletionCallback(IPutCompletionCallback cb, BaseClientPutter parent, object token, bool persistent) : this(cb, parent, token, persistent, false) {
	}
	
	public MultiPutCompletionCallback(IPutCompletionCallback cb, BaseClientPutter parent, object token, bool persistent, bool collisionIsOK) : this(cb, parent, token, persistent, collisionIsOK, false) {
	}
	
	public MultiPutCompletionCallback(IPutCompletionCallback cb, BaseClientPutter parent, object token, bool persistent, bool collisionIsOK, bool finishOnFailure) {
		this.cb = cb;
		this.collisionIsOK = collisionIsOK;
		this.finishOnFailure = finishOnFailure;
		waitingFor = new List<IClientPutState>();
		waitingForBlockSet = new List<IClientPutState>();
		waitingForFetchable = new List<IClientPutState>();
		this.parent = parent;
		this.token = token;
		cancelling = false;
		finished = false;
		this.persistent = persistent;
	}

	public virtual void OnSuccess(IClientPutState state, ClientContext context) {
		OnBlockSetFinished(state, context);
		OnFetchable(state);
		bool complete = true;
		lock (this) {
			if(finished) {
				Logger.Error(this, "Already finished but got onSuccess() for "+state+" on "+this);
				return;
			}
			ListUtils.RemoveBySwapLast(waitingFor,state);
			ListUtils.RemoveBySwapLast(waitingForBlockSet,state);
			ListUtils.RemoveBySwapLast(waitingForFetchable,state);
			if(!(waitingFor.JIsEmpty() && started)) {
				complete = false;
			}
			if(state == generator) {
				generator = null;
			}
		}
		if(complete) {
			Logger.Minor(this, "Completing...");
			Complete(null, context);
		}
	}

	public virtual void OnFailure(InsertException e, IClientPutState state, ClientContext context) {
		if(collisionIsOK && e.GetMode() == InsertExceptionMode.COLLISION) {
			OnSuccess(state, context);
			return;
		}
		bool complete = true;
		bool doCancel = false;
		lock (this) {
			if(finished) {
				Logger.Error(this, "Already finished but got onFailure() for "+state+" on "+this);
				return;
			}
			ListUtils.RemoveBySwapLast(waitingFor,state);
			ListUtils.RemoveBySwapLast(waitingForBlockSet,state);
			ListUtils.RemoveBySwapLast(waitingForFetchable,state);
			if(!(waitingFor.JIsEmpty() && started)) {
				this.e = e;
				if(logMINOR) Logger.Minor(this, "Still running: "+waitingFor.Size()+" started = "+started);
				complete = false;
			}
			if(state == generator) {
				generator = null;
			}
			if(finishOnFailure) {
				if(started)
					doCancel = true;
				else {
					cancelling = true;
				}
			}
		}
		if(complete)
			Complete(e, context);
		else if(doCancel)
			Cancel(context);
	}

	private void Complete(InsertException e, ClientContext context) {
		lock (this) {
			if(finished) return;
			finished = true;
			if(e != null && this.e != null && this.e != e) {
				if(e.GetMode() == InsertExceptionMode.CANCELLED) { // Cancelled is okay, ignore it, we cancel after failure sometimes.
					// Ignore the new failure mode, use the old one
					e = this.e;
					if(persistent) {
						e = e.Clone(); // Since we will remove it, we can't pass it on
					}
				} else {
					// Delete the old failure mode, use the new one
					this.e = e;
				}
				
			}
			if(e == null) {
				e = this.e;
				if(persistent && e != null) {
					e = e.Clone(); // Since we will remove it, we can't pass it on
				}
			}
		}
		if(e != null)
			cb.OnFailure(e, this, context);
		else
			cb.OnSuccess(this, context);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddURIGenerator(IClientPutState ps) {
		Add(ps);
		generator = ps;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void Add(IClientPutState ps) {
		if(finished) return;
		waitingFor.JAdd(ps);
		waitingForBlockSet.JAdd(ps);
		waitingForFetchable.JAdd(ps);
	}

	public virtual void Arm(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Arming "+this);
		bool allDone;
		bool allGotBlocks;
		bool doCancel;
		lock (this) {
			started = true;
			allDone = waitingFor.JIsEmpty();
			allGotBlocks = waitingForBlockSet.JIsEmpty();
			doCancel = cancelling;
		}
		if(allGotBlocks) {
			cb.OnBlockSetFinished(this, context);
		}
		if(allDone) {
			Complete(e, context);
		} else if(doCancel) {
			Cancel(context);
		}
	}

	public virtual BaseClientPutter GetParent() {
		return parent;
	}

	public virtual void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
		lock (this) {
			if(state != generator) return;
			if(encodedKey != null) {
			    if(key.JEquals(encodedKey)) return; // Squash duplicated call to onEncode().
			    else Logger.Error(this, "Encoded twice with different keys for "+this+" : "+encodedKey+" -> "+key);
			}
			encodedKey = key;
		}
		cb.OnEncode(key, this, context);
	}

	public virtual void Cancel(ClientContext context) {
		IClientPutState[] states = new IClientPutState[waitingFor.Size()];
		lock (this) {
			states = waitingFor.ToArray();
		}
		bool logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, this);
		for(int i=0;i<states.Length;i++) {
			if(logDEBUG) Logger.Minor(this, "Cancelling state "+i+" of "+states.Length+" : "+states[i]);
			states[i].Cancel(context);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnTransition(IClientPutState oldState, IClientPutState newState, ClientContext context) {
		if(generator == oldState)
			generator = newState;
		if(oldState == newState) return;
		for(int i=0;i<waitingFor.Size();i++) {
			if(waitingFor.JGet(i) == oldState) {
				waitingFor.JSet(i, newState);
			}
		}
		for(int i=0;i<waitingForBlockSet.Size();i++) {
			if(waitingForBlockSet.JGet(i) == oldState) {
				waitingForBlockSet.JSet(i, newState);
			}
		}
		for(int i=0;i<waitingForFetchable.Size();i++) {
			if(waitingForFetchable.JGet(i) == oldState) {
				waitingForFetchable.JSet(i, newState);
			}
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnMetadata(Metadata m, IClientPutState state, ClientContext context) {
		if(generator == state) {
			cb.OnMetadata(m, this, context);
		} else {
			Logger.Error(this, "Got metadata for "+state);
		}
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnMetadata(IBucket metadata, IClientPutState state, ClientContext context) {
		if(generator == state) {
			cb.OnMetadata(metadata, this, context);
		} else {
			Logger.Error(this, "Got metadata for "+state);
		}
	}

	public virtual void OnBlockSetFinished(IClientPutState state, ClientContext context) {
		lock (this) {
			ListUtils.RemoveBySwapLast(this.waitingForBlockSet,state);
			if(!started) return;
			if(!waitingForBlockSet.JIsEmpty()) return;
		}
		cb.OnBlockSetFinished(this, context);
	}

	public virtual void Schedule(ClientContext context) {
		// Do nothing
	}

	public virtual object GetToken() {
		return token;
	}

	public virtual void OnFetchable(IClientPutState state) {
		lock (this) {
			ListUtils.RemoveBySwapLast(this.waitingForFetchable,state);
			if(!started) return;
			if(!waitingForFetchable.JIsEmpty()) return;
			if(calledFetchable) {
				if(logMINOR) Logger.Minor(this, "Trying to call onFetchable() twice");
				return;
			}
			calledFetchable = true;
		}
		cb.OnFetchable(this);
	}

    public virtual void OnResume(ClientContext context) {
        lock (this) {
            if(resumed) return;
            resumed = true;
        }
        foreach (IClientPutState s in GetWaitingFor())
            s.OnResume(context);
        if(cb != parent) cb.OnResume(context);
    }

    public virtual void OnShutdown(ClientContext context) {
        foreach (IClientPutState state in GetWaitingFor()) {
            state.OnShutdown(context);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private IList<IClientPutState> GetWaitingFor() {
        return new List<IClientPutState>(waitingFor);
    }

	public void JAdd(IClientPutState ps) => Add(ps);
}
