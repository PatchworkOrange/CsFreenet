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
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;
using ARCHIVE_TYPE = Freenet.Client.ArchiveManager.ARCHIVE_TYPE;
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
 * Does most of the complicated metadata handling for fetching single files.
 *
 * WARNING: Changing non-transient members on classes that are Serializable can result in
 * restarting downloads or losing uploads.
 * @author toad
 */
public class SingleFileFetcher : SimpleSingleFileFetcher {
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SingleFileFetcher));


	/** Original URI */
	internal FreenetURI uri;
	/** Meta-strings. (Path elements that aren't part of a key type) */
	private readonly List<string> metaStrings;
	/** Number of metaStrings which were added by redirects etc. They are added to the start, so this is decremented
	 * when we consume one. */
	private int addedMetaStrings;
	internal ClientMetadata clientMetadata;
	private Metadata metadata;
	private Metadata archiveMetadata;
	internal ArchiveContext actx;
	/** Archive handler. We can only have one archive handler at a time. */
	private IArchiveHandler ah;
	private readonly int recursionLevel;
	/** The URI of the currently-being-processed data, for archives etc. */
	private FreenetURI thisKey;
	private readonly List<COMPRESSOR_TYPE> decompressors;
	private readonly bool dontTellClientGet;
	/** If true, success/failure is immediately reported to the client, and therefore we can check TOO_MANY_PATH_COMPONENTS. */
	private readonly bool isFinal;
	private readonly ISnoopMetadata metaSnoop;
	private readonly ISnoopBucket bucketSnoop;

	/** Create a new SingleFileFetcher and register self.
	 * Called when following a redirect, or direct from ClientGet.
	 * FIXME: Many times where this is called internally we might be better off using a copy constructor?
	 * @param topCompatibilityMode
	 * @param topDontCompress
	 * @param hasInitialMetadata
	 */
	public SingleFileFetcher(ClientRequester parent, IGetCompletionCallback cb, ClientMetadata metadata,
			ClientKey key, IList<string> metaStrings, FreenetURI origURI, int addedMetaStrings, FetchContext ctx, bool deleteFetchContext, bool realTimeFlag,
			ArchiveContext actx, IArchiveHandler ah, Metadata archiveMetadata, int maxRetries, int recursionLevel,
			bool dontTellClientGet, long l, bool isEssential,
			bool isFinal, bool topDontCompress, short topCompatibilityMode, ClientContext context, bool hasInitialMetadata) : base(key, maxRetries, ctx, parent, cb, isEssential, false, l, context, deleteFetchContext, realTimeFlag) {
		if(logMINOR) Logger.Minor(this, "Creating SingleFileFetcher for "+key+" from "+origURI+" meta="+metaStrings.ToString()+" persistent="+persistent, new Exception("debug"));
		this.isFinal = isFinal;
		this.cancelled = false;
		this.dontTellClientGet = dontTellClientGet;
		if(persistent && ah != null) ah = ah.CloneHandler();
		this.ah = ah;
		this.archiveMetadata = archiveMetadata;
		//this.uri = uri;
		//this.key = ClientKey.getBaseKey(uri);
		//metaStrings = uri.listMetaStrings();
		if(metaStrings is IList<object> && !persistent)
			this.metaStrings = (List<string>)metaStrings;
		else
			// Always copy if persistent
			this.metaStrings = new List<string>(metaStrings);
		this.addedMetaStrings = addedMetaStrings;
		if(logMINOR) Logger.Minor(this, "Metadata: "+metadata);
		this.clientMetadata = (metadata != null ? metadata.Clone() : new ClientMetadata());
		if(hasInitialMetadata)
			thisKey = FreenetURI.EMPTY_CHK_URI;
		else
			thisKey = key.GetURI();
		if(origURI == null) throw new NullReferenceException();
		this.uri = persistent ? origURI.Clone() : origURI;
		this.actx = actx;
		this.recursionLevel = recursionLevel + 1;
		if(recursionLevel > ctx.maxRecursionLevel)
			throw new FetchException(FetchExceptionMode.TOO_MUCH_RECURSION, "Too much recursion: "+recursionLevel+" > "+ctx.maxRecursionLevel);
		this.decompressors = new List<COMPRESSOR_TYPE>();
		this.topDontCompress = topDontCompress;
		this.topCompatibilityMode = topCompatibilityMode;
		if(parent is ClientGetter) {
			metaSnoop = ((ClientGetter)parent).GetMetaSnoop();
			bucketSnoop = ((ClientGetter)parent).GetBucketSnoop();
		}
		else {
			metaSnoop = null;
			bucketSnoop = null;
		}
	}

	/** Copy constructor, modifies a few given fields, don't call schedule().
	 * Used for things like slave fetchers for MultiLevelMetadata, therefore does not remember returnBucket,
	 * metaStrings etc. */
	public SingleFileFetcher(SingleFileFetcher fetcher, bool persistent, bool deleteFetchContext, Metadata newMeta, IGetCompletionCallback callback, FetchContext ctx2, ClientContext context) : base(persistent ? fetcher.key.CloneKey() : fetcher.key, fetcher.maxRetries, ctx2, fetcher.parent, callback, false, true, fetcher.token, context, deleteFetchContext, fetcher.realTimeFlag) {
		if(logMINOR) Logger.Minor(this, "Creating SingleFileFetcher for "+fetcher.key+" meta="+fetcher.metaStrings.ToString(), new Exception("debug"));
		// We expect significant further processing in the parent
		this.isFinal = false;
		this.dontTellClientGet = fetcher.dontTellClientGet;
		this.actx = fetcher.actx;
		this.ah = fetcher.ah;
		if(persistent && ah != null) ah = ah.CloneHandler();
		this.archiveMetadata = null;
		this.clientMetadata = (fetcher.clientMetadata != null ? fetcher.clientMetadata.Clone() : new ClientMetadata());
		this.metadata = newMeta;
		this.metaStrings = new List<string>();
		this.addedMetaStrings = 0;
		this.recursionLevel = fetcher.recursionLevel + 1;
		if(recursionLevel > ctx.maxRecursionLevel)
			throw new FetchException(FetchExceptionMode.TOO_MUCH_RECURSION);
		this.thisKey = fetcher.thisKey;
		// Do not copy the decompressors. Whether the metadata/container is compressed
		// is independent of whether the final data is; when we find the data we will
		// call back into the original fetcher.
		this.decompressors = new List<COMPRESSOR_TYPE>();
		if(fetcher.uri == null) throw new NullReferenceException();
		this.uri = persistent ? fetcher.uri.Clone() : fetcher.uri;
		this.metaSnoop = fetcher.metaSnoop;
		this.bucketSnoop = fetcher.bucketSnoop;
		this.topDontCompress = fetcher.topDontCompress;
		this.topCompatibilityMode = fetcher.topCompatibilityMode;
	}

	// Process the completed data. May result in us going to a
	// splitfile, or another SingleFileFetcher, etc.
	public override void OnSuccess(IClientKeyBlock block, bool fromStore, object token, ClientContext context) {
		if(parent is ClientGetter)
			((ClientGetter)parent).AddKeyToBinaryBlob(block, context);
		parent.CompletedBlock(fromStore, context);
		// Extract data

		if(block == null) {
			Logger.Error(this, "block is null! fromStore="+fromStore+", token="+token, new Exception("error"));
			return;
		}
		IBucket data = Extract(block, context);
		if(key is ClientSSK) {
			context.uskManager.CheckUSK(uri, persistent, data != null && !block.IsMetadata());
		}
		if(data == null) {
			if(logMINOR)
				Logger.Minor(this, "No data");
			// Already failed: if extract returns null it will call onFailure first.
			return;
		}
		if(logMINOR)
			Logger.Minor(this, "Block "+(block.IsMetadata() ? "is metadata" : "is not metadata")+" on "+this);

		if(bucketSnoop != null) {
			if(bucketSnoop.SnoopBucket(data, block.IsMetadata(), context)) {
				Cancel(context);
				data.Free();
				return;
			}
		}

		if(!block.IsMetadata()) {
			OnSuccess(new FetchResult(clientMetadata, data), context);
		} else {
			HandleMetadata(data, context);
		}
	}

	// Package-local so that ClientGetter can call it instead of schedule().
	internal virtual void StartWithMetadata(IBucket data, ClientContext context) {
		parent.CompletedBlock(true, context);
		HandleMetadata(data, context);
	}

	private void HandleMetadata(IBucket data, ClientContext context) {
		if(!ctx.followRedirects) {
			OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, "Told me not to follow redirects (splitfile block??)"), false, context);
			data.Free();
			return;
		}
		if(parent.IsCancelled()) {
			OnFailure(new FetchException(FetchExceptionMode.CANCELLED), false, context);
			data.Free();
			return;
		}
		if(data.Size() > ctx.maxMetadataSize) {
			OnFailure(new FetchException(FetchExceptionMode.TOO_BIG_METADATA), false, context);
			data.Free();
			return;
		}
		// Parse metadata
		try {
			metadata = Metadata.Construct(data);
            data.Free();
            data = null;
			InnerWrapHandleMetadata(false, context);
		} catch (MetadataParseException e) {
			OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, e), false, context);
		} catch (EOFException e) {
			// This is a metadata error too.
			OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, e), false, context);
		} catch (InsufficientDiskSpaceException e) {
		    OnFailure(new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE), false, context);
		} catch (IOException e) {
			// Bucket error?
			OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, e), false, context);
		} finally {
		    if(data != null) data.Free();
		}
	}

	protected internal override void OnSuccess(FetchResult result, ClientContext context) {
		lock (this) {
			// So a SingleKeyListener isn't created.
			finished = true;
		}
		if(parent.IsCancelled()) {
			if(logMINOR)
				Logger.Minor(this, "Parent is cancelled");
			result.AsBucket().Free();
			OnFailure(new FetchException(FetchExceptionMode.CANCELLED), false, context);
			return;
		}
		if((!ctx.ignoreTooManyPathComponents) && (!metaStrings.JIsEmpty()) && isFinal) {
			// Some meta-strings left
			if(addedMetaStrings > 0) {
				// Should this be an error?
				// It would be useful to be able to fetch the data ...
				// On the other hand such inserts could cause unpredictable results?
				// Would be useful to make a redirect to the key we actually fetched.
				rcb.OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, "Invalid metadata: too many path components in redirects", thisKey), this, context);
			} else {
				// TOO_MANY_PATH_COMPONENTS
				// report to user
				if(logMINOR) {
					Logger.Minor(this, "Too many path components: for "+uri+" meta="+metaStrings.ToString());
				}
				FreenetURI tryURI = uri;
				tryURI = tryURI.DropLastMetaStrings(metaStrings.Size());
				rcb.OnFailure(new FetchException(FetchExceptionMode.TOO_MANY_PATH_COMPONENTS, result.Size(), (rcb == parent), result.GetMimeType(), tryURI), this, context);
			}
			result.AsBucket().Free();
			return;
		} else if(result.Size() > ctx.maxOutputLength) {
			rcb.OnFailure(new FetchException(FetchExceptionMode.TOO_BIG, result.Size(), (rcb == parent), result.GetMimeType()), this, context);
			result.AsBucket().Free();
		} else {
            // Break locks, don't run filtering on FEC thread etc etc.
		    context.GetJobRunner(Persistent()).QueueInternal(new PersistentJob(context => {
		            rcb.OnSuccess(new SingleFileStreamGenerator(result.AsBucket(), persistent), result.GetMetadata(), decompressors, this, context);
		            return true;
		        }));
		}
	}

	private bool topDontCompress = false;
	private short topCompatibilityMode = 0;

	/**
	 * Handle the current metadata. I.e. do something with it: transition to a splitfile, look up a manifest, etc.
	 * LOCKING: Synchronized as it changes so many variables; if we want to write the structure to disk, we don't
	 * want this running at the same time.
	 * LOCKING: Therefore it should not directly call e.g. onFailed, innerWrapHandleMetadata, other stuff that might
	 * cause lots of stuff to happen on other objects, eventually ClientRequestScheduler gets locked -> deadlock. This is
	 * irrelevant for persistent requests however, as they are single thread.
	 * @throws FetchException
	 * @throws MetadataParseException
	 * @throws ArchiveFailureException
	 * @throws ArchiveRestartException
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void HandleMetadata(ClientContext context) {
		if(uri == null) {
		    throw new NullReferenceException("uri = null on SFI?? "+this);
		}
		lock (this) {
			if(cancelled)
				return;
			// So a SingleKeyListener isn't created.
			finished = true;
		}
		while(true) {
			if(metaSnoop != null) {
				if(metaSnoop.SnoopMetadata(metadata, context)) {
					Cancel(context);
					return;
				}
			}
			if(metaStrings.JIsEmpty()) {
				if(metadata.HasTopData()) {
					if((metadata.topSize > ctx.maxOutputLength) ||
							(metadata.topCompressedSize > ctx.maxTempLength)) {
						// Just in case...
						if(metadata.IsSimpleRedirect() || metadata.IsSplitfile()) clientMetadata.MergeNoOverwrite(metadata.GetClientMetadata()); // even splitfiles can have mime types!
						throw new FetchException(FetchExceptionMode.TOO_BIG, metadata.topSize, true, clientMetadata.GetMIMEType());
					}
					rcb.OnExpectedTopSize(metadata.topSize, metadata.topCompressedSize, metadata.topBlocksRequired, metadata.topBlocksTotal, context);
					topCompatibilityMode = metadata.GetTopCompatibilityCode();
					topDontCompress = metadata.GetTopDontCompress();
				}
				HashResult[] hashes = metadata.GetHashes();
				if(hashes != null) {
					rcb.OnHashes(hashes, context);
				}
			}
			if(metadata.IsSimpleManifest()) {
				if(logMINOR) Logger.Minor(this, "Is simple manifest");
				string name;
				if(metadata.CountDocuments() == 1 && metadata.GetDocument("") != null && metadata.GetDocument("").IsSimpleManifest()) {
					Logger.Error(this, "Manifest is called \"\" for "+this, new Exception("error"));
					name = "";
				} else if(metaStrings.JIsEmpty()) {
					FreenetURI u = uri;
					string last = u.LastMetaString();
					if(last == null || !last.JIsEmpty())
						u = u.AddMetaStrings(new string[] { "" });
					else
						u = null;
					throw new FetchException(FetchExceptionMode.NOT_ENOUGH_PATH_COMPONENTS, -1, false, null, u);
				}
				else name = RemoveMetaString();
				// Since metadata is a document, we just replace metadata here
				if(logMINOR) Logger.Minor(this, "Next meta-string: "+name+" length "+name.Length+" for "+this);
				if(name == null) {
					if(!persistent) {
						metadata = metadata.GetDefaultDocument();
					} else {
						metadata = metadata.GrabDefaultDocument();
					}
					if(metadata == null)
						throw new FetchException(FetchExceptionMode.NOT_ENOUGH_PATH_COMPONENTS, -1, false, null, uri.AddMetaStrings(new string[] { "" }));
				} else {
					if(!persistent) {
						Metadata origMd = metadata;
						metadata = origMd.GetDocument(name);
						if (metadata != null && metadata.IsSymbolicShortlink()) {
							string oldName = name;
							name = metadata.GetSymbolicShortlinkTargetName();
							if (oldName.JEquals(name)) throw new FetchException(FetchExceptionMode.INVALID_METADATA, "redirect loop: "+name);
							metadata = origMd.GetDocument(name);
						}
						thisKey = thisKey.PushMetaString(name);
					} else {
						Metadata newMeta = metadata.GrabDocument(name);
						if (newMeta != null && newMeta.IsSymbolicShortlink()) {
							string oldName = name;
							name = newMeta.GetSymbolicShortlinkTargetName();
							if (oldName.JEquals(name)) throw new FetchException(FetchExceptionMode.INVALID_METADATA, "redirect loop: "+name);
							newMeta = metadata.GetDocument(name);
						}
						metadata = newMeta;
						thisKey = thisKey.PushMetaString(name);
					}
					if(metadata == null)
						throw new FetchException(FetchExceptionMode.NOT_IN_ARCHIVE, "can't find "+name);
				}
				continue; // loop
			} else if(metadata.IsArchiveManifest()) {
				if(logMINOR) Logger.Minor(this, "Is archive manifest (type="+metadata.GetArchiveType()+" codec="+metadata.GetCompressionCodec()+')');
				if(metaStrings.JIsEmpty() && ctx.returnZIPManifests) {
					// Just return the archive, whole.
					metadata.SetSimpleRedirect();
					continue;
				}
				// First we need the archive metadata.
				// Then parse it. Then we may need to fetch something from inside the archive.
				// It's more efficient to keep the existing ah if we can, and it is vital in
				// the case of binary blobs.
				if(ah == null || !ah.GetKey().JEquals(thisKey)) {
					// Do loop detection on the archive that we are about to fetch.
					actx.DoLoopDetection(thisKey);
					ah = context.archiveManager.MakeHandler(thisKey, metadata.GetArchiveType(), metadata.GetCompressionCodec(),
							(parent is ClientGetter ? ((ClientGetter)parent).CollectingBinaryBlob() : false), persistent);
				}
				archiveMetadata = metadata;
				metadata = null; // Copied to archiveMetadata, so do not need to clear it
				// ah is set. This means we are currently handling an archive.
				IBucket metadataBucket;
				metadataBucket = ah.GetMetadata(actx, context.archiveManager);
				if(metadataBucket != null) {
					try {
						metadata = Metadata.Construct(metadataBucket);
						metadataBucket.Free();
					} catch (InsufficientDiskSpaceException e) {
					    throw new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE);
					} catch (IOException e) {
						// Bucket error?
						throw new FetchException(FetchExceptionMode.BUCKET_ERROR, e);
					}
				} else {
					bool persistent = this.persistent;
					FetchArchive(false, archiveMetadata, ArchiveManager.METADATA_NAME, Anon.Of(new Anon_ArchiveExtractCallback(), __a => { __a.gotBucket_ = (data, context) => {
							if(logMINOR) Logger.Minor(__a, "gotBucket on "+this+" persistent="+persistent);
							try {
								metadata = Metadata.Construct(data);
								data.Free();
								InnerWrapHandleMetadata(true, context);
							} catch (MetadataParseException e) {
								// Invalid metadata
								OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, e), false, context);
								return;
							} catch (IOException e) {
								// Bucket error?
								OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, e), false, context);
								return;
							}
						}; __a.notInArchive_ = (context) => {
							OnFailure(new FetchException(FetchExceptionMode.INTERNAL_ERROR, "No metadata in container! Cannot happen as ArchiveManager should synthesise some!"), false, context);
						}; __a.onFailed_ = (e, context) => {
							this.OnFailure(new FetchException(e), false, context);
						}; __a.onFailed_2 = (e, context) => {
							this.OnFailure(new FetchException(e), false, context);
						}; }), context); // will result in this function being called again
					return;
				}
				metadataBucket.Free();
				continue;
			} else if(metadata.IsArchiveMetadataRedirect()) {
				if(logMINOR) Logger.Minor(this, "Is archive-metadata");
				// Fetch it from the archive
				if(ah == null)
					throw new FetchException(FetchExceptionMode.UNKNOWN_METADATA, "Archive redirect not in an archive manifest");
				string filename = metadata.GetArchiveInternalName();
				if(logMINOR) Logger.Minor(this, "Fetching "+filename);
				IBucket dataBucket = ah.Get(filename, actx, context.archiveManager);
				if(dataBucket != null) {
					if(logMINOR) Logger.Minor(this, "Returning data");
					Metadata newMetadata;
					try {

						newMetadata = Metadata.Construct(dataBucket);
						dataBucket.Free();
					} catch (InsufficientDiskSpaceException e) {
					    throw new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE);
					} catch (IOException e) {
						throw new FetchException(FetchExceptionMode.BUCKET_ERROR);
					}
					lock (this) {
						metadata = newMetadata;
					}
					continue;
				} else {
					if(logMINOR) Logger.Minor(this, "Fetching archive (thisKey="+thisKey+ ')');
					// Metadata cannot contain pointers to files which don't exist.
					// We enforce this in ArchiveHandler.
					// Therefore, the archive needs to be fetched.
					FetchArchive(true, archiveMetadata, filename, Anon.Of(new Anon_ArchiveExtractCallback(), __a => { __a.gotBucket_ = (data, context) => {
							if(logMINOR) Logger.Minor(__a, "Returning data");
							Metadata newMetadata;
							try {
								newMetadata = Metadata.Construct(data);
								lock (this) {
									metadata = newMetadata;
								}
								InnerWrapHandleMetadata(true, context);
							} catch (IOException e) {
								OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR), false, context);
							} catch (MetadataParseException e) {
								OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA), false, context);
							} finally {
								data.Free();
							}
						}; __a.notInArchive_ = (context) => {
							OnFailure(new FetchException(FetchExceptionMode.NOT_IN_ARCHIVE), false, context);
						}; __a.onFailed_ = (e, context) => {
							this.OnFailure(new FetchException(e), false, context);
						}; __a.onFailed_2 = (e, context) => {
							this.OnFailure(new FetchException(e), false, context);
						}; }), context);
					// Will call back into this function when it has been fetched.
					return;
				}
			} else if(metadata.IsArchiveInternalRedirect()) {
				if(logMINOR) Logger.Minor(this, "Is archive-internal redirect");
				clientMetadata.MergeNoOverwrite(metadata.GetClientMetadata());
				string mime = clientMetadata.GetMIMEType();
				if(mime != null) rcb.OnExpectedMIME(clientMetadata, context);
				if(metaStrings.JIsEmpty() && isFinal && clientMetadata.GetMIMETypeNoParams() != null && ctx.allowedMIMETypes != null &&
						!ctx.allowedMIMETypes.JContains(clientMetadata.GetMIMETypeNoParams())) {
					throw new FetchException(FetchExceptionMode.WRONG_MIME_TYPE, -1, false, clientMetadata.GetMIMEType());
				}
				// Fetch it from the archive
				if(ah == null)
					throw new FetchException(FetchExceptionMode.UNKNOWN_METADATA, "Archive redirect not in an archive manifest");
				string filename = metadata.GetArchiveInternalName();
				if(logMINOR) Logger.Minor(this, "Fetching "+filename);
				IBucket dataBucket = ah.Get(filename, actx, context.archiveManager);
				if(dataBucket != null) {
					if(logMINOR) Logger.Minor(this, "Returning data");
					IBucket @out;
					try {
						// Data will not be freed until client is finished with it.
						if(persistent) {
							@out = context.persistentBucketFactory.MakeBucket(dataBucket.Size());
							BucketTools.Copy(dataBucket, @out);
							dataBucket.Free();
						} else {
							@out = dataBucket;
						}
					} catch (InsufficientDiskSpaceException e) {
					    throw new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE);
					} catch (IOException e) {
						throw new FetchException(FetchExceptionMode.BUCKET_ERROR);
					}
					// Return the data
					OnSuccess(new FetchResult(clientMetadata, @out), context);

					return;
				} else {
					if(logMINOR) Logger.Minor(this, "Fetching archive (thisKey="+thisKey+ ')');
					// Metadata cannot contain pointers to files which don't exist.
					// We enforce this in ArchiveHandler.
					// Therefore, the archive needs to be fetched.
					FetchArchive(true, archiveMetadata, filename, Anon.Of(new Anon_ArchiveExtractCallback(), __a => { __a.gotBucket_ = (data, context) => {
							if(logMINOR) Logger.Minor(__a, "Returning data");
							// Because this will be processed immediately, and because the callback uses a StreamGenerator,
							// we can simply pass in the output bucket, even if it is not persistent.
							// If we ever change it so a StreamGenerator can be saved, we'll have to copy here.
							// Transient buckets should throw if attempted to store.
							OnSuccess(new FetchResult(clientMetadata, data), context);
						}; __a.notInArchive_ = (context) => {
							OnFailure(new FetchException(FetchExceptionMode.NOT_IN_ARCHIVE), false, context);
						}; __a.onFailed_ = (e, context) => {
							this.OnFailure(new FetchException(e), false, context);
						}; __a.onFailed_2 = (e, context) => {
							this.OnFailure(new FetchException(e), false, context);
						}; }), context);
					// Will call back into this function when it has been fetched.
					return;
				}
			} else if(metadata.IsMultiLevelMetadata()) {
				if(logMINOR) Logger.Minor(this, "Is multi-level metadata");
				// Fetch on a second SingleFileFetcher, like with archives.
				metadata.SetSimpleRedirect();
				SingleFileFetcher f = new SingleFileFetcher(this, persistent, false, metadata, new MultiLevelMetadataCallback(this), ctx, context);
				// Clear our own metadata so it can be garbage collected, it will be replaced by whatever is fetched.
				// The new fetcher has our metadata so we don't need to removeMetadata().
				this.metadata = null;
				// We must transition to the sub-fetcher so that if the request is cancelled, it will get deleted.
				parent.OnTransition(this, f, context);

				// Break locks. Must not call onFailure(), etc, from within SFF lock.
				context.GetJobRunner(persistent).QueueInternal(new PersistentJob(context => {
				        f.InnerWrapHandleMetadata(true, context);
				        return true;
				    }));
				return;
			} else if(metadata.IsSingleFileRedirect()) {
				if(logMINOR) Logger.Minor(this, "Is single-file redirect");
				clientMetadata.MergeNoOverwrite(metadata.GetClientMetadata()); // even splitfiles can have mime types!
				if(!clientMetadata.IsTrivial()) {
					rcb.OnExpectedMIME(clientMetadata, context);
					if(logMINOR) Logger.Minor(this, "MIME type is "+clientMetadata);
				}

				string mimeType = clientMetadata.GetMIMETypeNoParams();
				if(mimeType != null && ArchiveManager.ARCHIVE_TYPE.IsUsableArchiveType(mimeType) && !metaStrings.JIsEmpty()) {
					// Looks like an implicit archive, handle as such
					metadata.SetArchiveManifest();
					// Pick up MIME type from inside archive
					clientMetadata.Clear();
					if(logMINOR) Logger.Minor(this, "Handling implicit container... (redirect)");
					continue;
				}

				if(metaStrings.JIsEmpty() && isFinal && mimeType != null && ctx.allowedMIMETypes != null &&
						!ctx.allowedMIMETypes.JContains(mimeType)) {
					throw new FetchException(FetchExceptionMode.WRONG_MIME_TYPE, -1, false, clientMetadata.GetMIMEType());
				}

				// Simple redirect
				// Just create a new SingleFileFetcher
				// Which will then fetch the target URI, and call the rcd.success
				// Hopefully!
				FreenetURI newURI = metadata.GetSingleTarget();
				if(logMINOR) Logger.Minor(this, "Redirecting to "+newURI);
				ClientKey redirectedKey;
				try {
					BaseClientKey k = BaseClientKey.GetBaseKey(newURI);
					if(k is ClientKey)
						redirectedKey = (ClientKey) k;
					else
						// FIXME do we want to allow redirects to USKs?
						// Without redirects to USKs, all SSK and CHKs are static.
						// This may be a desirable property.
						throw new FetchException(FetchExceptionMode.UNKNOWN_METADATA, "Redirect to a USK");
				} catch (MalformedURLException e) {
					throw new FetchException(FetchExceptionMode.INVALID_URI, e);
				}
				List<string> newMetaStrings = newURI.ListMetaStrings();

				// Move any new meta strings to beginning of our list of remaining meta strings
				while(!newMetaStrings.JIsEmpty()) {
					string o = newMetaStrings.JRemove(newMetaStrings.Size()-1);
					metaStrings.JAdd(0, o);
					addedMetaStrings++;
				}

				SingleFileFetcher f = new SingleFileFetcher(parent, rcb, clientMetadata, redirectedKey, metaStrings, this.uri, addedMetaStrings, ctx, deleteFetchContext, realTimeFlag, actx, ah, archiveMetadata, maxRetries, recursionLevel, false, token, true, isFinal, topDontCompress, topCompatibilityMode, context, false);
				this.deleteFetchContext = false;
				if((redirectedKey is ClientCHK) && !((ClientCHK)redirectedKey).IsMetadata()) {
					rcb.OnBlockSetFinished(this, context);
					byte [] redirectedCryptoKey = ((ClientCHK)redirectedKey).GetCryptoKey();
					if (key is ClientCHK && !JavaArrays.Equals(
							((ClientCHK)key).GetCryptoKey(),
							redirectedCryptoKey))
						redirectedCryptoKey = null;
					// not splitfile, synthesize CompatibilityMode event
					rcb.OnSplitfileCompatibilityMode(
							metadata.GetMinCompatMode(),
							metadata.GetMaxCompatMode(),
							redirectedCryptoKey,
							!((ClientCHK)redirectedKey).IsCompressed(),
							true, true,
							context);
				}
				if(metadata.IsCompressed()) {
					COMPRESSOR_TYPE codec = metadata.GetCompressionCodec();
					f.AddDecompressor(codec);
				}
				parent.OnTransition(this, f, context);
				f.Schedule(context);
				// All done! No longer our problem!
				archiveMetadata = null; // passed on
				return;
			} else if(metadata.IsSplitfile()) {
				if(logMINOR) Logger.Minor(this, "Fetching splitfile");

				clientMetadata.MergeNoOverwrite(metadata.GetClientMetadata()); // even splitfiles can have mime types!

				string mimeType = clientMetadata.GetMIMETypeNoParams();
				if(mimeType != null && ArchiveManager.ARCHIVE_TYPE.IsUsableArchiveType(mimeType) && !metaStrings.JIsEmpty()) {
					// Looks like an implicit archive, handle as such
					metadata.SetArchiveManifest();
					// Pick up MIME type from inside archive
					clientMetadata.Clear();
					if(logMINOR) Logger.Minor(this, "Handling implicit container... (splitfile)");
					continue;
				} else {
					if(!clientMetadata.IsTrivial())
						rcb.OnExpectedMIME(clientMetadata, context);
				}

				if(metaStrings.JIsEmpty() && isFinal && mimeType != null && ctx.allowedMIMETypes != null &&
						!ctx.allowedMIMETypes.JContains(mimeType)) {
					// Just in case...
					long len = metadata.UncompressedDataLength();
					throw new FetchException(FetchExceptionMode.WRONG_MIME_TYPE, len, false, clientMetadata.GetMIMEType());
				}

				// Splitfile (possibly compressed)

				if(metadata.IsCompressed()) {
					COMPRESSOR_TYPE codec = metadata.GetCompressionCodec();
					AddDecompressor(codec);
				}

				if(isFinal && !ctx.ignoreTooManyPathComponents) {
					if(!metaStrings.JIsEmpty()) {
						// Some meta-strings left
						if(addedMetaStrings > 0) {
							// Should this be an error?
							// It would be useful to be able to fetch the data ...
							// On the other hand such inserts could cause unpredictable results?
							// Would be useful to make a redirect to the key we actually fetched.
							rcb.OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, "Invalid metadata: too many path components in redirects", thisKey), this, context);
						} else {
							// TOO_MANY_PATH_COMPONENTS
							// report to user
							FreenetURI tryURI = uri;
							tryURI = tryURI.DropLastMetaStrings(metaStrings.Size());
							rcb.OnFailure(new FetchException(FetchExceptionMode.TOO_MANY_PATH_COMPONENTS, metadata.UncompressedDataLength(), (rcb == parent), clientMetadata.GetMIMEType(), tryURI), this, context);
						}
						// Just in case...
						return;
					}
				} else
					if(logMINOR) Logger.Minor(this, "Not finished: rcb="+rcb+" for "+this);

				long len_1 = metadata.DataLength();
				long uncompressedLen = metadata.IsCompressed() ? metadata.UncompressedDataLength() : len_1;

				if((uncompressedLen > ctx.maxOutputLength) ||
						(len_1 > ctx.maxTempLength)) {
					// Just in case...
					bool compressed = metadata.IsCompressed();
					throw new FetchException(FetchExceptionMode.TOO_BIG, uncompressedLen, isFinal && decompressors.Size() <= (compressed ? 1 : 0), clientMetadata.GetMIMEType());
				}

				IClientGetState sf;
				bool reallyFinal = isFinal;
				if(isFinal && !parent.IsCurrentState(this)) {
				    Logger.Error(this, "isFinal but not the current state for "+this,
				            new Exception("error"));
				    reallyFinal = false;
				}
				sf = new SplitFileFetcher(metadata, rcb, parent, ctx, realTimeFlag,
				        decompressors, clientMetadata, token, topDontCompress,
				        topCompatibilityMode, persistent, thisKey, reallyFinal, context);
				this.deleteFetchContext = false;
				parent.OnTransition(this, sf, context);
				sf.Schedule(context);
				rcb.OnBlockSetFinished(this, context);
				// Clear our own metadata, we won't need it any more.
				// Note that SplitFileFetcher() above will have used the keys from the metadata,
				// and will have removed them from it so they don't get removed here.
				// Lack of garbage collection in db4o is a PITA!
				// For multi-level metadata etc see above.
				return;
			} else {
				Logger.Error(this, "Don't know what to do with metadata: "+metadata);
				throw new FetchException(FetchExceptionMode.UNKNOWN_METADATA);
			}
		}
	}

	private string RemoveMetaString() {
		string name = metaStrings.JRemove(0);
		if(addedMetaStrings > 0) addedMetaStrings--;
		return name;
	}

	private void AddDecompressor(COMPRESSOR_TYPE codec) {
		if(logMINOR)
			Logger.Minor(this, "Adding decompressor: "+codec+" on "+this, new Exception("debug"));
		decompressors.JAdd(codec);
	}

	private void FetchArchive(bool forData, Metadata meta, string element, IArchiveExtractCallback callback, ClientContext context) {
		if(logMINOR) Logger.Minor(this, "fetchArchive()");
		// Fetch the archive
		// How?
		// Spawn a separate SingleFileFetcher,
		// which fetches the archive, then calls
		// our Callback, which unpacks the archive, then
		// reschedules us.
		Metadata newMeta = (Metadata) meta.Clone();
		newMeta.SetSimpleRedirect();
		SingleFileFetcher f;
		// FIXME arguable archive data is "temporary", but
		// this will use ctx.maxOutputLength
		f = new SingleFileFetcher(this, persistent, true, newMeta, new ArchiveFetcherCallback(this, forData, element, callback), new FetchContext(ctx, FetchContext.SET_RETURN_ARCHIVES, true, null), context);
		if(logMINOR) Logger.Minor(this, "fetchArchive(): "+f);
		// Fetch the archive. The archive fetcher callback will unpack it, and either call the element
		// callback, or just go back around handleMetadata() on this, which will see that the data is now
		// available.

		// We need to transition here, so that everything gets deleted if we are cancelled during the archive fetch phase.
		parent.OnTransition(this, f, context);

        // Break locks. Must not call onFailure(), etc, from within SFF lock.
		context.GetJobRunner(persistent).QueueInternal(new PersistentJob(context => {
                f.InnerWrapHandleMetadata(true, context);
                return true;
            }));
	}

	// LOCKING: If transient, DO NOT call this method from within handleMetadata.
	protected internal virtual void InnerWrapHandleMetadata(bool notFinalizedSize, ClientContext context) {
		try {
			HandleMetadata(context);
		} catch (MetadataParseException e) {
			OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, e), false, context);
		} catch (FetchException e) {
			if(notFinalizedSize)
				e.SetNotFinalizedSize();
			OnFailure(e, false, context);
		} catch (ArchiveFailureException e) {
			OnFailure(new FetchException(e), false, context);
		} catch (ArchiveRestartException e) {
			OnFailure(new FetchException(e), false, context);
		}
	}

	public class ArchiveFetcherCallback : IGetCompletionCallback{
	internal SingleFileFetcher outer;
        internal readonly bool wasFetchingFinalData;
		internal readonly string element;
		internal readonly IArchiveExtractCallback callback;
		/** For activation we need to know whether we are persistent even though the parent may not have been activated yet */
		internal readonly bool persistent;
		internal HashResult[] hashes;
		internal readonly FetchContext ctx;

		internal ArchiveFetcherCallback(SingleFileFetcher outer, bool wasFetchingFinalData, string element, IArchiveExtractCallback cb) { this.outer = outer;
			this.wasFetchingFinalData = wasFetchingFinalData;
			this.element = element;
			this.callback = cb;
			this.persistent = outer.persistent;
			this.ctx = outer.ctx;
		}

		public virtual void OnSuccess(IStreamGenerator streamGenerator, ClientMetadata clientMetadata, IReadOnlyList<ICompressor> decompressors, IClientGetState state, ClientContext context) {
			Stream output = null;
			PipedInputStream pipeIn = new PipedInputStream();
			PipedOutputStream pipeOut = new PipedOutputStream();
			IBucket data = null;
			// FIXME not strictly correct and unnecessary - archive size already checked against ctx.max*Length inside SingleFileFetcher
			long maxLen = Math.Min(ctx.maxTempLength, ctx.maxOutputLength);
			try {
				data = context.GetBucketFactory(persistent).MakeBucket(maxLen);
				output = data.GetOutputStream();
				if(decompressors != null) {
					if(logMINOR) Logger.Minor(this, "decompressing...");
					pipeOut.Connect(pipeIn);
					DecompressorThreadManager decompressorManager =  new DecompressorThreadManager(pipeIn, decompressors, maxLen);
					pipeIn = decompressorManager.Execute();
					ClientGetWorkerThread worker = new ClientGetWorkerThread(new BufferedInputStream(pipeIn), output, null, null , ctx.GetSchemeHostAndPort(), null, false, null, null, null, context.linkFilterExceptionProvider);
					worker.Start();
					streamGenerator.WriteTo(pipeOut, context);
					decompressorManager.WaitFinished();
					worker.WaitFinished();
				} else streamGenerator.WriteTo(output, context);
				// We want to see anything thrown when these are closed.
				output.Close(); output = null;
				pipeOut.Close(); pipeOut = null;
				pipeIn.Close(); pipeIn = null;
			} catch (Exception t) {
				Logger.Error(this, "Caught "+t, t);
				OnFailure(new FetchException(FetchExceptionMode.INTERNAL_ERROR, t), state, context);
				return;
			} finally {
				Closer.Close(pipeOut);
				Closer.Close(pipeIn);
				Closer.Close(output);
			}
			if(outer.key is ClientSSK) {
				// Fetching the container is essentially a full success, we should update the latest known good.
				context.uskManager.CheckUSK(outer.uri, persistent, false);
			}

			// Run directly, even if persistent.
			outer.parent.OnTransition(state, outer, context);
			InnerSuccess(data, context);
		}

		internal virtual void InnerSuccess(IBucket data, ClientContext context) {
			try {
				if(hashes != null) {
					Stream @is = null;
					try {
						@is = data.GetInputStream();
						MultiHashInputStream hasher = new MultiHashInputStream(@is, HashResult.MakeBitmask(hashes));
						byte[] buf = new byte[32768];
						while(hasher.JRead(buf) > 0);
						hasher.Close();
						@is = null;
						HashResult[] results = hasher.GetResults();
						if(!HashResult.StrictEquals(results, hashes)) {
							OnFailure(new FetchException(FetchExceptionMode.CONTENT_HASH_FAILED), outer, context);
							return;
						}
					} catch (InsufficientDiskSpaceException e) {
					    OnFailure(new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE), outer, context);
					} catch (IOException e) {
						OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, e), outer, context);
						return;
					} finally {
						Closer.Close(@is);
					}
				}
				outer.ah.ExtractToCache(data, outer.actx, element, callback, context.archiveManager, context);
			} catch (ArchiveFailureException e) {
				outer.OnFailure(new FetchException(e), false, context);
				return;
			} catch (ArchiveRestartException e) {
				outer.OnFailure(new FetchException(e), false, context);
				return;
			} finally {
				data.Free();
			}
			if(callback != null) return;
			outer.InnerWrapHandleMetadata(true, context);
		}

		public virtual void OnFailure(FetchException e, IClientGetState state, ClientContext context) {
			// Force fatal as the fetcher is presumed to have made a reasonable effort.
			outer.OnFailure(e, true, context);
		}

		public virtual void OnBlockSetFinished(IClientGetState state, ClientContext context) {
			if(wasFetchingFinalData) {
				outer.rcb.OnBlockSetFinished(outer, context);
			}
		}

		public virtual void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
			// Ignore
		}

		public virtual void OnExpectedMIME(ClientMetadata metadata, ClientContext context) {
			// Ignore
		}

		public virtual void OnExpectedSize(long size, ClientContext context) {
			outer.rcb.OnExpectedSize(size, context);
		}

		public virtual void OnFinalizedMetadata() {
			// Ignore
		}

		public virtual void OnExpectedTopSize(long size, long compressed, int blocksReq, int blocksTotal, ClientContext context) {
			// Ignore
		}

		public virtual void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max, byte[] splitfileKey, bool dontCompress, bool bottomLayer, bool definitiveAnyway, ClientContext context) {
			// This is fetching an archive, which may or may not contain the file we are looking for (it includes metadata).
			// So we are definitely not the bottom layer nor definitive.
			outer.rcb.OnSplitfileCompatibilityMode(min, max, splitfileKey, dontCompress, false, false, context);
		}

		public virtual void OnHashes(HashResult[] hashes, ClientContext context) {
			this.hashes = hashes;
		}

	}

	public class MultiLevelMetadataCallback : IGetCompletionCallback{
	internal SingleFileFetcher outer;
        internal readonly bool persistent;
		internal readonly FetchContext ctx;

		internal MultiLevelMetadataCallback(SingleFileFetcher outer) { this.outer = outer;
			this.persistent = outer.persistent;
			this.ctx = outer.ctx;
		}

		public virtual void OnSuccess(IStreamGenerator streamGenerator, ClientMetadata clientMetadata, IReadOnlyList<ICompressor> decompressors, IClientGetState state, ClientContext context) {
			Stream output = null;
			PipedInputStream pipeIn = new PipedInputStream();
			PipedOutputStream pipeOut = new PipedOutputStream();
			IBucket finalData = null;
			// does matter only on pre-1255 keys (1255 keys have top block sizes)
			// FIXME would save at most few tics on decompression
			// and block allocation;
			// To be effective should try guess minimal possible size earlier by the number of segments
			long maxLen = Math.Min(ctx.maxTempLength, ctx.maxOutputLength);
			try {
				finalData = context.GetBucketFactory(persistent).MakeBucket(maxLen);
				output = finalData.GetOutputStream();
				if(decompressors != null) {
					if(logMINOR) Logger.Minor(this, "decompressing...");
					pipeIn.Connect(pipeOut);
					DecompressorThreadManager decompressorManager =  new DecompressorThreadManager(pipeIn, decompressors, maxLen);
					pipeIn = decompressorManager.Execute();
					ClientGetWorkerThread worker = new ClientGetWorkerThread(new BufferedInputStream(pipeIn), output, null, null, ctx.GetSchemeHostAndPort(), null, false, null, null, null, context.linkFilterExceptionProvider);
					worker.Start();
					streamGenerator.WriteTo(pipeOut, context);
					decompressorManager.WaitFinished();
					worker.WaitFinished();
					// ClientGetWorkerThread will close output.
				} else {
				    streamGenerator.WriteTo(output, context);
				    output.Close();
				}

			} catch (Exception t) {
				Logger.Error(this, "Caught "+t, t);
				OnFailure(new FetchException(FetchExceptionMode.INTERNAL_ERROR, t), state, context);
				return;
			} finally {
				Closer.Close(pipeOut);
				Closer.Close(pipeIn);
				Closer.Close(output);
			}

			try {
				outer.parent.OnTransition(state, outer, context);
				//FIXME: Pass an InputStream here, and save ourselves a Bucket
				Metadata meta = Metadata.Construct(finalData);
				lock (outer) {
					outer.metadata = meta;
				}
				outer.InnerWrapHandleMetadata(true, context);
			} catch (MetadataParseException e) {
				outer.OnFailure(new FetchException(FetchExceptionMode.INVALID_METADATA, e), false, context);
				return;
			} catch (InsufficientDiskSpaceException e) {
			    outer.OnFailure(new FetchException(FetchExceptionMode.NOT_ENOUGH_DISK_SPACE), false, context);
			    return;
			} catch (IOException e) {
				// Bucket error?
				outer.OnFailure(new FetchException(FetchExceptionMode.BUCKET_ERROR, e), false, context);
				return;
			} finally {
				finalData.Free();
			}
		}

		public virtual void OnFailure(FetchException e, IClientGetState state, ClientContext context) {
			outer.parent.OnTransition(state, outer, context);
			// Pass it on; fetcher is assumed to have retried as appropriate already, so this is fatal.
			outer.OnFailure(e, true, context);
		}

		public virtual void OnBlockSetFinished(IClientGetState state, ClientContext context) {
			// Ignore as we are fetching metadata here
		}

		public virtual void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
			// Ignore
		}

		public virtual void OnExpectedMIME(ClientMetadata mime, ClientContext context) {
			// Ignore
		}

		public virtual void OnExpectedSize(long size, ClientContext context) {
			outer.rcb.OnExpectedSize(size, context);
		}

		public virtual void OnFinalizedMetadata() {
			// Ignore
		}

		public virtual void OnExpectedTopSize(long size, long compressed, int blocksReq, int blocksTotal, ClientContext context) {
			// Ignore
		}

		public virtual void OnSplitfileCompatibilityMode(CompatibilityMode min, CompatibilityMode max, byte[] splitfileKey, bool dontCompress, bool bottomLayer, bool definitiveAnyway, ClientContext context) {
			// Pass through definitiveAnyway as the top block may include the details.
			// Hence we can get them straight away rather than waiting for the bottom layer.
			outer.rcb.OnSplitfileCompatibilityMode(min, max, splitfileKey, dontCompress, false, definitiveAnyway, context);
		}

		public virtual void OnHashes(HashResult[] hashes, ClientContext context) {
			// Ignore
		}

	}

	/**
	 * Create a fetcher for a key.
	 */
	public static IClientGetState Create(ClientRequester requester, IGetCompletionCallback cb,
			FreenetURI uri, FetchContext ctx, ArchiveContext actx,
			int maxRetries, int recursionLevel, bool dontTellClientGet, long l, bool isEssential,
			bool isFinal, ClientContext context, bool realTimeFlag, bool hasInitialMetadata) {
		BaseClientKey key = null;
		if(!hasInitialMetadata)
			key = BaseClientKey.GetBaseKey(uri);
		if((!uri.HasMetaStrings()) &&
				!ctx.allowSplitfiles && !ctx.followRedirects &&
				key is ClientKey && (!hasInitialMetadata))
			return new SimpleSingleFileFetcher((ClientKey)key, maxRetries, ctx, requester, cb, isEssential, false, l, context, false, realTimeFlag);
		if(key is ClientKey || hasInitialMetadata)
			return new SingleFileFetcher(requester, cb, null, (ClientKey)key, new List<string>(uri.ListMetaStrings()), uri, 0, ctx, false, realTimeFlag, actx, null, null, maxRetries, recursionLevel, dontTellClientGet, l, isEssential, isFinal, false, (short)0, context, hasInitialMetadata);
		else {
			return UskCreate(requester, realTimeFlag, cb, (USK)key, new List<string>(uri.ListMetaStrings()), ctx, actx, maxRetries, recursionLevel, dontTellClientGet, l, isEssential, isFinal, context);
		}
	}

	private static IClientGetState UskCreate(ClientRequester requester, bool realTimeFlag, IGetCompletionCallback cb, USK usk, List<string> metaStrings, FetchContext ctx, ArchiveContext actx, int maxRetries, int recursionLevel, bool dontTellClientGet, long l, bool isEssential, bool isFinal, ClientContext context) {
		if(usk.suggestedEdition >= 0) {
			// Return the latest known version but at least suggestedEdition.
			long edition = context.uskManager.LookupKnownGood(usk);
			if(edition <= usk.suggestedEdition) {
				context.uskManager.StartTemporaryBackgroundFetcher(usk, context, ctx, true, realTimeFlag);
				edition = context.uskManager.LookupKnownGood(usk);
				if(edition > usk.suggestedEdition) {
					if(logMINOR) Logger.Minor(typeof(SingleFileFetcher), "Redirecting to edition "+edition);
					cb.OnFailure(new FetchException(FetchExceptionMode.PERMANENT_REDIRECT, usk.Copy(edition).GetURI().AddMetaStrings(metaStrings)), null, context);
					return null;
				} else if(edition == -1 &&
						context.uskManager.LookupLatestSlot(usk) == -1) { // We do not want to be going round and round here!
					// Check the datastore first.
					USKFetcherTag tag =
						context.uskManager.GetFetcher(usk.Copy(usk.suggestedEdition), ctx, false, requester.Persistent(),
								realTimeFlag, new MyUSKFetcherCallback(requester, cb, usk, metaStrings, ctx, actx, realTimeFlag, maxRetries, recursionLevel, dontTellClientGet, l, requester.Persistent(), true), false, context, true);
					if(isEssential)
						requester.AddMustSucceedBlocks(1);
					return tag;

				} else {
					// Transition to SingleFileFetcher
					IGetCompletionCallback myCB =
						new USKProxyCompletionCallback(usk, cb, requester.Persistent());
					// Want to update the latest known good iff the fetch succeeds.
					SingleFileFetcher sf =
						new SingleFileFetcher(requester, myCB, null, usk.GetSSK(), metaStrings,
								usk.GetURI().AddMetaStrings(metaStrings), 0, ctx, false, realTimeFlag, actx, null, null, maxRetries, recursionLevel,
								dontTellClientGet, l, isEssential, isFinal, false, (short)0, context, false);
					return sf;
				}
			} else {
				cb.OnFailure(new FetchException(FetchExceptionMode.PERMANENT_REDIRECT, usk.Copy(edition).GetURI().AddMetaStrings(metaStrings)), null, context);
				return null;
			}
		} else {
			// Do a thorough, blocking search
			USKFetcherTag tag =
				context.uskManager.GetFetcher(usk.Copy(-usk.suggestedEdition), ctx, false, requester.Persistent(),
						realTimeFlag, new MyUSKFetcherCallback(requester, cb, usk, metaStrings, ctx, actx, realTimeFlag, maxRetries, recursionLevel, dontTellClientGet, l, requester.Persistent(), false), false, context, false);
			if(isEssential)
				requester.AddMustSucceedBlocks(1);
			return tag;
		}
	}

	public class MyUSKFetcherCallback : IUSKFetcherTagCallback{
        internal ClientRequester parent;
		internal IGetCompletionCallback cb;
		internal USK usk;
		internal List<string> metaStrings;
		internal FetchContext ctx;
		internal ArchiveContext actx;
		internal int maxRetries;
		internal int recursionLevel;
		internal bool dontTellClientGet;
		internal long token;
		internal bool persistent;
		internal bool realTimeFlag;
		internal bool datastoreOnly;
		internal int hashCode;
		internal USKFetcherTag tag;

		public virtual void SetTag(USKFetcherTag tag, ClientContext context) {
			this.tag = tag;
		}

		public MyUSKFetcherCallback(ClientRequester requester, IGetCompletionCallback cb, USK usk, List<string> metaStrings, FetchContext ctx, ArchiveContext actx, bool realTimeFlag, int maxRetries, int recursionLevel, bool dontTellClientGet, long l, bool persistent, bool datastoreOnly) {
			this.parent = requester;
			this.cb = cb;
			this.usk = usk;
			this.metaStrings = metaStrings;
			this.ctx = ctx;
			this.actx = actx;
			this.maxRetries = maxRetries;
			this.recursionLevel = recursionLevel;
			this.dontTellClientGet = dontTellClientGet;
			this.token = l;
			this.persistent = persistent;
			this.datastoreOnly = datastoreOnly;
			this.hashCode = base.GetHashCode();
			this.realTimeFlag = realTimeFlag;
			if(logMINOR) Logger.Minor(this, "Created "+this+" for "+usk+" and "+cb+" datastore only = "+datastoreOnly);
		}

		public int GetHashCode() {
			return hashCode;
		}

		public virtual void OnFoundEdition(long l, USK newUSK, ClientContext context, bool metadata, short codec, byte[] data, bool newKnownGood, bool newSlotToo) {
			if(l < usk.suggestedEdition && datastoreOnly) {
				l = usk.suggestedEdition;
			}
			ClientSSK key = usk.GetSSK(l);
			try {
				if(l == usk.suggestedEdition || (l == 0 && usk.suggestedEdition == 1)) {
					SingleFileFetcher sf = new SingleFileFetcher(parent, cb, null, key, metaStrings, key.GetURI().AddMetaStrings(metaStrings),
							0, ctx, false, realTimeFlag, actx, null, null, maxRetries, recursionLevel+1, dontTellClientGet, token, false, true, false, (short)0, context, false);
					if(tag != null) {
						cb.OnTransition(tag, sf, context);
					}
					sf.Schedule(context);
				} else {
					cb.OnFailure(new FetchException(FetchExceptionMode.PERMANENT_REDIRECT, newUSK.GetURI().AddMetaStrings(metaStrings)), null, context);
				}
			} catch (FetchException e) {
				cb.OnFailure(e, null, context);
			}
		}

		public virtual void OnFailure(ClientContext context) {
			FetchException e = null;
			if(datastoreOnly) {
				try {
					OnFoundEdition(usk.suggestedEdition, usk, context, false, (short) -1, null, false, false);
					return;
				} catch (Exception t) {
					e = new FetchException(FetchExceptionMode.INTERNAL_ERROR, t);
				}
			}
			if(e == null) e = new FetchException(FetchExceptionMode.DATA_NOT_FOUND, "No USK found");
			if(logMINOR) Logger.Minor(this, "Failing USK with "+e, e);
			if(cb == null)
				throw new NullReferenceException("Callback is null in "+this+" for usk "+usk+" with datastoreOnly="+datastoreOnly);
			cb.OnFailure(e, null, context);
		}

		public virtual void OnCancelled(ClientContext context) {
			cb.OnFailure(new FetchException(FetchExceptionMode.CANCELLED, (string)null), null, context);
		}

		public virtual short GetPollingPriorityNormal() {
			return parent.GetPriorityClass();
		}

		public virtual short GetPollingPriorityProgress() {
			return parent.GetPriorityClass();
		}

	}
}
