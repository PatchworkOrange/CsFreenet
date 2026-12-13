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

namespace Freenet.Client;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial interface IHighLevelSimpleClient {

	/**
	 * Set the maximum length of the fetched data.
	 */
	public void SetMaxLength(long maxLength);

	/**
	 * Set the maximum length of any intermediate data, e.g. ZIP manifests.
	 */
	public void SetMaxIntermediateLength(long maxIntermediateLength);

	/**
	 * Blocking fetch of a URI
	 * @throws FetchException If there is an error fetching the data
	 */
	public FetchResult Fetch(FreenetURI uri) ;

	/**
	 * Blocking fetch from metadata
	 * @throws FetchException If there is an error fetching the data
	 */
	public FetchResult FetchFromMetadata(IBucket initialMetadata) ;

	/**
	 * Blocking fetch of a URI with a configurable max-size.
	 * @param maxSize The maximum size in bytes of the return data or any intermediary data processed
	 * to obtain the final output (e.g. containers).
	 */
	public FetchResult Fetch(FreenetURI uri, long maxSize) ;

	/**
	 * Blocking fetch of a URI with a configurable max-size and context object.
	 * @param context Used mainly for scheduling, we round-robin between request clients within a given
	 * priority and retry count. Also indicates whether the request is persistent, and if so, can remove it.
	 */
	public FetchResult Fetch(FreenetURI uri, long maxSize, IRequestClient context) ;

	/**
	 * Non-blocking fetch of a URI with a configurable max-size (in bytes), context object, callback and context.
	 * Will return immediately, the callback will be called later.
	 * @param callback Will be called when the request completes, fails, etc. If the request is persistent
	 * this will be called on the database thread with a container parameter.
	 * @param fctx Fetch context so you can customise the search process.
	 * @return The ClientGetter object, which will have been started already.
	 */
	public ClientGetter Fetch(FreenetURI uri, IClientGetCallback callback, FetchContext fctx, short prio) ;

	/**
	 * Non-blocking fetch of a URI with a configurable max-size (in bytes), context object, callback and context.
	 * Will return immediately, the callback will be called later.
	 * @param callback Will be called when the request completes, fails, etc. If the request is persistent
	 * this will be called on the database thread with a container parameter.
	 * @param fctx Fetch context so you can customise the search process.
	 * @return The ClientGetter object, which will have been started already.
	 */
	public ClientGetter FetchFromMetadata(IBucket initialMetadata, IClientGetCallback callback, FetchContext fctx, short prio) ;

	/**
	 * Non-blocking fetch of a URI with a configurable max-size (in bytes), context object, callback and context.
	 * Will return immediately, the callback will be called later.
	 * @param callback Will be called when the request completes, fails, etc. If the request is persistent
	 * this will be called on the database thread with a container parameter.
	 * @param fctx Fetch context so you can customise the search process.
	 * @param maxSize IGNORED. FIXME DEPRECATE
	 * @return The ClientGetter object, which will have been started already.
	 */
	public ClientGetter Fetch(FreenetURI uri, long maxSize, IClientGetCallback callback, FetchContext fctx) ;

	/**
	 * Non-blocking fetch of a URI with a configurable max-size (in bytes), context object, callback and context.
	 * Will return immediately, the callback will be called later.
	 * @param callback Will be called when the request completes, fails, etc. If the request is persistent
	 * this will be called on the database thread with a container parameter.
	 * @param fctx Fetch context so you can customise the search process.
	 * @param priorityClass What priority to start at. It is much more efficient to specify it here than to change it later.
	 * @return The ClientGetter object, which will have been started already.
	 */
	public ClientGetter Fetch(FreenetURI uri, long maxSize, IClientGetCallback callback, FetchContext fctx, short priorityClass) ;

	/**
	 * Blocking insert.
	 * @param filenameHint If set, insert a single-file manifest containing only this file, under the given filename.
	 * @throws InsertException If there is an error inserting the data
	 */
	public FreenetURI Insert(InsertBlock insert, bool getCHKOnly, string filenameHint) ;

	/**
	 * Blocking insert.
	 * @param filenameHint If set, insert a single-file manifest containing only this file, under the given filename.
	 * @throws InsertException If there is an error inserting the data
	 */
	public FreenetURI Insert(InsertBlock insert, bool getCHKOnly, string filenameHint, short priority) ;

