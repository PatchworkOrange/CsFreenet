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
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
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
 * Poll a USK, and when a new slot is found, fetch it.
 */
public class USKRetriever : BaseClientGetter, IUSKCallback {
	/** Context for fetching data */
	internal FetchContext ctx;
	internal IUSKRetrieverCallback cb;
	internal USK origUSK;
	// In wierd
	/** The USKCallback that is actually subscribed. This is used when we may
	 * be going through a USKSparseProxyCallback. */
	private IUSKCallback proxy;
	/** Alternatively, we may be driving a USKFetcher directly. This happens when
	 * the client subscribes with a custom FetchContext. */
	private USKFetcher fetcher;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(USKRetriever));


	public USKRetriever(FetchContext fctx, short prio,
			IRequestClient client, IUSKRetrieverCallback cb, USK origUSK) : base(prio, client) {
		if(client.Persistent()) throw new NotSupportedException("USKRetriever cannot be persistent");
		this.ctx = fctx;
		this.cb = cb;
		this.origUSK = origUSK;
		this.proxy = this;
	}

	public virtual void OnFoundEdition(long l, USK key, ClientContext context, bool metadata, short codec, byte[] data, bool newKnownGood, bool newSlotToo) {
		if(l < 0) {
			Logger.Error(this, "Found negative edition: "+l+" for "+key+" !!!");
			return;
		}
		if(l < origUSK.suggestedEdition) {
			Logger.Warning(this, "Found edition prior to that specified by the client: "+l+" < "+origUSK.suggestedEdition);
			return;
		}
		if(logMINOR) Logger.Minor(this, "Found edition "+l+" for "+this+" - fetching...");
		// Create a SingleFileFetcher for the key (as an SSK).
		// Put the edition number into its context object.
		// Put ourself as callback.
		// Fetch it. If it fails, ignore it, if it succeeds, return the data with the edition # to the client.
		FreenetURI uri = key.GetSSK(l).GetURI();
		try {
			SingleFileFetcher getter =
				(SingleFileFetcher) SingleFileFetcher.Create(this, this, uri, ctx, new ArchiveContext(ctx.maxTempLength, ctx.maxArchiveLevels),
						ctx.maxNonSplitfileRetries, 0, true, l, true, false, context, realTimeFlag, false);
			getter.Schedule(context);
		} catch (MalformedURLException e) {
			Logger.Error(this, "Impossible: "+e, e);
		} catch (FetchException e) {
			Logger.Error(this, "Could not start fetcher for "+uri+" : "+e, e);
		}
	}

	public override void OnSuccess(IStreamGenerator streamGenerator, ClientMetadata clientMetadata, IReadOnlyList<ICompressor> decompressors, IClientGetState state, ClientContext context) {
		if(logMINOR)
			Logger.Minor(this, "Success on "+this+" from "+state+" : length "+streamGenerator.Size()+"mime type "+clientMetadata.GetMIMEType());
		DecompressorThreadManager decompressorManager = null;
		Stream output = null;
		IBucket finalResult = null;
		long maxLen = Math.Max(ctx.maxTempLength, ctx.maxOutputLength);
		try {
			finalResult = context.GetBucketFactory(Persistent()).MakeBucket(maxLen);
		} catch (InsufficientDiskSpaceException e) {
            OnFailure(new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE), state, context);
            return;
		} catch (IOException e) {
			Logger.Error(this, "Caught "+e, e);
			OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, e), state, context);
			return;
		} catch(Exception t) {
			Logger.Error(this, "Caught "+t, t);
			OnFailure(new FetchException(FetchExceptionMode.INTERNAL_ERROR, t), state, context);
			return;
		}

		PipedInputStream pipeIn = null;
		PipedOutputStream pipeOut = null;
		try {
			output = finalResult.GetOutputStream();
			// Decompress
			if(decompressors != null) {
				if(logMINOR) Logger.Minor(this, "Decompressing...");
				pipeIn = new PipedInputStream();
				pipeOut = new PipedOutputStream(pipeIn);
				decompressorManager = new DecompressorThreadManager(pipeIn, decompressors, maxLen);
				pipeIn = decompressorManager.Execute();
				ClientGetWorkerThread worker = new ClientGetWorkerThread(new BufferedInputStream(pipeIn), output, null, null, ctx.GetSchemeHostAndPort(), null, false, null, null, null, context.linkFilterExceptionProvider);
				worker.Start();
				streamGenerator.WriteTo(pipeOut, context);
				worker.WaitFinished();
				// If this throws, we want the whole request to fail.
				pipeOut.Close(); pipeOut = null;
			} else {
					streamGenerator.WriteTo(output, context);
					// If this throws, we want the whole request to fail.
					output.Close(); output = null;
			}
		} catch(IOException e) {
			Logger.Error(this, "Caught "+e, e);
			OnFailure(new FetchException(FetchExceptionMode.INTERNAL_ERROR, e), state, context);
		} catch (Exception t) {
			Logger.Error(this, "Caught "+t, t);
			OnFailure(new FetchException(FetchExceptionMode.INTERNAL_ERROR, t), state, context);
			return;
		} finally {
			Closer.Close(output);
			Closer.Close(pipeOut);
		}

		FetchResult result = new FetchResult(clientMetadata, finalResult);
		context.uskManager.UpdateKnownGood(origUSK, state.GetToken(), context);
		context.GetMainExecutor().Execute(new PrioRunnable(() => {
				cb.OnFound(origUSK, state.GetToken(), result);
			}, NativeThread.NORM_PRIORITY));

	}

	public override void OnFailure(FetchException e, IClientGetState state, ClientContext context) {
		switch(e.mode) {
		case var _ when e.mode == Freenet.Client.FetchException.FetchExceptionMode.NOT_ENOUGH_PATH_COMPONENTS:
		case var _ when e.mode == Freenet.Client.FetchException.FetchExceptionMode.PERMANENT_REDIRECT:
			context.uskManager.UpdateKnownGood(origUSK, state.GetToken(), context);
			return;
		}
		Logger.Warning(this, "Found edition "+state.GetToken()+" but failed to fetch edition: "+e, e);
	}

	public override void OnBlockSetFinished(IClientGetState state, ClientContext context) {
		// Ignore
	}

	/**
	 * Get the original USK URI which was passed when creating the retriever - not the latest known URI!
	 */
	public virtual USK GetOriginalUSK() {
		return origUSK;
	}

	/**
	 * Get the original USK URI which was passed when creating the retriever - not the latest known URI!
	 */
	public override FreenetURI GetURI() {
		// FIXME: Toad: Why did getURI() return null? Does it break anything that I made it return the URI?
		return origUSK.GetURI();
	}

	public override bool IsFinished() {
		return false;
	}

	protected override void InnerNotifyClients(ClientContext context) {
		// Ignore for now
	}

	public override void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
		// Ignore
	}

	public override void OnExpectedMIME(ClientMetadata meta, ClientContext context) {
		// Ignore
	}

	public override void OnExpectedSize(long size, ClientContext context) {
		// Ignore
	}

	public override void OnFinalizedMetadata() {
		// Ignore
	}

	public virtual short GetPollingPriorityNormal() {
		return cb.GetPollingPriorityNormal();
	}

	public virtual short GetPollingPriorityProgress() {
		return cb.GetPollingPriorityProgress();
	}

	public override void Cancel(ClientContext context) {
		base.Cancel();
	}

	protected override void InnerToNetwork(ClientContext context) {
		// Ignore
	}

	public override void OnExpectedTopSize(long size, long compressed, int blocksReq, int blocksTotal, ClientContext context) {
		// Ignore
	}

	public override void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max, byte[] splitfileKey, bool compressed, bool bottomLayer, bool definitiveAnyway, ClientContext context) {
		// Ignore
	}

	public override void OnHashes(HashResult[] hashes, ClientContext context) {
		// Ignore
	}

	/** Called when we subscribe() in USKManager, if we don't directly subscribe
	 * the USKRetriever. Usually this happens when we put a proxy between them,
	 * e.g. USKProxyCompletionCallback, which hides updates for efficiency.
	 * @param cb The callback that is actually USKManager.subscribe()'ed.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void SetProxy(IUSKCallback cb) {
		proxy = cb;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual IUSKCallback GetProxy() {
		return proxy;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void SetFetcher(USKFetcher f) {
		fetcher = f;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual USKFetcher GetFetcher() {
		return fetcher;
	}

	public virtual void Unsubscribe(USKManager manager) {
		USKFetcher f;
		IUSKCallback p;
		lock (this) {
			f = fetcher;
			p = proxy;
		}
		if(f != null)
			f.Cancel(manager.GetContext());
		if(p != null)
			manager.Unsubscribe(origUSK, p);
	}

	/** Only works if setFetcher() has been called, i.e. if this was created
	 * through USKManager.subscribeContentCustom().
	 * FIXME this is a special case hack,
	 * For a generic solution see http://bugs.hyphanet.org/view.php?id=4984
	 * @param time The new cooldown time. At least 30 minutes or we throw.
	 * @param tries The new number of tries after each cooldown. Greater than 0
	 * and less than 3 or we throw.
	 */
	public virtual void ChangeUSKPollParameters(long time, int tries, ClientContext context) {
		USKFetcher f;
		lock (this) {
			f = fetcher;
		}
		if(f == null) throw new InvalidOperationException();
		f.ChangeUSKPollParameters(time, tries, context);
	}

    protected override void InnerOnResume(ClientContext context) {
        Logger.Error(this, "Cannot be persistent");
        // Do nothing. Cannot be persistent.
    }

    protected override IClientBaseCallback GetCallback() {
        // Not persistent.
        return null;
    }
}
