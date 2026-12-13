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
using FilterStatus = Freenet.Client.Filter.ContentFilter.FilterStatus;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */

/**A thread which does postprocessing of decompressed data, in particular,
 * writing it to its final destination. This thread also handles hashing and
 * filtering. If these are not required, <code>null</code> may be passed through
 * the relevant constructor arguments.*/
public class ClientGetWorkerThread : JavaThread {

	private Stream input;
	private string schemeHostAndPort;
	private JavaURI uri;
	private HashResult[] hashes;
	private bool filterData;
	private string charset;
	private IFoundURICallback prefetchHook;
	private ITagReplacerCallback tagReplacer;

	/** Link filter exception provider. */
	private readonly ILinkFilterExceptionProvider linkFilterExceptionProvider;

	private string mimeType;
	private Stream output;
	private bool finished = false;
	private Exception error = null;
	private ClientMetadata clientMetadata = null;

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientGetWorkerThread));


	private static int counter;
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private static int Counter() {
		return counter++;
	}

	/**
	 * compatibility for plugins.
	 */
	// use @GetClientWorkerThread with schemeHostAndPort instead, pass null if needed.
	public ClientGetWorkerThread(Stream input, Stream output, FreenetURI uri,
			string mimeType, HashResult[] hashes, bool filterData, string charset,
			IFoundURICallback prefetchHook, ITagReplacerCallback tagReplacer,
			ILinkFilterExceptionProvider linkFilterExceptionProvider) : this(input, output, uri,
			mimeType, null, hashes, filterData, charset,
			prefetchHook, tagReplacer, linkFilterExceptionProvider) {
		}

	 /**
	 * @param input The stream to read the data from
	 * @param output The final destination to which the data will be written
	 * @param uri The URI of the fetched data. Needed for the ContentFilter. Optional.
	 * @param mimeType MIME of the fetched data. The best guess is needed for the
	 * ContentFilter. Optional.
	 * @param hashes Hashes of the fetched data, to be compared against. Optional.
	 * @param filterData If true, the ContentFilter will be invoked
	 * @param charset Charset to be passed to the ContentFilter.
	 * Only needed if filterData is true.
	 * @param prefetchHook Only needed if filterData is true.
	 * @param tagReplacer Used for web-pushing. Only needed if filterData is true.
	 * @param linkFilterExceptionProvider Provider for link filter exceptions
	 * @throws URISyntaxException
	 */
	public ClientGetWorkerThread(Stream input, Stream output, FreenetURI uri,
			string mimeType, string schemeHostAndPort, HashResult[] hashes, bool filterData, string charset,
			IFoundURICallback prefetchHook, ITagReplacerCallback tagReplacer, ILinkFilterExceptionProvider linkFilterExceptionProvider) : base("ClientGetWorkerThread-"+Counter()) {
		this.input = input;
		if(uri != null) this.uri = uri.ToURI("/");
		else this.uri = null;
		if(mimeType != null && mimeType.JCompareTo("application/xhtml+xml") == 0) mimeType = "text/html";
		this.mimeType = mimeType;
		this.schemeHostAndPort = schemeHostAndPort;
		this.hashes = hashes;
		this.output = output;
		this.filterData = filterData;
		this.charset = charset;
		this.prefetchHook = prefetchHook;
		this.tagReplacer = tagReplacer;
		this.linkFilterExceptionProvider = linkFilterExceptionProvider;
		if(logMINOR) Logger.Minor(this, "Created worker thread for "+uri+" mime type "+mimeType+" filter data = "+filterData+" charset "+charset);
	}

	public override void Run() {
		if(logMINOR) Logger.Minor(this, "Starting worker thread for "+uri+" mime type "+mimeType+" filter data = "+filterData+" charset "+charset);
		try {
			//Validate the hash of the now decompressed data
			input = new BufferedInputStream(input);
			MultiHashInputStream hashStream = null;
			if(hashes != null) {
				hashStream = new MultiHashInputStream(input, HashResult.MakeBitmask(hashes));
				input = hashStream;
			}
			//Filter the data, if we are supposed to
			if(filterData){
				if(logMINOR) Logger.Minor(this, "Running content filter... Prefetch hook: "+prefetchHook+" tagReplacer: "+tagReplacer);
				if(mimeType == null || uri == null || input == null || output == null) throw new IOException("Insufficient arguements to worker thread");
				// Send XHTML as HTML because we can't use web-pushing on XHTML.
				FilterStatus filterStatus = ContentFilter.Filter(input, output, mimeType, uri,
						schemeHostAndPort, prefetchHook, tagReplacer, charset, linkFilterExceptionProvider);

				string detectedMIMEType = filterStatus.mimeType.JConcat(filterStatus.charset == null ? "" : "; charset="+filterStatus.charset);
				lock (this) {
					clientMetadata = new ClientMetadata(detectedMIMEType);
				}
			}
			else {
				if(logMINOR) Logger.Minor(this, "Ignoring content filter. The final result has not been written. Writing now.");
				FileUtil.Copy(input, output, -1);
			}
			// Dump the rest.
			try {
				while(true) {
				    // FileInputStream.skip() doesn't do what we want. Use read().
				    // Note this is only necessary because we might have an AEADInputStream?
				    // FIXME get rid - they should check the end anyway?
				    byte[] buf = new byte[4096];
				    int r = input.JRead(buf);
				    if(r < 0) break;
				}
			} catch (EOFException e) {
				// Okay.
			}
			input.Close();
			output.Close();
			if(hashes != null) {
				HashResult[] results = hashStream.GetResults();
				if(!HashResult.StrictEquals(results, hashes)) {
					Logger.Error(this, "Hashes failed verification (length read is "+hashStream.GetReadBytes()+") "+" for "+uri);
					throw new FetchException(FetchExceptionMode.CONTENT_HASH_FAILED);
				}
			}

			OnFinish();
		} catch(Exception t) {
			if(!(t is FetchException || t is UnsafeContentTypeException || t is CompressionOutputSizeException))
				Logger.Error(this, "Exception caught while processing fetch: "+t,t);
			else if(logMINOR)
				Logger.Minor(this, "Exception caught while processing fetch: "+t,t);
			SetError(t);
		} finally {
			Closer.Close(input);
			Closer.Close(output);
		}
	}

	/**
	 * @return a ClientMetadata created by the ContentFilter
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual ClientMetadata GetClientMetadata() {
		return clientMetadata;
	}

	/** Stores the exception and awakens blocked threads. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetError(Exception t) {
		if(error != null) return;
		error = t;
		OnFinish();
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void GetError() {
		if(error != null) throw error;
	}
	/** Marks that all work has finished, and wakes blocked threads.*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnFinish() {
		finished = true;
		Monitor.PulseAll(this);
	}

	/** Blocks until all threads have finished executing and cleaning up. This method
	 * also passes an exception which occurred back to the parent thread.
	 * @throws Throwable Any errors that arose during execution*/
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void WaitFinished() {
		while(!finished) {
			try {
				Monitor.Wait(this);
			} catch(ThreadInterruptedException e) {
				//Do nothing
			}
		}
		GetError();
	}
}
