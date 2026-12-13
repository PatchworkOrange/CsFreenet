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

namespace Freenet.Clients.Http;

/** The result of fproxy waiting for a fetch: It can either be the final data, or it
 * can be the progress of the fetch so far. This is a snapshot, so should be
 * consistent but could be out of date: if the snapshot says it is in progress,
 * it might actually be finished. Note that close() must be called when fproxy
 * has finished with the data (and is the only method that actually calls back 
 * to the freenet.clients.http.FProxyFetchInProgress ).
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 */
public partial class FProxyFetchResult {

	/** If we have fetched the data, we know this. If we haven't, we might know it. */
	public readonly string mimeType;
	
	/** If we have fetched the data, we know this. If we haven't, we might know it. */
	public readonly long size;
	
	/** If we have fetched the data */
	internal IBucket data;
	
	/** If we have not fetched the data */
	/** Creation time */
	public readonly long timeStarted;
	/** Gone to network? */
	public readonly bool goneToNetwork;
	/** Total blocks */
	public readonly int totalBlocks;
	/** Required blocks */
	public readonly int requiredBlocks;
	/** Fetched blocks */
	public readonly int fetchedBlocks;
	/** Failed blocks */
	public readonly int failedBlocks;
	/** Fatally failed blocks */
	public readonly int fatallyFailedBlocks;
	/** Finalized blocks? */
	public readonly bool finalizedBlocks;
	
	/** Number of times this has been used */
	private int fetchedCount;
	
	/** Failed */
	public readonly FetchException failed;
	
	internal FProxyFetchInProgress progress;
	internal bool hasWaited;

	public readonly long eta;
	
	/** At the time of creating the snapshot, has it finished? */
	private readonly bool finished;

	/** Constructor when we are returning the data */
	internal FProxyFetchResult(FProxyFetchInProgress parent, IBucket data, string mimeType, long timeStarted, bool goneToNetwork, long eta, bool hasWaited) {
		; // Assert(data != null)
		this.data = data;
		this.mimeType = mimeType;
		this.size = data.Size();
		this.timeStarted = timeStarted;
		this.goneToNetwork = goneToNetwork;
		totalBlocks = requiredBlocks = fetchedBlocks = failedBlocks = fatallyFailedBlocks = 0;
		finalizedBlocks = true;
		failed = null;
		this.progress = parent;
		this.eta = eta;
		this.hasWaited = hasWaited;
		finished = true;
	}

	/** Constructor when we are not returning the data, because it is still running or it failed */
	internal FProxyFetchResult(FProxyFetchInProgress parent, string mimeType, long size, long timeStarted, bool goneToNetwork, int totalBlocks, int requiredBlocks, int fetchedBlocks, int failedBlocks, int fatallyFailedBlocks, bool finalizedBlocks, FetchException failed, long eta, bool hasWaited) {
		this.data = null;
		this.mimeType = mimeType;
		this.size = size;
		this.timeStarted = timeStarted;
		this.goneToNetwork = goneToNetwork;
		this.totalBlocks = totalBlocks;
		this.requiredBlocks = requiredBlocks;
		this.fetchedBlocks = fetchedBlocks;
		this.failedBlocks = failedBlocks;
		this.fatallyFailedBlocks = fatallyFailedBlocks;
		this.finalizedBlocks = finalizedBlocks;
		this.failed = failed;
		this.progress = parent;
		this.eta = eta;
		this.hasWaited = hasWaited;
		finished = (failed != null);
	}
	
	/** Must be called when fproxy has finished with the data */
	public virtual void Close() {
		progress.Close(this);
	}

	public virtual bool HasData() {
		return data != null;
	}
	
	public virtual IBucket GetData() {
		return data;
	}

	public virtual bool HasWaited() {
		return hasWaited;
	}
	
	public virtual bool IsFinished(){
		return finished;
	}

	public virtual void SetFetchCount(int fetched) {
		this.fetchedCount = fetched;
	}
	
	public virtual int GetFetchCount() {
		return fetchedCount;
	}
	
}
