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
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/**
 * Compress a file in order to insert it. This class acts as a tag in the database to ensure that inserts
 * are not forgotten about, and also can be run on a non-database thread from an executor.
 *
 * @author toad
 */
public class InsertCompressor : ICompressJob {

	/** The SingleFileInserter we report to. We were created by it and when we have compressed our data we will
	 * call a method to process it and schedule the data. */
	public readonly SingleFileInserter inserter;
	/** The original data */
	internal IRandomAccessBucket origData;
	/** If we can get it into one block, don't compress any further */
	public readonly int minSize;
	/** BucketFactory */
	public readonly IBucketFactory bucketFactory;
	public readonly bool persistent;
	public readonly string compressorDescriptor;
	private bool scheduled;
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(InsertCompressor));
	private readonly long generateHashes;
	private readonly bool pre1254;
	private readonly Freenet.Config.Config config;


	public InsertCompressor(SingleFileInserter inserter, IRandomAccessBucket origData, int minSize, IBucketFactory bf,
							bool persistent, long generateHashes, bool pre1254, Freenet.Config.Config config) {
		this.inserter = inserter;
		this.origData = origData;
		this.minSize = minSize;
		this.bucketFactory = bf;
		this.persistent = persistent;
		this.compressorDescriptor = inserter.GetInsertContext().compressorDescriptor;
		this.generateHashes = generateHashes;
		this.pre1254 = pre1254;
		this.config = config;
	}

	public virtual void Init(ClientContext ctx) {
		lock (this) {
			// Can happen with the above activation and lazy query evaluation.
			if(scheduled) {
				Logger.Error(this, "Already scheduled compression, not rescheduling");
				return;
			}
			scheduled = true;
		}
		if(logMINOR)
			Logger.Minor(this, "Compressing "+this+" : origData.size="+origData.Size()+" for "+inserter+" origData="+origData+" hashes="+generateHashes);
		ctx.rc.EnqueueNewJob(this);
	}

	public virtual void TryCompress(ClientContext context) {
		long origSize = origData.Size();
		long origNumberOfBlocks = origSize/CHKBlock.DATA_LENGTH;
		COMPRESSOR_TYPE bestCodec = null;
		IRandomAccessBucket bestCompressedData = origData;
		long bestCompressedDataSize = origSize;
		long bestNumberOfBlocks = origNumberOfBlocks;

		HashResult[] hashes = null;

		if(logMINOR) Logger.Minor(this, "Attempt to compress the data");
		// Try to compress the data.
		// Try each algorithm, starting with the fastest and weakest.
		// Stop when run out of algorithms, or the compressed data fits in a single block.
		try {
			COMPRESSOR_TYPE[] comps = COMPRESSOR_TYPE.GetCompressorsArray(compressorDescriptor);
			bool first = true;
			long amountOfDataToCheckCompressionRatio = config.JGet("node").GetLong("amountOfDataToCheckCompressionRatio");
			int minimumCompressionPercentage = config.JGet("node").GetInt("minimumCompressionPercentage");
			foreach (COMPRESSOR_TYPE comp in comps) {
				bool shouldFreeOnFinally = true;
				IRandomAccessBucket result = null;
				try {
					if(logMINOR)
						Logger.Minor(this, "Attempt to compress using " + comp);
					// Only produce if we are compressing *the original data*
					if(persistent) {
						context.jobRunner.Queue(new PersistentJob(context => {
								inserter.OnStartCompression(comp, context);
								return false;
							}), NativeThread.NORM_PRIORITY+1);
					} else {
						try {
							inserter.OnStartCompression(comp, context);
						} catch (Exception t) {
							Logger.Error(this, "Transient insert callback threw "+t, t);
						}
					}

					Stream @is = null;
					Stream os = null;
					MultiHashInputStream hasher = null;
					try {
						@is = origData.GetInputStream();
						result = bucketFactory.MakeBucket(-1);
						os = result.GetOutputStream();
						if(first && generateHashes != 0) {
							if(logMINOR) Logger.Minor(this, "Generating hashes: "+generateHashes);
							@is = hasher = new MultiHashInputStream(@is, generateHashes);
						}
						try {
							comp.Compress(@is, os, origSize, bestCompressedDataSize,
									amountOfDataToCheckCompressionRatio, minimumCompressionPercentage);
						} catch (Exception e) when (e is CompressionOutputSizeException || e is CompressionRatioException) {
							if(hasher != null) {
								int eof;
								do {
									@is.Skip(long.MaxValue);
									eof = @is.JRead();
								} while (eof != -1);
								hashes = hasher.GetResults();
								first = false;
							}
							continue; // try next compressor type
						} catch (Exception e) {
							// ArithmeticException has been seen in bzip2 codec.
							Logger.Error(this, "Compression failed with codec "+comp+" : "+e, e);
							// Try the next one
							// RuntimeException is iffy, so lets not try the hasher.
							continue;
						}
						if(hasher != null) {
							hashes = hasher.GetResults();
							first = false;
						}
					} finally {
						Closer.Close(@is);
						Closer.Close(os);
					}
					long resultSize = result.Size();
					long resultNumberOfBlocks = resultSize/CHKBlock.DATA_LENGTH;
					// minSize is {SSKBlock,CHKBlock}.MAX_COMPRESSED_DATA_LENGTH
					if(resultSize <= minSize) {
						if(logMINOR)
							Logger.Minor(this, "New size " + resultSize + " smaller then minSize " + minSize);

						bestCodec = comp;
						if(bestCompressedData != null && bestCompressedData != origData)
							// Don't need to removeFrom() : we haven't stored it.
							bestCompressedData.Free();
						bestCompressedData = result;
						bestCompressedDataSize = resultSize;
						bestNumberOfBlocks = resultNumberOfBlocks;
						shouldFreeOnFinally = false;
						break;
					}
					if(resultNumberOfBlocks < bestNumberOfBlocks) {
						if(logMINOR)
							Logger.Minor(this, "New size "+resultSize+" ("+resultNumberOfBlocks+" blocks) better than old best "+bestCompressedDataSize+ " ("+bestNumberOfBlocks+" blocks)");
						if(bestCompressedData != null && bestCompressedData != origData)
							bestCompressedData.Free();
						bestCompressedData = result;
						bestCompressedDataSize = resultSize;
						bestNumberOfBlocks = resultNumberOfBlocks;
						bestCodec = comp;
						shouldFreeOnFinally = false;
					}
				} catch (PersistenceDisabledException e) {
				    if(!context.jobRunner.ShuttingDown())
				        Logger.Error(this, "Database disabled compressing data", new Exception("error"));
					shouldFreeOnFinally = true;
					if(bestCompressedData != null && bestCompressedData != origData && bestCompressedData != result)
						bestCompressedData.Free();
				} finally {
					if(shouldFreeOnFinally && (result != null) && result != origData)
						result.Free();
				}

			}

			CompressionOutput output = new CompressionOutput(bestCompressedData, bestCodec, hashes);

			if(persistent) {

				context.jobRunner.Queue(new PersistentJob(context => {
						inserter.OnCompressed(output, context);
						return true;
					}), NativeThread.NORM_PRIORITY+1);
			} else {
				// We do it off thread so that RealCompressor can release the semaphore
				context.GetMainExecutor().Execute(new PrioRunnable(() => {
						try {
							inserter.OnCompressed(output, context);
						} catch (Exception t) {
							Logger.Error(this, "Caught "+t+" running compression job", t);
						}
					}, NativeThread.NORM_PRIORITY), "Insert thread for "+this);
			}
		} catch (PersistenceDisabledException e) {
			Logger.Error(this, "Database disabled compressing data", new Exception("error"));
			if(bestCompressedData != null && bestCompressedData != origData)
				bestCompressedData.Free();
		} catch (InvalidCompressionCodecException e) {
			Fail(new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null), context, bestCompressedData);
		} catch (IOException e) {
			Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null), context, bestCompressedData);
		}
	}

	private void Fail(InsertException ie, ClientContext context, IBucket bestCompressedData) {
		if(persistent) {
			try {
				context.jobRunner.Queue(new PersistentJob(context => {
						inserter.cb.OnFailure(ie, inserter, context);
						return true;
					}), NativeThread.NORM_PRIORITY+1);
			} catch (PersistenceDisabledException e1) {
				Logger.Error(this, "Database disabled compressing data", new Exception("error"));
				if(bestCompressedData != null && bestCompressedData != origData)
					bestCompressedData.Free();
			}
		} else {
			inserter.cb.OnFailure(ie, inserter, context);
		}
	}

	/**
	 * Create an InsertCompressor, add it to the database, schedule it.
	 * @param ctx
	 * @param inserter
	 * @param origData
	 * @param minSize
	 * @param bf
	 * @param persistent
	 * @param generateHashes
	 * @param pre1254
	 * @return
	 */
	public static InsertCompressor Start(ClientContext ctx, SingleFileInserter inserter, IRandomAccessBucket origData,
				int minSize, IBucketFactory bf, bool persistent, long generateHashes, bool pre1254, Freenet.Config.Config config) {
		InsertCompressor compressor = new InsertCompressor(inserter, origData, minSize, bf, persistent, generateHashes, pre1254, config);
		compressor.Init(ctx);
		return compressor;
	}

	public virtual void OnFailure(InsertException e, IClientPutState c, ClientContext context) {
		if(persistent) {
			try {
				context.jobRunner.Queue(new PersistentJob(context => {
						inserter.cb.OnFailure(e, inserter, context);
						return true;
					}), NativeThread.NORM_PRIORITY+1);
			} catch (PersistenceDisabledException e1) {
				// Can't do anything
			}
		} else {
			inserter.cb.OnFailure(e, inserter, context);
		}

	}

}
