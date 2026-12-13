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
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/** 
 * Fetch a single block file. Used directly for very simple fetches, but also base class for 
 * SingleFileFetcher.
 * 
 * WARNING: Changing non-transient members on classes that are Serializable can result in 
 * restarting downloads or losing uploads.
 */
public class SimpleSingleFileFetcher : BaseSingleFileFetcher, IClientGetState{
    internal SimpleSingleFileFetcher(ClientKey key, int maxRetries, FetchContext ctx, ClientRequester parent, 
			IGetCompletionCallback rcb, bool isEssential, bool dontAdd, long l, ClientContext context, bool deleteFetchContext, bool realTimeFlag) : base(key, maxRetries, ctx, parent, deleteFetchContext, realTimeFlag) {
		this.rcb = rcb;
		this.token = l;
		if(!dontAdd) {
			if(isEssential)
				parent.AddMustSucceedBlocks(1);
			else
				parent.AddBlock();
			parent.NotifyClients(context);
		}
	}
    
	internal IGetCompletionCallback rcb;
	internal long token;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SimpleSingleFileFetcher));

	
	// Translate it, then call the real onFailure
	public override void OnFailure(LowLevelGetException e, ISendableRequestItem reqTokenIgnored, ClientContext context) {
	    OnFailure(TranslateException(e), false, context);
	}

	// Real onFailure
	protected internal virtual void OnFailure(FetchException e, bool forceFatal, ClientContext context) {
		if(logMINOR) Logger.Minor(this, "onFailure( "+e+" , "+forceFatal+")", e);
		if(parent.IsCancelled() || cancelled) {
			if(logMINOR) Logger.Minor(this, "Failing: cancelled");
			e = new FetchException(FetchExceptionMode.CANCELLED);
			forceFatal = true;
		}
		if(!(e.IsFatal() || forceFatal) ) {
			if(Retry(context)) {
				if(logMINOR) Logger.Minor(this, "Retrying");
				return;
			}
		}
		// :(
		UnregisterAll(context);
		lock (this) {
			finished = true;
		}
		if(e.IsFatal() || forceFatal)
			parent.FatallyFailedBlock(context);
		else
			parent.FailedBlock(context);
		rcb.OnFailure(e, this, context);
	}

	/** Will be overridden by SingleFileFetcher */
	protected internal virtual void OnSuccess(FetchResult data, ClientContext context) {
		if(parent.IsCancelled()) {
			data.AsBucket().Free();
			OnFailure(new FetchException(FetchExceptionMode.CANCELLED), false, context);
			return;
		}
		rcb.OnSuccess(new SingleFileStreamGenerator(data.AsBucket(), persistent), data.GetMetadata(), null, this, context);
	}

	public override void OnSuccess(IClientKeyBlock block, bool fromStore, object reqTokenIgnored, ClientContext context) {
		if(parent is ClientGetter)
			((ClientGetter)parent).AddKeyToBinaryBlob(block, context);
		IBucket data = Extract(block, context);
		if(data == null) return; // failed
		context.uskManager.CheckUSK(key.GetURI(), fromStore, block.IsMetadata());
		if(!block.IsMetadata()) {
			OnSuccess(new FetchResult(new ClientMetadata(null), data), context);
		} else {
			OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, "Metadata where expected data"), false, context);
		}
	}

	/** Convert a ClientKeyBlock to a Bucket. If an error occurs, report it via onFailure
	 * and return null.
	 */
	protected internal virtual IBucket Extract(IClientKeyBlock block, ClientContext context) {
		IBucket data;
		try {
			data = block.Decode(context.GetBucketFactory(parent.Persistent()), (int)(Math.Min(ctx.maxOutputLength, int.MaxValue)), false);
		} catch (KeyDecodeException e1) {
			if(logMINOR)
				Logger.Minor(this, "Decode failure: "+e1, e1);
			OnFailure(new FetchException(FetchExceptionMode.BLOCK_DECODE_ERROR, e1.Message), false, context);
			return null;
		} catch (TooBigException e) {
			OnFailure(new FetchException(FetchExceptionMode.TOO_BIG, e), false, context);
			return null;
		} catch (InsufficientDiskSpaceException e) {
		    OnFailure(new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE), false, context);
		    return null;
		} catch (IOException e) {
			Logger.Error(this, "Could not capture data - disk full?: "+e, e);
			OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, e), false, context);
			return null;
		}
		return data;
	}

	/** getToken() is not supported */
	public virtual long GetToken() {
		return token;
	}

	public override void Cancel(ClientContext context) {
		base.Cancel(context);
		rcb.OnFailure(new FetchException(FetchExceptionMode.CANCELLED), this, context);
	}

	protected internal override void NotFoundInStore(ClientContext context) {
		this.OnFailure(new FetchException(FetchExceptionMode.DATA_NOT_FOUND), true, context);
	}

	protected internal override void OnBlockDecodeError(ISendableRequestItem token, ClientContext context) {
		OnFailure(new FetchException(FetchExceptionMode.BLOCK_DECODE_ERROR, "Could not decode block with the URI given, probably invalid as inserted, possible the URI is wrong"), true, context);
	}

    public virtual void OnShutdown(ClientContext context) {
        // Do nothing.
    }

    protected override IClientGetState GetClientGetState() {
        return this;
    }
    
}