	/**
	 * Blocking insert.
	 * @param filenameHint If set, insert a single-file manifest containing only this file, under the given filename.
	 * @throws InsertException If there is an error inserting the data
	 */
	public FreenetURI Insert(InsertBlock insert, string filenameHint, short priority, InsertContext ctx) ;

	/**
	 * Non-blocking insert.
	 * @param isMetadata If true, insert metadata.
	 * @param cb Will be called when the insert completes. If the request is persistent
	 * this will be called on the database thread with a container parameter.
	 * @param ctx Insert context so you can customise the insertion process.
	 */
	public ClientPutter Insert(InsertBlock insert, string filenameHint, bool isMetadata, InsertContext ctx, IClientPutCallback cb) ;

	/**
	 * Non-blocking insert.
	 * @param isMetadata If true, insert metadata.
	 * @param cb Will be called when the insert completes. If the request is persistent
	 * this will be called on the database thread with a container parameter.
	 * @param ctx Insert context so you can customise the insertion process.
	 */
	public ClientPutter Insert(InsertBlock insert, string filenameHint, bool isMetadata, InsertContext ctx, IClientPutCallback cb, short priority) ;

	/**
	 * Blocking insert of a redirect.
	 */
	public FreenetURI InsertRedirect(FreenetURI insertURI, FreenetURI target) ;

	/**
	 * Blocking insert of multiple files as a manifest (or zip manifest, etc).
	 * The map can contain either string -> bucket, string -> manifestitem or string -> map, the latter
	 * indicating subdirs.
	 */
	public FreenetURI InsertManifest(FreenetURI insertURI, IDictionary<string, object> bucketsByName, string defaultName) ;

	/**
	 * Blocking insert of multiple files as a manifest (or zip manifest, etc).
	 * The map can contain either string -> bucket, string -> manifestitem or string -> map, the latter
	 * indicating subdirs.
	 */
	public FreenetURI InsertManifest(FreenetURI insertURI, IDictionary<string, object> bucketsByName, string defaultName, short priorityClass) ;

	/**
	 * Blocking insert of multiple files as a manifest, with a crypto key override.
	 */
	public FreenetURI InsertManifest(FreenetURI insertURI, IDictionary<string, object> bucketsByName, string defaultName, short priorityClass, byte[] forceCryptoKey) ;

	/**
	 * Get the FetchContext so you can customise the search process. Has settings for all sorts of things
	 * such as how many times to retry each block, whether to follow redirects, whether to open containers,
	 * etc. IMPORTANT: This is created new for each and every request! Changing settings here will not
	 * change them on fetch()'es unless you pass the modified FetchContext in to the fetch() call.
	 */
	public FetchContext GetFetchContext();
	public FetchContext GetFetchContext(long size);
	public FetchContext GetFetchContext(long size, string schemeHostAndPort);

	/**
	 * Get an InsertContext. Has settings for controlling the insertion process, for example which
	 * compression algorithms to try.
	 * @param forceNonPersistent If true, force the request to use the non-persistent
	 * bucket pool.
	 */
	public InsertContext GetInsertContext(bool forceNonPersistent);

	/**
	 * Add a ClientEventListener.
	 */
	public void AddEventHook(IClientEventListener listener);

	/**
	 * Generates a new key pair, consisting of the insert URI at index 0 and the
	 * request URI at index 1.
	 *
	 * @param docName
	 *            The document name
	 * @return An array containing the insert and request URI
	 */
	public FreenetURI[] GenerateKeyPair(string docName);

	/**
	 * Prefetch a key at a very low priority. If it hasn't been fetched within the timeout,
	 * kill the fetch.
	 * @param allowedTypes Kill the request if the MIME type is not one of these types. Normally null.
	 */
	public void Prefetch(FreenetURI uri, long timeout, long maxSize, ISet<string> allowedTypes);

	/**
	 * Prefetch a key at the given priority. If it hasn't been fetched within the timeout,
	 * kill the fetch.
	 * @param allowedTypes Kill the request if the MIME type is not one of these types. Normally null.
	 */
	public void Prefetch(FreenetURI uri, long timeout, long maxSize, ISet<string> allowedTypes, short prio);

	public IHighLevelSimpleClient Clone();

}
