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
 * Wrapper for a backgrounded USKFetcher.
 */
public class USKFetcherWrapper : BaseClientGetter {
	internal USK usk;
	
	public USKFetcherWrapper(USK usk, short prio, IRequestClient client) : base(prio, client) {
		this.usk = usk;
	}

	public override FreenetURI GetURI() {
		return usk.GetURI();
	}

	public override bool IsFinished() {
		return false;
	}

	protected override void InnerNotifyClients(ClientContext context) {
		// Do nothing
	}

	public override void OnSuccess(IStreamGenerator streamGenerator, ClientMetadata clientMetadata, IReadOnlyList<ICompressor> decompressors, IClientGetState state, ClientContext context) {
		// Ignore; we don't do anything with it because we are running in the background.
	}

	public override void OnFailure(FetchException e, IClientGetState state, ClientContext context) {
		// Ignore
	}

	public override void OnBlockSetFinished(IClientGetState state, ClientContext context) {
		// Ignore
	}

	public override void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
		// Ignore
	}

	public string ToString() {
		return base.ToString()+ ':' +usk;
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

    protected override void InnerOnResume(ClientContext context) {
        base.InnerOnResume(context);
    }

    protected override IClientBaseCallback GetCallback() {
        return null;
    }
}
