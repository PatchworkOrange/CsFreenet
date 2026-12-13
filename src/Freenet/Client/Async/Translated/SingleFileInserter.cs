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
using ARCHIVE_TYPE = Freenet.Client.ArchiveManager.ARCHIVE_TYPE;
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using DocumentType = Freenet.Client.Metadata.DocumentType;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/**
 * Attempt to insert a file. May include metadata.
 * 
 * This stage:
 * Attempt to compress the file. Off-thread if it will take a while.
 * Then hand it off to some combination of SingleBlockInserters and SplitFileInserters, possibly 
 * under the supervision of its own handler class SplitHandler.
 * 
 * WARNING: Changing non-transient members on classes that are Serializable can result in 
 * losing uploads.
 */
public class SingleFileInserter : IClientPutState{
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(SingleFileInserter));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(SingleFileInserter));

	
	internal BaseClientPutter parent;
	internal InsertBlock block;
	private readonly InsertContext ctx;
	internal bool metadata;
	internal IPutCompletionCallback cb;
	internal ARCHIVE_TYPE archiveType;
	/** If true, we are not the top level request, and should not
	 * update our parent to point to us as current put-stage. */
	private readonly bool reportMetadataOnly;
	public readonly object token;
	private readonly bool freeData; // this is being set, but never read ???
	private readonly string targetFilename;
	private readonly bool persistent;
	private bool started;
	private bool cancelled;
	private readonly bool forSplitfile;
	private readonly long origDataLength;
	private readonly long origCompressedDataLength;
	private HashResult[] origHashes;
	/** If true, use random crypto keys for CHKs. */
	private readonly byte[] forceCryptoKey;
	private readonly byte cryptoAlgorithm;
	private readonly bool realTimeFlag;
	/** When positive, means we will return metadata rather than a URI, once the
	 * metadata is under this length. If it is too short it is still possible to
	 * return a URI, but we won't return both. */
	private readonly long metadataThreshold;
	
	// A persistent hashCode is helpful in debugging, and also means we can put
	// these objects into sets etc when we need to.
	
	private readonly int hashCode;
	
	public int GetHashCode() {
		return hashCode;
	}

	/**
	 * @param parent
	 * @param cb
	 * @param block
	 * @param metadata
	 * @param ctx
	 * @param dontCompress
	 * @param getCHKOnly
	 * @param reportMetadataOnly If true, don't insert the metadata, just report it.
	 * @param insertAsArchiveManifest If true, insert the metadata as an archive manifest.
	 * @param freeData If true, free the data when possible.
	 * @param targetFilename 
	 * @param earlyEncode If true, try to get a URI as quickly as possible.
	 * @param metadataThreshold 
	 * @throws InsertException
	 */
	internal SingleFileInserter(BaseClientPutter parent, IPutCompletionCallback cb, InsertBlock block, 
			bool metadata, InsertContext ctx, bool realTimeFlag, bool dontCompress, 
			bool reportMetadataOnly, object token, ARCHIVE_TYPE archiveType,
			bool freeData, string targetFilename, bool forSplitfile, bool persistent, long origDataLength, long origCompressedDataLength, HashResult[] origHashes, byte cryptoAlgorithm, byte[] forceCryptoKey, long metadataThreshold) {
		hashCode = base.GetHashCode();
		this.reportMetadataOnly = reportMetadataOnly;
		this.token = token;
		this.parent = parent;
		this.block = block;
		this.ctx = ctx;
		this.realTimeFlag = realTimeFlag;
		this.metadata = metadata;
		this.cb = cb;
		this.archiveType = archiveType;
		this.freeData = freeData;
		this.targetFilename = targetFilename;
		this.persistent = persistent;
		this.forSplitfile = forSplitfile;
		this.origCompressedDataLength = origCompressedDataLength;
		this.origDataLength = origDataLength;
		this.origHashes = origHashes;
		this.forceCryptoKey = forceCryptoKey;
		this.cryptoAlgorithm = cryptoAlgorithm;
		this.metadataThreshold = metadataThreshold;
		if(logMINOR) Logger.Minor(this, "Created "+this+" persistent="+persistent+" freeData="+freeData);
	}
	
	public virtual void Start(ClientContext context) {
		TryCompress(context);
	}

	internal virtual void OnCompressed(CompressionOutput output, ClientContext context) {
	    lock (this) {
	        if(started) {
	            Logger.Error(this, "Already started, not starting again", new Exception("error"));
	            return;
	        }
	        if(cancelled) {
	            Logger.Error(this, "Already cancelled, not starting");
	            return;
	        }
	    }
		try {
			OnCompressedInner(output, context);
		} catch (InsertException e) {
			cb.OnFailure(e, this, context);
        } catch (Exception t) {
            Logger.Error(this, "Caught in OffThreadCompressor: "+t, t);
            Console.Error.WriteLine("Caught in OffThreadCompressor: "+t);
            t.PrintStackTrace();
            // Try to fail gracefully
			cb.OnFailure(new InsertException(InsertExceptionMode.INTERNAL_ERROR, t, null), this, context);
		}
	}
	
	internal virtual void OnCompressedInner(CompressionOutput output, ClientContext context) {
		HashResult[] hashes = output.hashes;
		long origSize = block.GetData().Size();
		byte[] hashThisLayerOnly = null;
		if(hashes != null && metadata) {
			hashThisLayerOnly = HashResult.Get(hashes, HashType.SHA256);
			hashes = null; // Inherit origHashes
		}
		if(hashes != null) {
			if(logDEBUG) {
				Logger.Debug(this, "Computed hashes for "+this+" for "+block.desiredURI+" size "+origSize);
				foreach (HashResult res in hashes) {
					Logger.Debug(this, res.type.Name()+" : "+res.HashAsHex());
				}
			}
			HashResult[] clientHashes = hashes;
			if(persistent) clientHashes = HashResult.Copy(hashes);
			ctx.eventProducer.ProduceEvent(new ExpectedHashesEvent(clientHashes), context);
			
			// So it is passed on.
			origHashes = hashes;
		} else {
			hashes = origHashes; // Inherit so it goes all the way to the top.
		}
		IRandomAccessBucket bestCompressedData = output.data;
		long bestCompressedDataSize = bestCompressedData.Size();
		IRandomAccessBucket data = bestCompressedData;
		COMPRESSOR_TYPE bestCodec = output.bestCodec;
		
		bool shouldFreeData = freeData;
		if(bestCodec != null) {
			if(logMINOR) Logger.Minor(this, "The best compression algorithm is "+bestCodec+ " we have gained"+ (100-(bestCompressedDataSize*100/origSize)) +"% ! ("+origSize+'/'+bestCompressedDataSize+')');
			shouldFreeData = true; // must be freed regardless of whether the original data was to be freed
			if(freeData) {
				block.GetData().Free();
			}
			block.NullData();
		} else {
			data = block.GetData();
			bestCompressedDataSize = origSize;
		}

		int blockSize;
		int oneBlockCompressedSize;
		
		bool isCHK = false;
		string type = block.desiredURI.GetKeyType();
		bool isUSK = false;
		if(type.JEquals("SSK") || type.JEquals("KSK") || (isUSK = type.JEquals("USK"))) {
			blockSize = SSKBlock.DATA_LENGTH;
			oneBlockCompressedSize = SSKBlock.MAX_COMPRESSED_DATA_LENGTH;
		} else if(type.JEquals("CHK")) {
			blockSize = CHKBlock.DATA_LENGTH;
			oneBlockCompressedSize = CHKBlock.MAX_COMPRESSED_DATA_LENGTH;
			isCHK = true;
		} else {
			throw new InsertException(InsertExceptionMode.INVALID_URI, "Unknown key type: "+type, null);
		}
		
		// Compressed data ; now insert it
		// We do NOT need to switch threads here: the actual compression is done by InsertCompressor on the RealCompressor thread,
		// which then switches either to the database thread or to a new executable to run this method.
		
		if(parent == cb) {
			short codecID = bestCodec == null ? (short)-1 : bestCodec.metadataID;
			ctx.eventProducer.ProduceEvent(new FinishedCompressionEvent(codecID, origSize, bestCompressedDataSize), context);
			if(logMINOR) Logger.Minor(this, "Compressed "+origSize+" to "+data.Size()+" on "+this+" data = "+data);
		}
		
		// Insert it...
		short codecNumber = bestCodec == null ? (short)-1 : bestCodec.metadataID;
		long compressedDataSize = data.Size();
		bool fitsInOneBlockAsIs = bestCodec == null ? compressedDataSize <= blockSize : compressedDataSize <= oneBlockCompressedSize;
		bool fitsInOneCHK = bestCodec == null ? compressedDataSize <= CHKBlock.DATA_LENGTH : compressedDataSize <= CHKBlock.MAX_COMPRESSED_DATA_LENGTH;

		if((fitsInOneBlockAsIs || fitsInOneCHK) && origSize > int.MaxValue)
			throw new InsertException(InsertExceptionMode.INTERNAL_ERROR, "2GB+ should not encode to one block!", null);

		bool noMetadata = ((block.clientMetadata == null) || block.clientMetadata.IsTrivial()) && targetFilename == null;
		if((noMetadata || metadata) && archiveType == null) {
			if(fitsInOneBlockAsIs) {
				if(persistent && (data is INotPersistentBucket))
					data = FixNotPersistent(data, context);
				// Just insert it
				IClientPutState bi =
					CreateInserter(parent, data, codecNumber, ctx, cb, metadata, (int)origSize, -1, true, context, shouldFreeData, forSplitfile);
				if(logMINOR)
					Logger.Minor(this, "Inserting without metadata: "+bi+" for "+this);
				cb.OnTransition(this, bi, context);
				if(ctx.earlyEncode && bi is SingleBlockInserter && isCHK)
					((SingleBlockInserter)bi).GetBlock(context, true);
				bi.Schedule(context);
				if(!isUSK)
					cb.OnBlockSetFinished(this, context);
				lock (this) {
				    started = true;
				}
				if(persistent) {
					block.NullData();
					block = null;
				}
				return;
			}
		}
		if (fitsInOneCHK) {
			// Insert single block, then insert pointer to it
			if(persistent && (data is INotPersistentBucket)) {
				data = FixNotPersistent(data, context);
			}
			if(reportMetadataOnly) {
				SingleBlockInserter dataPutter = new SingleBlockInserter(parent, data, codecNumber, FreenetURI.EMPTY_CHK_URI, ctx, realTimeFlag, cb, metadata, (int)origSize, -1, true, true, token, context, persistent, shouldFreeData, forSplitfile ? ctx.extraInsertsSplitfileHeaderBlock : ctx.extraInsertsSingleBlock, cryptoAlgorithm, forceCryptoKey);
				if(logMINOR)
					Logger.Minor(this, "Inserting with metadata: "+dataPutter+" for "+this);
				Metadata meta = MakeMetadata(archiveType, dataPutter.GetURI(context), hashes);
				cb.OnMetadata(meta, this, context);
				cb.OnTransition(this, dataPutter, context);
				dataPutter.Schedule(context);
				if(!isUSK)
					cb.OnBlockSetFinished(this, context);
				lock (this) {
					// Don't delete them because they are being passed on.
					origHashes = null;
				}
			} else {
				MultiPutCompletionCallback mcb = 
					new MultiPutCompletionCallback(cb, parent, token, persistent, false, ctx.earlyEncode);
				SingleBlockInserter dataPutter = new SingleBlockInserter(parent, data, codecNumber, FreenetURI.EMPTY_CHK_URI, ctx, realTimeFlag, mcb, metadata, (int)origSize, -1, true, false, token, context, persistent, shouldFreeData, forSplitfile ? ctx.extraInsertsSplitfileHeaderBlock : ctx.extraInsertsSingleBlock, cryptoAlgorithm, forceCryptoKey);
				if(logMINOR)
					Logger.Minor(this, "Inserting data: "+dataPutter+" for "+this);
				Metadata meta = MakeMetadata(archiveType, dataPutter.GetURI(context), hashes);
				IRandomAccessBucket metadataBucket;
				try {
					metadataBucket = meta.ToBucket(context.GetBucketFactory(persistent));
				} catch (IOException e) {
					Logger.Error(this, "Caught "+e, e);
					throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
				} catch (MetadataUnresolvedException e) {
					// Impossible, we're not inserting a manifest.
					Logger.Error(this, "Caught "+e, e);
					throw new InsertException(InsertExceptionMode.INTERNAL_ERROR, "Got MetadataUnresolvedException in SingleFileInserter: "+e.ToString(), null);
				}
				IClientPutState metaPutter = CreateInserter(parent, metadataBucket, (short) -1, ctx, mcb, true, (int)origSize, -1, true, context, true, false);
				if(logMINOR)
					Logger.Minor(this, "Inserting metadata: "+metaPutter+" for "+this);
				mcb.AddURIGenerator(metaPutter);
				mcb.JAdd(dataPutter);
				cb.OnTransition(this, mcb, context);
				Logger.Minor(this, ""+mcb+" : data "+dataPutter+" meta "+metaPutter);
				mcb.Arm(context);
				dataPutter.Schedule(context);
				if(ctx.earlyEncode && metaPutter is SingleBlockInserter)
					((SingleBlockInserter)metaPutter).GetBlock(context, true);
				metaPutter.Schedule(context);
				if(!isUSK)
					cb.OnBlockSetFinished(this, context);
				// Deleting origHashes is fine, we are done with them.
			}
			lock (this) {
			    started = true;
			}
			if(persistent) {
				block.NullData();
				block = null;
			}
			return;
		}
		// Otherwise the file is too big to fit into one block
		// We therefore must make a splitfile
		// Job of SplitHandler: when the splitinserter has the metadata,
		// insert it. Then when the splitinserter has finished, and the
		// metadata insert has finished too, tell the master callback.
		ILockableRandomAccessBuffer dataRAF;
        try {
            dataRAF = data.ToRandomAccessBuffer();
        } catch (IOException e) {
            throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
        }
		if(reportMetadataOnly) {
			SplitFileInserter sfi = new SplitFileInserter(persistent, parent, cb, 
			        dataRAF, shouldFreeData, ctx, context, origSize, bestCodec, 
			        block.clientMetadata, metadata, archiveType, cryptoAlgorithm, forceCryptoKey,
			        hashThisLayerOnly, hashes, ctx.dontCompress, parent.GetMinSuccessFetchBlocks(),
			        parent.GetTotalBlocks(), origDataLength, origCompressedDataLength, 
			        realTimeFlag, token);
			if(logMINOR)
				Logger.Minor(this, "Inserting as splitfile: "+sfi+" for "+this);
			cb.OnTransition(this, sfi, context);
			sfi.Schedule(context);
			block.NullData();
			block.NullMetadata();
			lock (this) {
				// Don't delete them because they are being passed on.
				origHashes = null;
			}
		} else {
			CompatibilityMode cmode = ctx.GetCompatibilityMode();
			bool allowSizes = (cmode == CompatibilityMode.COMPAT_CURRENT || cmode.Ordinal() >= CompatibilityMode.COMPAT_1255.Ordinal());
			if(metadata) allowSizes = false;
			SplitHandler sh = new SplitHandler(this, origSize, compressedDataSize, allowSizes);
			SplitFileInserter sfi = new SplitFileInserter(persistent, parent, sh, 
			        dataRAF, shouldFreeData, ctx, context, origSize, bestCodec, 
			        block.clientMetadata, metadata, archiveType, cryptoAlgorithm, forceCryptoKey,
			        hashThisLayerOnly, hashes, ctx.dontCompress, parent.GetMinSuccessFetchBlocks(),
			        parent.GetTotalBlocks(), origDataLength, origCompressedDataLength, 
			        realTimeFlag, token);
			sh.sfi = sfi;
			if(logMINOR)
				Logger.Minor(this, "Inserting as splitfile: "+sfi+" for "+sh+" for "+this);
			cb.OnTransition(this, sh, context);
			sfi.Schedule(context);
			lock (this) {
			    started = true;
			}
			// SplitHandler will need this.origHashes.
		}
	}
	
	private IRandomAccessBucket FixNotPersistent(IRandomAccessBucket data, ClientContext context) {
		bool skip = false;
		try {
			if(!skip) {
			if(logMINOR) Logger.Minor(this, "Copying data from "+data+" length "+data.Size());
			IRandomAccessBucket newData = context.persistentBucketFactory.MakeBucket(data.Size());
			BucketTools.Copy(data, newData);
			data.Free();
			data = newData;
			}
		} catch (IOException e) {
			Logger.Error(this, "Caught "+e+" while copying non-persistent data", e);
			throw new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null);
		}
		// Note that SegmentedBCB *does* support splitting, so we don't need to do anything to the data
		// if it doesn't fit in a single block.
		return data;
	}

	private void TryCompress(ClientContext context) {
		// First, determine how small it needs to be
	    IRandomAccessBucket origData = block.GetData();
	    IRandomAccessBucket data = origData;
		int blockSize;
		int oneBlockCompressedSize;
		bool dontCompress = ctx.dontCompress;
		
		long origSize = data.Size();
		string type = block.desiredURI.GetKeyType().JToUpperCase();
		if(type.JEquals("SSK") || type.JEquals("KSK") || type.JEquals("USK")) {
			blockSize = SSKBlock.DATA_LENGTH;
			oneBlockCompressedSize = SSKBlock.MAX_COMPRESSED_DATA_LENGTH;
		} else if(type.JEquals("CHK")) {
			blockSize = CHKBlock.DATA_LENGTH;
			oneBlockCompressedSize = CHKBlock.MAX_COMPRESSED_DATA_LENGTH;
		} else {
			throw new InsertException(InsertExceptionMode.INVALID_URI, "Unknown key type: "+type, null);
		}
		
		// We always want SHA256, even for small files.
		long wantHashes = 0;
		CompatibilityMode cmode = ctx.GetCompatibilityMode();
		bool atLeast1254 = (cmode == CompatibilityMode.COMPAT_CURRENT || cmode.Ordinal() >= CompatibilityMode.COMPAT_1255.Ordinal());
		if(atLeast1254) {
			// We verify this. We want it for *all* files.
			wantHashes |= HashType.SHA256.bitmask;
			// FIXME: If the user requests it, calculate the others for small files.
			// FIXME maybe the thresholds should be configurable.
			if(data.Size() >= 1024*1024 && !metadata) {
				// SHA1 is common and MD5 is cheap.
				wantHashes |= HashType.SHA1.bitmask;
				wantHashes |= HashType.MD5.bitmask;
			}
			if(data.Size() >= 4*1024*1024 && !metadata) {
				// Useful for cross-network, and cheap.
				wantHashes |= HashType.ED2K.bitmask;
				// Very widely supported for cross-network.
				wantHashes |= HashType.TTH.bitmask;
				// For completeness.
				wantHashes |= HashType.SHA512.bitmask;
			}
		}
		bool tryCompress = (origSize > blockSize) && (!ctx.dontCompress) && (!dontCompress);
		if(tryCompress) {
			InsertCompressor.Start(context, this, origData, oneBlockCompressedSize, context.GetBucketFactory(persistent), persistent, wantHashes, !atLeast1254, context.GetConfig());
		} else {
			if(logMINOR) Logger.Minor(this, "Not compressing "+origData+" size = "+origSize+" block size = "+blockSize);
			HashResult[] hashes = null;
			if(wantHashes != 0) {
				// Need to get the hashes anyway
				NullOutputStream nos = new NullOutputStream();
				MultiHashOutputStream hasher = new MultiHashOutputStream(nos, wantHashes);
				try {
					BucketTools.CopyTo(data, hasher, data.Size());
				} catch (IOException e) {
					throw new InsertException(InsertExceptionMode.BUCKET_ERROR, "I/O error generating hashes", e, null);
				}
				hashes = hasher.GetResults();
			}
			CompressionOutput output = new CompressionOutput(data, null, hashes);
			context.GetJobRunner(persistent).QueueNormalOrDrop(new PersistentJob(context => {
                    OnCompressed(output, context);
                    return true;
                }));
		}
	}
	
	private Metadata MakeMetadata(ARCHIVE_TYPE archiveType, FreenetURI uri, HashResult[] hashes) {
		Metadata meta = null;
		bool allowTopBlocks = origDataLength != 0;
		int req = 0;
		int total = 0;
		long data = 0;
		long compressed = 0;
		bool topDontCompress = false;
		CompatibilityMode topCompatibilityMode = CompatibilityMode.COMPAT_UNKNOWN;
		if(allowTopBlocks) {
			req = parent.GetMinSuccessFetchBlocks();
			total = parent.totalBlocks;
			topDontCompress = ctx.dontCompress;
			topCompatibilityMode = ctx.GetCompatibilityMode();
			data = origDataLength;
			compressed = origCompressedDataLength;
		}
		if(archiveType != null)
			meta = new Metadata(DocumentType.ARCHIVE_MANIFEST, archiveType, null, uri, block.clientMetadata, data, compressed, req, total, topDontCompress, topCompatibilityMode, hashes);
		else // redirect
			meta = new Metadata(DocumentType.SIMPLE_REDIRECT, archiveType, null, uri, block.clientMetadata, data, compressed, req, total, topDontCompress, topCompatibilityMode, hashes);
		if(targetFilename != null) {
			IDictionary<string, object> hm = new JavaHashMap<string, object>();
			hm.JPut(targetFilename, meta);
			meta = Metadata.MkRedirectionManifestWithMetadata(hm);
		}
		return meta;
	}

	/**
	 * Create an inserter, either for a USK or a single block.
	 * @param forSplitfile Whether this insert is above a splitfile. This
	 * affects whether we do multiple inserts of the same block. */
	private IClientPutState CreateInserter(BaseClientPutter parent, IBucket data, short compressionCodec, 
			InsertContext ctx, IPutCompletionCallback cb, bool isMetadata, int sourceLength, int token, 
			bool addToParent, ClientContext context, bool freeData, bool forSplitfile) {
		
		FreenetURI uri = block.desiredURI;
		uri.CheckInsertURI(); // will throw an exception if needed
		
		if(uri.GetKeyType().JEquals("USK")) {
			try {
				return new USKInserter(parent, data, compressionCodec, uri, ctx, cb, isMetadata, sourceLength, token, 
					addToParent, this.token, context, freeData, persistent, realTimeFlag, forSplitfile ? ctx.extraInsertsSplitfileHeaderBlock : ctx.extraInsertsSingleBlock, cryptoAlgorithm, forceCryptoKey);
			} catch (MalformedURLException e) {
				throw new InsertException(InsertExceptionMode.INVALID_URI, e, null);
			}
		} else {
			SingleBlockInserter sbi = 
				new SingleBlockInserter(parent, data, compressionCodec, uri, ctx, realTimeFlag, cb, isMetadata, sourceLength, token, 
						addToParent, false, this.token, context, persistent, freeData, forSplitfile ? ctx.extraInsertsSplitfileHeaderBlock : ctx.extraInsertsSingleBlock, cryptoAlgorithm, forceCryptoKey);
			// pass uri to SBI
			block.NullURI();
			return sbi;
		}
		
	}
	
	/**
	 * When we get the metadata, start inserting it to our target key.
	 * When we have inserted both the metadata and the splitfile,
	 * call the master callback.
	 */
	public class SplitHandler : IPutCompletionCallback, IClientPutState{
	internal SingleFileInserter outer;
        internal IClientPutState sfi;
		internal IClientPutState metadataPutter;
		internal bool finished;
		internal bool splitInsertSuccess;
		internal bool metaInsertSuccess;
		internal bool splitInsertSetBlocks;
		internal bool metaInsertSetBlocks;
		internal bool metaInsertStarted;
		internal bool metaFetchable;
		internal bool persistent;
		internal long origDataLength;
		internal long origCompressedDataLength;
		internal bool resumed;
		
		// A persistent hashCode is helpful in debugging, and also means we can put
		// these objects into sets etc when we need to.
		
		internal readonly int hashCode;
		
		public int GetHashCode() {
			return hashCode;
		}

		public SplitHandler(SingleFileInserter outer, long origDataLength, long origCompressedDataLength, bool allowSizes) { this.outer = outer;
			// Default constructor
			this.persistent = outer.persistent;
			this.hashCode = base.GetHashCode();
			this.origDataLength = allowSizes ? origDataLength : 0;
			this.origCompressedDataLength = allowSizes ? origCompressedDataLength : 0;
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void OnTransition(IClientPutState oldState, IClientPutState newState, ClientContext context) {
			if(persistent) { // FIXME debug-point
				if(logMINOR) Logger.Minor(this, "Transition: "+oldState+" -> "+newState);
			}
			if(oldState == sfi)
				sfi = newState;
			if(oldState == metadataPutter)
				metadataPutter = newState;
		}
		
		public virtual void OnSuccess(IClientPutState state, ClientContext context) {
			if(logMINOR) Logger.Minor(this, "onSuccess("+state+") for "+this);
			bool lateStart = false;
			lock (this) {
				if(finished){
					return;
				}
				if(state == sfi) {
					if(logMINOR) Logger.Minor(this, "Splitfile insert succeeded for "+this+" : "+state);
					splitInsertSuccess = true;
					if(!metaInsertSuccess && !metaInsertStarted) {
						lateStart = true;
						// Cannot remove yet because not created metadata inserter yet.
					} else {
						sfi = null;
						if(logMINOR) Logger.Minor(this, "Metadata already started for "+this+" : success="+metaInsertSuccess+" started="+metaInsertStarted);
					}
				} else if(state == metadataPutter) {
					if(logMINOR) Logger.Minor(this, "Metadata insert succeeded for "+this+" : "+state);
					metaInsertSuccess = true;
					metadataPutter = null;
				} else {
					Logger.Error(this, "Unknown: "+state+" for "+this, new Exception("debug"));
				}
				if(splitInsertSuccess && metaInsertSuccess) {
					if(logMINOR) Logger.Minor(this, "Both succeeded for "+this);
					finished = true;
					if(outer.freeData)
						outer.block.Free();
					else {
						outer.block.NullData();
					}
				}
			}
			if(lateStart) {
				if(StartMetadata(context)) {
					lock (this) {
						sfi = null;
					}
				}
			}
			if(finished) {
				outer.cb.OnSuccess(this, context);
			}
		}

		public virtual void OnFailure(InsertException e, IClientPutState state, ClientContext context) {
			bool toFail = true;
			lock (this) {
				if(logMINOR)
					Logger.Minor(this, "onFailure(): "+e+" on "+state+" on "+this+" sfi = "+sfi+" metadataPutter = "+metadataPutter);
				if(state == sfi) {
					sfi = null;
				} else if(state == metadataPutter) {
					metadataPutter = null;
				} else {
					Logger.Error(this, "onFailure() on unknown state "+state+" on "+this, new Exception("debug"));
				}
				if(finished){
					toFail = false; // Already failed
				}
			}
			// fail() will cancel the other one, so we don't need to.
			// When it does, it will come back here, and we won't call fail(), because fail() has already set finished = true.
			if(toFail)
			Fail(e, context);
		}

		public virtual void OnMetadata(Metadata meta, IClientPutState state, ClientContext context) {
			InsertException e = null;
			if(logMINOR) Logger.Minor(this, "Got metadata for "+this+" from "+state);
			lock (this) {
				if(finished) return;
				if(outer.reportMetadataOnly) {
					if(state != sfi) {
						Logger.Error(this, "Got metadata from unknown object "+state+" when expecting to report metadata");
						return;
					}
					metaInsertSuccess = true;
				} else if(state == metadataPutter) {
					Logger.Error(this, "Got metadata for metadata");
					e = new InsertException(InsertExceptionMode.INTERNAL_ERROR, "Did not expect to get metadata for metadata inserter", null);
				} else if(state != sfi) {
					Logger.Error(this, "Got metadata from unknown state "+state+" sfi="+sfi+" metadataPutter="+metadataPutter+" on "+this+" persistent="+persistent, new Exception("debug"));
					e = new InsertException(InsertExceptionMode.INTERNAL_ERROR, "Got metadata from unknown state", null);
				} else {
					// Already started metadata putter ? (in which case we've got the metadata twice)
					if(metadataPutter != null) return;
					if(metaInsertSuccess) return;
				}
			}
			if(outer.reportMetadataOnly) {
				outer.cb.OnMetadata(meta, this, context);
				return;
			}
			if(e != null) {
				OnFailure(e, state, context);
				return;
			}
			
			byte[] metaBytes;
			try {
				metaBytes = meta.WriteToByteArray();
			} catch (MetadataUnresolvedException e1) {
				Logger.Error(this, "Impossible: "+e1, e1);
				Fail((InsertException)new InsertException(InsertExceptionMode.INTERNAL_ERROR, "MetadataUnresolvedException in SingleFileInserter.SplitHandler: "+e1, null).InitCause(e1), context);
				return;
			}
			
			string metaPutterTargetFilename = outer.targetFilename;
			
			if(outer.targetFilename != null) {
				
				if(metaBytes.Length <= short.MaxValue) {
					IDictionary<string, object> hm = new JavaHashMap<string, object>();
					hm.JPut(outer.targetFilename, meta);
					meta = Metadata.MkRedirectionManifestWithMetadata(hm);
					metaPutterTargetFilename = null;
					try {
						metaBytes = meta.WriteToByteArray();
					} catch (MetadataUnresolvedException e1) {
						Logger.Error(this, "Impossible (2): "+e1, e1);
						Fail((InsertException)new InsertException(InsertExceptionMode.INTERNAL_ERROR, "MetadataUnresolvedException in SingleFileInserter.SplitHandler(2): "+e1, null).InitCause(e1), context);
						return;
					}
				}
			}
			
			IRandomAccessBucket metadataBucket;
			try {
				metadataBucket = BucketTools.MakeImmutableBucket(context.GetBucketFactory(persistent), metaBytes);
			} catch (IOException e1) {
				InsertException ex = new InsertException(InsertExceptionMode.BUCKET_ERROR, e1, null);
				Fail(ex, context);
				return;
			}
			ClientMetadata m = meta.GetClientMetadata();
			CompatibilityMode cmode = outer.ctx.GetCompatibilityMode();
			if(!(cmode == CompatibilityMode.COMPAT_CURRENT || cmode.Ordinal() >= CompatibilityMode.COMPAT_1255.Ordinal()))
				m = null;
			if(outer.metadataThreshold > 0 && metaBytes.Length < outer.metadataThreshold) {
				// FIXME what to do about m ???
				// I.e. do the other layers of metadata already include the content type?
				// It's probably already included in the splitfile, but need to check that, and test it.
				lock (this) {
					metaInsertSuccess = true;
				}
				outer.cb.OnMetadata(metadataBucket, state, context);
				return;
			}
			InsertBlock newBlock = new InsertBlock(metadataBucket, m, outer.block.desiredURI);
			lock (this) {
			    // Only the bottom layer in a multi-level splitfile pyramid has randomised keys. The rest are unpredictable anyway, and this ensures we only need to supply one key when reinserting.
			    metadataPutter = new SingleFileInserter(outer.parent, this, newBlock, true, outer.ctx, outer.realTimeFlag, false, false, outer.token, outer.archiveType, true, metaPutterTargetFilename, true, persistent, origDataLength, origCompressedDataLength, outer.origHashes, outer.cryptoAlgorithm, outer.forceCryptoKey, outer.metadataThreshold);
			    if(outer.origHashes != null) {
			        // It gets passed on, and the last one deletes it.
			        outer.origHashes = null;
			    }
			    // If EarlyEncode, then start the metadata insert ASAP, to get the key.
			    // Otherwise, wait until the data is fetchable (to improve persistence).
			    if(logMINOR)
			        Logger.Minor(this, "Created metadata putter for "+this+" : "+metadataPutter+" bucket "+metadataBucket+" size "+metadataBucket.Size());
			    if(!(outer.ctx.earlyEncode || splitInsertSuccess)) return;
			}
			if(logMINOR) Logger.Minor(this, "Putting metadata on "+metadataPutter+" from "+sfi+" ("+((SplitFileInserter)sfi).GetLength()+ ')');
			if(!StartMetadata(context)) {
				Logger.Error(this, "onMetadata() yet unable to start metadata due to not having all URIs?!?!");
				Fail(new InsertException(InsertExceptionMode.INTERNAL_ERROR, "onMetadata() yet unable to start metadata due to not having all URIs", null), context);
				return;
			}
			lock (this) {
				if(splitInsertSuccess && sfi != null) {
					sfi = null;
				}
			}
				
		}

		internal virtual void Fail(InsertException e, ClientContext context) {
			if(logMINOR) Logger.Minor(this, "Failing: "+e, e);
			IClientPutState oldSFI = null;
			IClientPutState oldMetadataPutter = null;
			lock (this) {
				if(finished){
					return;
				}
				finished = true;
				oldSFI = sfi;
				oldMetadataPutter = metadataPutter;
			}
			if(oldSFI != null)
				oldSFI.Cancel(context);
			if(oldMetadataPutter != null)
				oldMetadataPutter.Cancel(context);
			lock (this) {
				if(outer.freeData)
					outer.block.Free();
				else {
					outer.block.NullData();
				}
			}
			outer.cb.OnFailure(e, this, context);
		}

		public virtual BaseClientPutter GetParent() {
			return outer.parent;
		}

		public virtual void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
			if(persistent) // FIXME debug-point
				if(logMINOR) Logger.Minor(this, "onEncode() for "+this+" : "+state+" : "+key);
			lock (this) {
				if(state != metadataPutter) {
					if(logMINOR) Logger.Minor(this, "ignored onEncode() for "+this+" : "+state);
					return;
				}
			}
			outer.cb.OnEncode(key, this, context);
		}

		public virtual void Cancel(ClientContext context) {
			if(logMINOR) Logger.Minor(this, "Cancelling "+this);
			IClientPutState oldSFI = null;
			IClientPutState oldMetadataPutter = null;
			lock (this) {
				oldSFI = sfi;
				oldMetadataPutter = metadataPutter;
			}
			if(oldSFI != null)
				oldSFI.Cancel(context);
			if(oldMetadataPutter != null)
				oldMetadataPutter.Cancel(context);
			
			// FIXME in the other cases, fail() and onSuccess(), we only free when
			// we set finished. But we haven't set finished here. Can we rely on 
			// the callback and not do anything here? Note that it is in fact safe
			// to double-free, it's not safe to not free.
			if(outer.freeData) {
				outer.block.Free();
			} else {
				outer.block.NullData();
			}
		}

		public virtual void OnBlockSetFinished(IClientPutState state, ClientContext context) {
			lock (this) {
				if(state == sfi)
					splitInsertSetBlocks = true;
				else if (state == metadataPutter)
					metaInsertSetBlocks = true;
				else
					if(logMINOR) Logger.Minor(this, "Unrecognised: "+state+" in onBlockSetFinished()");
				if(!(splitInsertSetBlocks && metaInsertSetBlocks)) 
					return;
			}
			outer.cb.OnBlockSetFinished(this, context);
		}

		public virtual void Schedule(ClientContext context) {
			sfi.Schedule(context);
		}

		public virtual object GetToken() {
			return outer.token;
		}

		public virtual void OnFetchable(IClientPutState state) {

			if(persistent) // FIXME debug-point
				if(logMINOR) Logger.Minor(this, "onFetchable on "+this);
			
			if(logMINOR) Logger.Minor(this, "onFetchable("+state+ ')');
			
			bool meta;
			
			lock (this) {
				meta = (state == metadataPutter);
				if(meta) {
					if(!metaInsertStarted) {
						Logger.Error(this, "Metadata insert not started yet got onFetchable for it: "+state+" on "+this);
					}
					if(logMINOR) Logger.Minor(this, "Metadata fetchable"+(metaFetchable?"":" already"));
					if(metaFetchable) return;
					metaFetchable = true;
				} else {
					if(state != sfi) {
						Logger.Error(this, "onFetchable for unknown state "+state);
						return;
					}
					if(logMINOR) Logger.Minor(this, "Data fetchable");
					if(metaInsertStarted) return;
				}
			}
			
			if(meta) {
				outer.cb.OnFetchable(this);
			}
		}
		
		/**
		 * Start fetching metadata.
		 * @param container
		 * @param context
		 * @return True unless we don't have all URI's and so can't remove sfi.
		 */
		internal virtual bool StartMetadata(ClientContext context) {
			if(persistent) // FIXME debug-point
				if(logMINOR) Logger.Minor(this, "startMetadata() on "+this);
			try {
				IClientPutState putter;
				lock (this) {
					if(metaInsertStarted) return true;
					putter = metadataPutter;
					if(putter == null) {
						if(logMINOR) Logger.Minor(this, "Cannot start metadata yet: no metadataPutter");
					} else
						metaInsertStarted = true;
				}
				if(putter != null) {
					if(logMINOR) Logger.Minor(this, "Starting metadata inserter: "+putter+" for "+this);
					putter.Schedule(context);
					if(logMINOR) Logger.Minor(this, "Started metadata inserter: "+putter+" for "+this);
					return true;
				} else {
					return false;
				}
			} catch (InsertException e1) {
				Logger.Error(this, "Failing "+this+" : "+e1, e1);
				Fail(e1, context);
				return true;
			}
		}
		
		public virtual void OnMetadata(IBucket meta, IClientPutState state, ClientContext context) {
			if(logMINOR) Logger.Minor(this, "Got metadata bucket for "+this+" from "+state);
			bool freeIt = false;
			lock (this) {
				if(finished) return;
				if(state == metadataPutter) {
					// Okay, return it.
				} else if(state == sfi) {
					if(metadataPutter != null) {
						Logger.Error(this, "Got metadata from "+sfi+" even though already started inserting metadata on the next layer on "+this+" !!");
						freeIt = true;
					} else {
						// Okay, return it.
						metaInsertSuccess = true; // Not going to start it now, so effectively it has succeeded.
					}
				} else if(outer.reportMetadataOnly) {
					if(state != sfi) {
						Logger.Error(this, "Got metadata from unknown object "+state+" when expecting to report metadata");
						return;
					}
					metaInsertSuccess = true;
				} else {
					Logger.Error(this, "Got metadata from unknown object "+state);
					freeIt = true;
				}
			}
			if(freeIt) {
				meta.Free();
				return;
			}
			outer.cb.OnMetadata(meta, this, context);
		}

        public virtual void OnResume(ClientContext context) {
            lock (this) {
                if(resumed) return;
                resumed = true;
            }
            if(sfi != null)
                sfi.OnResume(context);
            if(metadataPutter != null)
                metadataPutter.OnResume(context);
            if(sfi != null)
                sfi.Schedule(context);
            if(metadataPutter != null) {
                if(outer.ctx.earlyEncode || sfi == null || metaInsertStarted)
                    metadataPutter.Schedule(context);
            }
        }

        public virtual void OnShutdown(ClientContext context) {
            IClientPutState splitfileInserter;
            IClientPutState metadataInserter;
            lock (this) {
                splitfileInserter = sfi;
                metadataInserter = metadataPutter;
            }
            if(splitfileInserter != null)
                splitfileInserter.OnShutdown(context);
            if(metadataInserter != null)
                metadataInserter.OnShutdown(context);
        }
		
	}

	public virtual BaseClientPutter GetParent() {
		return parent;
	}

	internal virtual InsertContext GetInsertContext() {
		return ctx;
	}

	public virtual void Cancel(ClientContext context) {
		if(logMINOR) Logger.Minor(this, "Cancel "+this);
		lock (this) {
			if(cancelled) return;
			cancelled = true;
		}
		if(freeData) {
			block.Free();
		}
		// Must call onFailure so get removeFrom()'ed
		cb.OnFailure(new InsertException(InsertExceptionMode.CANCELLED), this, context);
	}

	public virtual void Schedule(ClientContext context) {
		Start(context);
	}

	public virtual object GetToken() {
		return token;
	}

	public virtual void OnStartCompression(COMPRESSOR_TYPE ctype, ClientContext context) {
		if(parent == cb) {
			if(ctx == null) throw new NullReferenceException();
			if(ctx.eventProducer == null) throw new NullReferenceException();
			ctx.eventProducer.ProduceEvent(new StartedCompressionEvent(ctype), context);
		}
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool Cancelled() {
		return cancelled;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual bool Started() {
		return started;
	}
	
	private bool resumed = false;

    public virtual void OnResume(ClientContext context) {
        lock (this) {
            if(resumed) return;
            resumed = true;
        }
        if(block != null && block.GetData() != null)
            block.GetData().OnResume(context);
        if(cb != null && cb != parent)
            cb.OnResume(context);
        lock (this) {
            if(started || cancelled) return;
        }
        TryCompress(context);
    }

    public virtual void OnShutdown(ClientContext context) {
        // Ignore.
    }

}
