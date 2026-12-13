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

public class SingleKeyListener : IKeyListener {
	
	private readonly Key key;
	private readonly BaseSingleFileFetcher fetcher;
	private bool done;
	private short prio;
	private readonly bool persistent;

	public SingleKeyListener(Key key, BaseSingleFileFetcher fetcher, short prio, bool persistent) {
		this.key = key;
		this.fetcher = fetcher;
		this.prio = prio;
		this.persistent = persistent;
	}

	public virtual long CountKeys() {
		if(done) return 0;
		else return 1;
	}

	public virtual short DefinitelyWantKey(Key key, byte[] saltedKey, ClientContext context) {
		if(!key.JEquals(this.key)) return -1;
		else return prio;
	}

	public virtual IHasKeyListener GetHasKeyListener() {
		return fetcher;
	}

	public virtual short GetPriorityClass() {
		return prio;
	}

	public virtual SendableGet[] GetRequestsForKey(Key key, byte[] saltedKey, ClientContext context) {
		if(!key.JEquals(this.key)) return null;
		return new SendableGet[] { fetcher };
	}

	public virtual bool HandleBlock(Key key, byte[] saltedKey, IKeyBlock found, ClientContext context) {
		if(!key.JEquals(this.key)) return false;
		try {
			fetcher.OnGotKey(key, found, context);
		} catch (Exception t) {
			Logger.Error(this, "Failed: "+t, t);
			fetcher.OnFailure(new LowLevelGetException(LowLevelGetException.INTERNAL_ERROR, t), null, context);
		}
		lock (this) {
			done = true;
		}
		return true;
	}

	public virtual bool Persistent() {
		return persistent;
	}

	public virtual bool ProbablyWantKey(Key key, byte[] saltedKey) {
		if(done) return false;
		return key.JEquals(this.key);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnRemove() {
		done = true;
	}

	public virtual bool IsEmpty() {
		return done;
	}

	public virtual bool IsSSK() {
		return key is NodeSSK;
	}

 	public virtual byte[] GetWantedKey() {
		return key is NodeSSK ? ((NodeSSK)key).GetPubKeyHash() : key.GetRoutingKey();
	}

	public bool JIsEmpty() => IsEmpty();
}
