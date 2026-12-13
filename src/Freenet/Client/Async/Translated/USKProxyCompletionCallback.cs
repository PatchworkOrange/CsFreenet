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
 * Passes everything through, except that is updates the lastKnownGood on the USKManager,
 * and has some code to handle new URIs.
 * @author toad
 *
 */
public class USKProxyCompletionCallback : IGetCompletionCallback{
    internal USK usk;
	internal IGetCompletionCallback cb;
	internal bool persistent;
	
	public USKProxyCompletionCallback(USK usk, IGetCompletionCallback cb, bool persistent) {
		this.usk = usk;
		this.cb = cb;
		this.persistent = persistent;
	}

	public virtual void OnSuccess(IStreamGenerator streamGenerator, ClientMetadata clientMetadata, IReadOnlyList<ICompressor> decompressors, IClientGetState state, ClientContext context) {
		context.uskManager.UpdateKnownGood(usk, usk.suggestedEdition, context);
		cb.OnSuccess(streamGenerator, clientMetadata, decompressors, state, context);
	}

	public virtual void OnFailure(FetchException e, IClientGetState state, ClientContext context) {
		switch(e.mode) {
		case var _ when e.mode == Freenet.Client.FetchException.FetchExceptionMode.NOT_ENOUGH_PATH_COMPONENTS:
		case var _ when e.mode == Freenet.Client.FetchException.FetchExceptionMode.PERMANENT_REDIRECT:
			context.uskManager.UpdateKnownGood(usk, usk.suggestedEdition, context);
		 break; }
		FreenetURI uri = e.newURI;
		if(uri != null) {
			// FIXME what are we doing here anyway? Document!
			uri = usk.TurnMySSKIntoUSK(uri);
			e = new FetchException(e, uri);
		}
		cb.OnFailure(e, state, context);
	}

	public virtual void OnBlockSetFinished(IClientGetState state, ClientContext context) {
		cb.OnBlockSetFinished(state, context);
	}

	public virtual void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
		// Ignore
	}

	public virtual void OnExpectedMIME(ClientMetadata metadata, ClientContext context) {
		cb.OnExpectedMIME(metadata, context);
	}

	public virtual void OnExpectedSize(long size, ClientContext context) {
		cb.OnExpectedSize(size, context);
	}

	public virtual void OnFinalizedMetadata() {
		cb.OnFinalizedMetadata();
	}

	public virtual void OnExpectedTopSize(long size, long compressed, int blocksReq, int blocksTotal, ClientContext context) {
		cb.OnExpectedTopSize(size, compressed, blocksReq, blocksTotal, context);
	}

	public virtual void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max, byte[] splitfileKey, bool dontCompress, bool bottomLayer, bool definitiveAnyway, ClientContext context) {
		cb.OnSplitfileCompatibilityMode(min, max, splitfileKey, dontCompress, bottomLayer, definitiveAnyway, context);
	}

	public virtual void OnHashes(HashResult[] hashes, ClientContext context) {
		cb.OnHashes(hashes, context);
	}

}
