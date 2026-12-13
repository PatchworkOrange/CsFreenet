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
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using ARCHIVE_TYPE = Freenet.Client.ArchiveManager.ARCHIVE_TYPE;
using DocumentType = Freenet.Client.Metadata.DocumentType;
using SimpleManifestComposer = Freenet.Client.Metadata.SimpleManifestComposer;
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
 * <P>Base class for site insertion.
 * This class contains all the insert logic, but not any 'pack logic'.
 * The pack logic have to be implement in a subclass in makePutHandlers.
 * <P>
 * Internal container redirect URIs:
 *  The internal container URIs should be always redirects to CHKs, not just include the metadata into manifest only.
 *  The (assumed) default behavior is the reuse of containers between editions,
 *  also ArchiveManger want to have a URI given, not Metadata.
 *  This rule also makes site update code/logic much more easier.
 * <P>
 * <DL>
 * <DT>container mode: <DD>the metadata are inside the root container (the final URI points to an archive)
 * <DT>freeform mode: <DD>the metadata are inserted separately.(the final URI points to a SimpleManifest)
 * </DL>
 * 
 * WARNING: Changing non-transient members on classes that are Serializable can result in 
 * restarting downloads or losing uploads.
 * </P>
 * @see freenet.client.async.PlainManifestPutter PlainManifestPutter, freenet.client.async.DefaultManifestPutter DefaultManifestPutter
 * 
 */
public abstract class BaseManifestPutter : ManifestPutter {
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(BaseManifestPutter));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(BaseManifestPutter));

	
	/**
	 * ArchivePutHandler - wrapper for ContainerInserter
	 *
	 * Archives are not part of the site structure, they are used to group files that
	 * not fit into a container (for example a directory with a bazillion files in it)
	 * Archives are always inserted as CHK, references to items in it
	 * are normal redirects to CHK@blah,blub,AA/nameinarchive
	 *
	 */
	public class ArchivePutHandler : PutHandler {
        internal ArchivePutHandler(BaseManifestPutter outer, BaseManifestPutter bmp, PutHandler parent, string name, IDictionary<string, object> data, FreenetURI insertURI) : base(outer, bmp, parent, name, null, outer.containerPutHandlers) {
			this.origSFI = new ContainerInserter(this, this, data, insertURI, outer.ctx, false, false, null, ARCHIVE_TYPE.TAR, false, outer.forceCryptoKey, outer.cryptoAlgorithm, realTimeFlag);
		}

		public override void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
			if (logMINOR) Logger.Minor(this, "onEncode(" + key.GetURI().ToString(false, false) + ") for " + this);

			lock (outer) {
				// transform the placeholders to redirects (redirects to 'uri/name') and
				// remove from waitfor lists
				List<PutHandler> phv = outer.putHandlersArchiveTransformMap.JGet(this);
				if(phv == null) return; // Already encoded.
				foreach (PutHandler ph in phv) {
					IDictionary<string, object> hm = outer.putHandlersTransformMap.JGet(ph);
					outer.perContainerPutHandlersWaitingForMetadata.JGet(ph.parentPutHandler).JRemove(ph);
					if (ph.targetInArchive == null)
						throw new NullReferenceException();
					Metadata m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, key.GetURI().SetMetaString(new string[] { ph.targetInArchive }), cm);
					hm.JPut(ph.itemName, m);
					outer.putHandlersTransformMap.JRemove(ph);
					try {
						outer.TryStartParentContainer(ph.parentPutHandler, context);
					} catch (InsertException e) {
						outer.Fail(new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null), context);
						return;
					}
				}
				outer.putHandlersArchiveTransformMap.JRemove(this);
			}
		}

		public override void OnSuccess(IClientPutState state, ClientContext context) {
			if (logMINOR) Logger.Minor(this, "Completed '" + this.itemName + "' " + this);
			if (!outer.containerPutHandlers.JRemove(this)) throw new InvalidOperationException("was not in containerPutHandlers");
			
			base.OnSuccess(state, context);
		}

	}

	/**
	 * ContainerPutHandler - wrapper for ContainerInserter
	 *
	 * Containers are an integral part of the site structure, they are
	 * inserted as CHK, the root container is inserted at targetURI.
	 * references to items in it are ARCHIVE_INTERNAL_REDIRECT
	 *
	 */
	public class ContainerPutHandler : PutHandler {
        internal ContainerPutHandler(BaseManifestPutter outer, BaseManifestPutter bmp, PutHandler parent, string name, IDictionary<string, object> data, FreenetURI insertURI, object @object, HashSet<PutHandler> runningMap) : base(outer, bmp, parent, name, null, runningMap) {
			this.origSFI = new ContainerInserter(this, this, data, insertURI, outer.ctx, false, false, null, ARCHIVE_TYPE.TAR, false, outer.forceCryptoKey, outer.cryptoAlgorithm, realTimeFlag);
		}

		public override void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
			if (logMINOR) Logger.Minor(this, "onEncode(" + key.GetURI().ToString(false, false) + ") for " + this);

			if (outer.rootContainerPutHandler == this) {
				outer.finalURI = key.GetURI();
				outer.cb.OnGeneratedURI(outer.finalURI, this);
			} else {
				lock (outer) {
					IDictionary<string, object> hm = outer.putHandlersTransformMap.JGet(this);
					outer.perContainerPutHandlersWaitingForMetadata.JGet(parentPutHandler).JRemove(this);
					Metadata m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, key.GetURI(), cm);
					hm.JPut(this.itemName, m);
					outer.putHandlersTransformMap.JRemove(this);

					try {
						outer.TryStartParentContainer(parentPutHandler, context);
					} catch (InsertException e) {
						outer.Fail(e, context);
						return;
					}
				}
			}
		}

		public override void OnSuccess(IClientPutState state, ClientContext context) {
			if (logMINOR) Logger.Minor(this, "Completed '" + this.itemName + "' " + this);

			if (outer.rootContainerPutHandler == this) {
				if (outer.containerPutHandlers.JContains(this)) throw new InvalidOperationException("was in containerPutHandlers");
				outer.rootContainerPutHandler = null;
			} else {
				if (!outer.containerPutHandlers.JRemove(this)) throw new InvalidOperationException("was not in containerPutHandlers");
			}
			base.OnSuccess(state, context);
		}
	}

	public class ExternPutHandler : PutHandler {
        internal ExternPutHandler(BaseManifestPutter outer, BaseManifestPutter bmp, PutHandler parent, string name, IRandomAccessBucket data, ClientMetadata cm2) : base(outer, bmp, parent, name, cm2, outer.runningPutHandlers) {
			InsertBlock block = new InsertBlock(data, cm, FreenetURI.EMPTY_CHK_URI);
			this.origSFI = new SingleFileInserter(this, this, block, false, outer.ctx, realTimeFlag, false, true, null, null, false, null, false, Persistent(), 0, 0, null, outer.cryptoAlgorithm, outer.forceCryptoKey, -1);
		}

		public override void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
			if (logMINOR) Logger.Minor(this, "onEncode(" + key + ") for " + this);

			//debugDecompose("ExternPutHandler.onEncode Begin");
			if(metadata != null) {
				Logger.Error(this, "Reassigning metadata: "+metadata, new Exception("debug"));
				//throw new IllegalStateException("Metadata set but we got a uri?!");
			}
			// The file was too small to have its own metadata, we get this instead.
			// So we make the key into metadata.
			Metadata m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, key.GetURI(), cm);
			OnMetadata(m, state, context);
			//debugDecompose("ExternPutHandler.onEncode End");
		}

		public override void OnMetadata(Metadata m, IClientPutState state, ClientContext context) {
			//new Error("DEBUGME").printStackTrace();
			//debugDecompose("ExternPutHandler.onMetadata Begin");
			if(logMINOR) Logger.Minor(this, "Assigning metadata: "+m+" for '"+this.itemName+"' "+this+" from "+state+" persistent="+persistent);
			if(metadata != null) {
				Logger.Error(this, "Reassigning metadata", new Exception("debug"));
				return;
			}
			metadata = m;

			if (outer.freeformMode) {
				bool allMetadatas = false;

				lock (outer) {
					outer.putHandlersWaitingForMetadata.JRemove(this);
					allMetadatas = outer.putHandlersWaitingForMetadata.JIsEmpty();
					if(!allMetadatas) {
						if(logMINOR)
							Logger.Minor(this, "Still waiting for metadata: "+outer.putHandlersWaitingForMetadata.Size());
					}
				}
				if(allMetadatas) {
					// Will resolve etc.
					outer.GotAllMetadata(context);
				} else {
					// Resolve now to speed up the insert.
					try {
					    if(m.WrittenLength() > Metadata.MAX_SIZE_IN_MANIFEST)
							throw new MetadataUnresolvedException(new Metadata[] { m }, "Too big");
					} catch (MetadataUnresolvedException e) {
						try {
							outer.Resolve(e, context);
						} catch (IOException e1) {
							outer.Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, e1, null), context);
							return;
						} catch (InsertException e1) {
							outer.Fail(e1, context);
						}
					}
				}
			} else if (outer.containerMode) {
				IDictionary<string, object> hm = outer.putHandlersTransformMap.JGet(this);
				outer.perContainerPutHandlersWaitingForMetadata.JGet(parentPutHandler).JRemove(this);
				hm.JPut(this.itemName, m);
				outer.putHandlersTransformMap.JRemove(this);
				try {
					outer.TryStartParentContainer(parentPutHandler, context);
				} catch (InsertException e) {
					outer.Fail(e, context);
					return;
				}
			} else {
				throw new Exception("Neiter container nor freeform mode. Hu?");
			}
			//debugDecompose("ExternPutHandler.onMetadata End");
		}

		public override void OnSuccess(IClientPutState state, ClientContext context) {
			base.OnSuccess(state, context);
		}
	}

	// meta data inserter / resolver
	// these MPH are usually created on demand, so they are outside (main)constructor
	public class MetaPutHandler : PutHandler {

		// Metadata is not put with a cryptokey. It is derived from other stuff that is already encrypted with random keys.
        // final metadata
		internal MetaPutHandler(BaseManifestPutter outer, BaseManifestPutter smp, PutHandler parent, InsertBlock insertBlock) : base(outer, smp, parent, null, null, null) {
			// Treat as splitfile for purposes of determining number of reinserts.
			this.origSFI = new SingleFileInserter(this, this, insertBlock, true, outer.ctx, realTimeFlag, false, false, null, null, true, null, true, Persistent(), 0, 0, null, outer.cryptoAlgorithm, null, -1);
			if(logMINOR) Logger.Minor(this, "Inserting root metadata: "+origSFI);
		}

		// resolver
		internal MetaPutHandler(BaseManifestPutter outer, BaseManifestPutter smp, PutHandler parent, Metadata toResolve, IBucketFactory bf) : base(outer, smp, parent, null, null, outer.runningPutHandlers) {
			IRandomAccessBucket b = toResolve.ToBucket(bf);
			metadata = toResolve;
			// Treat as splitfile for purposes of determining number of reinserts.
			InsertBlock ib = new InsertBlock(b, null, FreenetURI.EMPTY_CHK_URI);
			this.origSFI = new SingleFileInserter(this, this, ib, true, outer.ctx, realTimeFlag, false, false, toResolve, null, true, null, true, Persistent(), 0, 0, null, outer.cryptoAlgorithm, null, -1);
			if(logMINOR) Logger.Minor(this, "Inserting subsidiary metadata: "+origSFI+" for "+toResolve);
		}

		public override void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
			if (logMINOR) Logger.Minor(this, "onEncode(" + key.GetURI().ToString(false, false) + ") for " + this);

			if (outer.rootMetaPutHandler == this) {
				outer.finalURI = key.GetURI();
				outer.cb.OnGeneratedURI(outer.finalURI, this);
				return;
			}

			metadata.Resolve(key.GetURI());
		}

		public override void OnSuccess(IClientPutState state, ClientContext context) {
			bool wasRoot = false;
			lock (outer) {
				if (outer.rootMetaPutHandler == this) {
					//if (containerPutHandlers.contains(this)) throw new IllegalStateException("was in containerPutHandlers");
					outer.rootMetaPutHandler = null;
					wasRoot = true;
				}
			}
			if (!wasRoot)
				outer.ResolveAndStartBase(context);
			base.OnSuccess(state, context);

		}
	}

	/** Placeholder for Metadata, don't run it! */
	public class JokerPutHandler : PutHandler {
        /** a normal ( freeform) redirect */
		public JokerPutHandler(BaseManifestPutter outer, BaseManifestPutter bmp, 	string name, FreenetURI targetURI2, ClientMetadata cm2) : base(outer, bmp, null, name, null, (Metadata)null, cm2) {
			Metadata m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, targetURI2, cm2);
			metadata = m;
		}

		/** an archive redirect */
		public JokerPutHandler(BaseManifestPutter outer, BaseManifestPutter bmp, PutHandler parent, string name, ClientMetadata cm2) : base(outer, bmp, parent, name, name, (Metadata)null, cm2) {
			// we dont know the final uri, so preconstructing the metadata does not help here			Metadata m = new Metadata(Metadata.SIMPLE_REDIRECT, null, null, FreenetURI.EMPTY_CHK_URI, cm2);
		}

		/** a short symlink */
		public JokerPutHandler(BaseManifestPutter outer, BaseManifestPutter bmp, PutHandler parent, string name, string target) : base(outer, bmp, parent, name, name, (Metadata)null, null) {
			Metadata m = new Metadata(DocumentType.SYMBOLIC_SHORTLINK, null, null, target, null);
			metadata = m;
		}

	}

	// Only implements PutCompletionCallback for the final metadata insert
	public abstract class PutHandler : BaseClientPutter, IPutCompletionCallback {
	internal BaseManifestPutter outer;
        // run me
		internal PutHandler(BaseManifestPutter outer, BaseManifestPutter bmp, PutHandler parent, string name, ClientMetadata cm, HashSet<PutHandler> runningMap) : base(bmp.priorityClass, bmp.cb.GetRequestClient()) { this.outer = outer;
			this.persistent = bmp.Persistent();
			this.cm = cm;
			this.itemName = name;
			metadata = null;
			parentPutHandler = parent;

			if (runningMap != null) {
				lock (runningMap) {
					if (runningMap.JContains(this)) {
						Logger.Error(this, "PutHandler already in 'runningMap': "+runningMap, new Exception("error"));
					} else {
						runningMap.JAdd(this);
					}
				}
			}

			lock (outer.putHandlerWaitingForBlockSets) {
				if (outer.putHandlerWaitingForBlockSets.JContains(this)) {
					Logger.Error(this, "PutHandler already in 'waitingForBlockSets'!", new Exception("error"));
				} else {
					outer.putHandlerWaitingForBlockSets.JAdd(this);
				}
			}

			lock (outer.putHandlersWaitingForFetchable) {
				if (outer.putHandlersWaitingForFetchable.JContains(this)) {
					Logger.Error(this, "PutHandler already in 'waitingForFetchable'!", new Exception("error"));
				} else {
					outer.putHandlersWaitingForFetchable.JAdd(this);
				}
			}
		}

		// place holder, don't run it
		internal PutHandler(BaseManifestPutter outer, BaseManifestPutter bmp, PutHandler parent, string name, string nameInArchive, Metadata md, ClientMetadata cm) : base(bmp.priorityClass, bmp.cb.GetRequestClient()) { this.outer = outer;
			this.persistent = bmp.Persistent();
			this.cm = cm;
			this.itemName = name;
			this.origSFI = null;
			metadata = md;
			parentPutHandler = parent;
			this.targetInArchive = nameInArchive;
		}

		protected internal IClientPutState origSFI;
		internal IClientPutState currentState;
		protected internal ClientMetadata cm;
		protected internal Metadata metadata;
		internal string targetInArchive;
		protected internal readonly string itemName;
		protected internal readonly bool persistent;
		protected internal readonly PutHandler parentPutHandler;

		public virtual void Start(ClientContext context) {
			//new Error("trace start "+this).printStackTrace();
			if (logDEBUG)
				Logger.Debug(this, "Starting a PutHandler for '"+this.itemName+"' "+ this);

			if (origSFI == null) {
				outer.Fail(new InvalidOperationException("origSFI is null on start(), impossible"), context);
			}

			if ((!(this is MetaPutHandler)) && (metadata != null)) {
				outer.Fail(new InvalidOperationException("metdata=" + metadata + " on start(), impossible"), context);
			}

			bool ok;
			if ((this is ContainerPutHandler) || (this is ArchivePutHandler)) {
				if (this != outer.rootContainerPutHandler) {
					lock (outer.containerPutHandlers) {
						ok = outer.containerPutHandlers.JContains(this);
					}
					if (!ok) {
						throw new InvalidOperationException("Starting a PutHandler thats not in 'containerPutHandlers'! "+this);
					}
				}
			} else {
				if (this != outer.rootMetaPutHandler) {
					lock (outer.runningPutHandlers) {
						ok = outer.runningPutHandlers.JContains(this);
					}
					if (!ok) {
						throw new InvalidOperationException("Starting a PutHandler thats not in 'runningPutHandlers'! "+this);
					}
				}
			}

			lock (outer.putHandlerWaitingForBlockSets) {
				ok = outer.putHandlerWaitingForBlockSets.JContains(this);
			}
			if (!ok) {
				Logger.Error(this, "Starting a PutHandler thats not in 'waitingForBlockSets'! "+this, new Exception("error"));
				//throw new IllegalStateException("Starting a PutHandler thats not in 'waitingForBlockSets'! "+this);
			}

			IClientPutState sfi;
			lock (this) {
				sfi = origSFI;
				currentState = sfi;
				origSFI = null;
			}
			sfi.Schedule(context);
		}

		public override void Cancel(ClientContext context) {
			if(logMINOR) Logger.Minor(this, "Cancelling "+this, new Exception("debug"));
			IClientPutState oldState = null;
			lock (this) {
				if(cancelled) return;
				base.Cancel();
				oldState = currentState;
			}
			if(oldState != null) oldState.Cancel(context);
			OnFailure(new InsertException(InsertExceptionMode.CANCELLED), oldState, context);
		}

		public override FreenetURI GetURI() {
			return null;
		}

		public override bool IsFinished() {
			if(logMINOR) Logger.Minor(this, "Finished "+this, new Exception("debug"));
			return outer.finished || cancelled || outer.cancelled;
		}

		public virtual void OnSuccess(IClientPutState state, ClientContext context) {
			if (logDEBUG) {
				//temp hack, ignored if called via super
				Exception t = new Exception("DEBUG onSuccess");
				System.Diagnostics.StackFrame te = t.GetStackTrace()[1];
				if (!("BaseManifestPutter.java".JEquals(te.GetFileName()) && "onSuccess".JEquals(te.GetMethodName()))) {
					Logger.Error(this, "Not called via super", t);
				}
				//temp hack end
			}

			if (logMINOR) Logger.Minor(this, "Completed '" + this.itemName + "' " + this);

			if (outer.putHandlersWaitingForFetchable.JContains(this))
				outer.OnFetchable(this);

			IClientPutState oldState;
			lock (this) {
				oldState = currentState;
				currentState = null;
			}
			lock (outer) {
				outer.runningPutHandlers.JRemove(this);
				if(outer.putHandlersWaitingForMetadata.JRemove(this)) {
					Logger.Error(this, "PutHandler '"+this.itemName+"' was in waitingForMetadata in onSuccess() on "+this+" for "+outer, new Exception("debug"));
				}

				if(outer.putHandlerWaitingForBlockSets.JRemove(this)) {
					Logger.Error(this, "PutHandler was in waitingForBlockSets in onSuccess() on "+this+" for "+outer, new Exception("debug"));
				}
				if(outer.putHandlersWaitingForFetchable.JRemove(this)) {
					Logger.Error(this, "PutHandler was in waitingForFetchable in onSuccess() on "+this+" for "+outer, new Exception("debug"));
				}

				if(!outer.runningPutHandlers.JIsEmpty()) {
					if(logMINOR) {
						Logger.Minor(this, "Running put handlers: "+outer.runningPutHandlers.Size());
						foreach (object o in outer.runningPutHandlers) {
							Logger.Minor(this, "Still running: "+o);
						}
					}
				}
			}
			outer.TryComplete(context);
		}

		public virtual void OnFailure(InsertException e, IClientPutState state, ClientContext context) {
			IClientPutState oldState;
			lock (this) {
				oldState = currentState;
				currentState = null;
			}
			if(logMINOR) Logger.Minor(this, "Failed: "+this+" - "+e, e);
			outer.Fail(e, context);
		}

		public virtual void OnEncode(BaseClientKey key, IClientPutState state, ClientContext context) {
			throw new NotSupportedException();
		}

		public override void OnTransition(IClientPutState oldState, IClientPutState newState, ClientContext context) {
			if(newState == null) throw new NullReferenceException();

			// onTransition is *not* responsible for removing the old state, the caller is.
			lock (this) {
				if (currentState == oldState) {
					currentState = newState;
					if(logMINOR)
						Logger.Minor(this, "onTransition: cur=" + currentState + ", old=" + oldState + ", new=" + newState+" for "+this);
					return;
				}
				Logger.Error(this, "Ignoring onTransition: cur=" + currentState + ", old=" + oldState + ", new=" + newState+" for "+this);
			}
		}

		public virtual void OnMetadata(Metadata m, IClientPutState state, ClientContext context) {
			throw new NotSupportedException();
		}
		
		public virtual void OnMetadata(IBucket meta, IClientPutState state,
				ClientContext context) {
			throw new NotSupportedException();
		}

		/** The number of blocks that will be needed to fetch the data. We put this in the top block metadata. */
		protected internal int minSuccessFetchBlocks;
		
		public virtual void AddBlock() {
			outer.AddBlock();
			lock (this) {
				minSuccessFetchBlocks++;
			}
		}

		public virtual void AddBlocks(int num) {
			outer.AddBlocks(num);
			lock (this) {
				minSuccessFetchBlocks+=num;
			}
		}

		public virtual void CompletedBlock(bool dontNotify, ClientContext context) {
			outer.CompletedBlock(dontNotify, context);
		}

		public virtual void FailedBlock(ClientContext context) {
			outer.FailedBlock(context);
		}

		public virtual void FatallyFailedBlock(ClientContext context) {
			outer.FatallyFailedBlock(context);
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddMustSucceedBlocks(int blocks) {
			outer.AddMustSucceedBlocks(blocks);
			lock (this) {
				minSuccessFetchBlocks += blocks;
			}
		}
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddRedundantBlocksInsert(int blocks) {
			outer.AddRedundantBlocksInsert(blocks);
		}
		
		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override int GetMinSuccessFetchBlocks() {
			return minSuccessFetchBlocks;
		}
		
		protected override void InnerNotifyClients(ClientContext context) {
		    outer.NotifyClients(context);
		}

		public virtual void OnBlockSetFinished(IClientPutState state, ClientContext context) {
			bool allBlockSets = false;
			lock (outer) {
				outer.putHandlerWaitingForBlockSets.JRemove(this);
				if (outer.freeformMode) {
					allBlockSets = outer.hasResolvedBase && outer.putHandlerWaitingForBlockSets.JIsEmpty();
				} else {
					allBlockSets = outer.putHandlerWaitingForBlockSets.JIsEmpty();
				}
			}
			if(allBlockSets)
				outer.BlockSetFinalized(context);
		}

		public virtual void OnFetchable(IClientPutState state) {
			if(logMINOR) Logger.Minor(this, "onFetchable " + this, new Exception("debug"));
			outer.OnFetchable(this);
		}

		public override void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
			// Ignore
		}

		public string ToString() {
			if (logDEBUG) return base.ToString() + " {"+this.itemName+'}';
			return base.ToString();
		}

		protected override void InnerToNetwork(ClientContext context) {
			// Ignore
		}
		
        protected override void InnerOnResume(ClientContext context) {
            base.InnerOnResume(context);
            try {
                if(currentState != null)
                    currentState.OnResume(context);
                if(origSFI != null)
                    origSFI.OnResume(context);
            } catch (InsertException e) {
                Logger.Error(this, "Failed to start insert on resume: "+e, e);
                throw new ResumeFailedException("Insert error: "+e);
            }
        }
        
        public override void OnShutdown(ClientContext context) {
            IClientPutState s;
            lock (this) {
                s = currentState;
            }
            if(s != null) s.OnShutdown(context);
        }
        
        protected override IClientBaseCallback GetCallback() {
            return outer.cb;
        }
        
        /** What is our priority class? */
        public virtual short GetPriorityClass() {
            return outer.GetPriorityClass();
        }
        
        public override IClientRequestSchedulerGroup GetSchedulerGroup() {
            return outer;
        }

	}

	private static readonly string[] defaultDefaultNames =
		new string[] { "index.html", "index.htm", "default.html", "default.htm" };
	// All the default names are in the root.
	// Code will need to be changed if we have index/index.html or similar.
	
	/** if true top level metadata is a container */
	private bool containerMode = false;
	/** if true top level metadata is a single chunk */
	private bool freeformMode = false;

	/* common stuff, fields used in freeform and container mode */
	/** put is finalized if empty */
	private HashSet<PutHandler> putHandlerWaitingForBlockSets;
	/** if empty put is fetchable */
	private HashSet<PutHandler> putHandlersWaitingForFetchable;
	private HashSet<PutHandler> runningPutHandlers;

	// container stuff, all fields can be null'ed in freeform mode
	private ContainerBuilder rootContainerBuilder;
	private ContainerPutHandler rootContainerPutHandler;
	private HashSet<PutHandler> containerPutHandlers;
	private IDictionary<PutHandler, HashSet<PutHandler>> perContainerPutHandlersWaitingForMetadata;
	/**
	 * PutHandler: the *PutHandler
	 * HashMap<String, Object>: the 'metadata dir' that contains the item inserted by PutHandler
	 * the *PutHandler fills in its result here (Metadata)
	 */
	private IDictionary<PutHandler, IDictionary<string, object>> putHandlersTransformMap;
	private IDictionary<ArchivePutHandler, List<PutHandler>> putHandlersArchiveTransformMap;

	// freeform stuff, all fields can be null'ed in container mode
	private FreeFormBuilder rootBuilder;
	private MetaPutHandler rootMetaPutHandler;
	private IDictionary<string, object> rootDir;
	private HashSet<PutHandler> putHandlersWaitingForMetadata;

	private FreenetURI finalURI;
	private readonly FreenetURI targetURI;
	private bool finished;
	private readonly InsertContext ctx;
	internal IClientPutCallback cb;

	private int numberOfFiles;
	private long totalSize;
	private Metadata baseMetadata;
	private bool hasResolvedBase; // if this is true, the final block is ready for insert
	private bool fetchable;
	internal byte[] forceCryptoKey;
	internal byte cryptoAlgorithm;

	public BaseManifestPutter(IClientPutCallback cb,
			IDictionary<string, object> manifestElements, short prioClass, FreenetURI target, string defaultName,
			InsertContext ctx, bool randomiseCryptoKeys, byte [] forceCryptoKey, ClientContext context) : base(prioClass, cb.GetRequestClient()) {
		this.targetURI = target;
		this.cb = cb;
		this.ctx = ctx;
		if(randomiseCryptoKeys && forceCryptoKey == null) {
			forceCryptoKey = new byte[32];
			context.random.NextBytes(forceCryptoKey);
		}
		this.forceCryptoKey = forceCryptoKey;
		
		CompatibilityMode mode = ctx.GetCompatibilityMode();
		if(!(mode == CompatibilityMode.COMPAT_CURRENT || mode.Ordinal() >= CompatibilityMode.COMPAT_1416.Ordinal()))
			this.cryptoAlgorithm = Key.ALGO_AES_PCFB_256_SHA256;
		else
			this.cryptoAlgorithm = Key.ALGO_AES_CTR_256_SHA256;
		runningPutHandlers = new HashSet<PutHandler>();
		putHandlersWaitingForMetadata = new HashSet<PutHandler>();
		putHandlersWaitingForFetchable = new HashSet<PutHandler>();
		putHandlerWaitingForBlockSets = new HashSet<PutHandler>();
		containerPutHandlers = new HashSet<PutHandler>();
		perContainerPutHandlersWaitingForMetadata = new JavaHashMap<PutHandler, HashSet<PutHandler>>();
		putHandlersTransformMap = new JavaHashMap<PutHandler, IDictionary<string, object>>();
		putHandlersArchiveTransformMap = new JavaHashMap<ArchivePutHandler, List<PutHandler>>();
		if(defaultName == null)
			defaultName = FindDefaultName(manifestElements);
		MakePutHandlers(manifestElements, defaultName);
		// builders are not longer needed after constructor
		rootBuilder = null;
		rootContainerBuilder = null;
	}
	
	private string FindDefaultName(IDictionary<string, object> manifestElements) {
		// Find the default name if it has not been set explicitly.
		foreach (string name in defaultDefaultNames) {
			object o = manifestElements.JGet(name);
			if(o == null) continue;
			if(o is IDictionary<string, object>) continue;
			return name;
		}
		foreach (string name__ in defaultDefaultNames) { string name = name__;
			bool found = false;
			foreach (KeyValuePair<string, object> entry in manifestElements) {
				object o = entry.GetValue();
				if(o == null) continue;
				if(o is IDictionary<string, object>) continue;
				if(entry.GetKey().JEqualsIgnoreCase(name)) {
					found = true;
					name = entry.GetKey();
					break;
				}
			}
			if(!found) continue;
			return name;
		}
		return "";
	}

	public override void Start(ClientContext context) {
		if (logMINOR)
			Logger.Minor(this, "Starting " + this+" persistence="+Persistent()+ " containermode="+containerMode);
		PutHandler[] running;
		PutHandler[] containers;

		lock (this) {
			running = runningPutHandlers.ToArray();
			if (containerMode) {
				containers = GetContainersToStart(running.Length > 0);
			} else {
				containers = null;
			}
		}

		try {
			for (int i = 0; i < running.Length; i++) {
				running[i].Start(context);
				if (logMINOR)
					Logger.Minor(this, "Started " + i + " of " + running.Length);
				if (IsFinished()) {
					if (logMINOR)
						Logger.Minor(this, "Already finished, killing start() on " + this);
					return;
				}
			}
			if (logMINOR)
				Logger.Minor(this, "Started " + running.Length + " PutHandler's for " + this);

			if (containerMode) {
				for (int i = 0; i < containers.Length; i++) {
					containers[i].Start(context);
					if (logMINOR)
						Logger.Minor(this, "Started " + i + " of " + containers.Length);
					if (IsFinished()) {
						if (logMINOR)
							Logger.Minor(this, "Already finished, killing start() on " + this);
						return;
					}
				}
				if (logMINOR)
					Logger.Minor(this, "Started " + containers.Length + " PutHandler's (containers) for " + this);

			}
			if (!containerMode && running.Length == 0) {
				GotAllMetadata(context);
			}
		} catch (InsertException e) {
			lock (this) {
				finished = true;
			}
			CancelAndFinish(context);
			throw e;
		}
		//debugDecompose("Start - End");
	}

	private PutHandler[] GetContainersToStart(bool excludeRoot) {
		PutHandler[] maybeStartPH = containerPutHandlers.ToArray();
		List<PutHandler> phToStart = new List<PutHandler>();

		foreach (PutHandler ph in maybeStartPH) {
			if (perContainerPutHandlersWaitingForMetadata.JGet(ph).JIsEmpty()) {
				phToStart.JAdd(ph);
			}
		}
		if ((!excludeRoot) && (maybeStartPH.Length == 0)) {
			phToStart.JAdd(rootContainerPutHandler);
		}
		return phToStart.ToArray();
	}

	/**
	 * Implement the pack logic.
	 *
	 * @param manifestElements A map from String to either ManifestElement or another String. This is the
	 * site structure, which will be split into containers and/or external inserts by the method.
	 * @throws TooManyFilesInsertException 
	 */
	protected internal abstract void MakePutHandlers(IDictionary<string, object> manifestElements, string defaultName) ;

	public override FreenetURI GetURI() {
		return finalURI;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override bool IsFinished() {
		return finished || cancelled;
	}
	
	public override byte[] GetSplitfileCryptoKey() {
		return forceCryptoKey;
	}

	/**
	 * Called when we have metadata for all the PutHandler's.
	 * This does *not* necessarily mean we can immediately insert the final metadata, since
	 * if these metadata's are too big, they will need to be inserted separately. See
	 * resolveAndStartBase().
	 * @param container
	 * @param context
	 */
	private void GotAllMetadata(ClientContext context) {
		if (containerMode) throw new InvalidOperationException();
		if(logMINOR) Logger.Minor(this, "Got all metadata");
		baseMetadata = MakeMetadata(rootDir);
		context.jobRunner.SetCheckpointASAP();
		ResolveAndStartBase(context);
	}

	private Metadata MakeMetadata(IDictionary<string, object> dir) {
		SimpleManifestComposer smc = new SimpleManifestComposer();
		foreach (KeyValuePair<string, object> entry in dir) {
			string name = entry.GetKey();
			object item = entry.GetValue();
			if (item == null) throw new NullReferenceException();
			Metadata m;
			if (item is IDictionary<string, object>) {
				m = MakeMetadata((IDictionary<string, object>) item);
				if (m == null) throw new NullReferenceException("HERE!!");
			} else {
				m = ((PutHandler)item).metadata;
				if (m == null) throw new NullReferenceException("HERE!!" +item);
			}
			smc.AddItem(name, m);
		}
		return smc.GetMetadata();
	}

	/**
	 * Attempt to insert the base metadata and the container. If the base metadata cannot be resolved,
	 * try to resolve it: start inserts for each part that cannot be resolved, and wait for them to generate
	 * URIs that can be incorporated into the metadata. This method will then be called again, and will
	 * complete, or do more resolutions as necessary.
	 * @param container
	 * @param context
	 */
	private void ResolveAndStartBase(ClientContext context) {
		//new Error("DEBUG_ME_resolveAndStartBase").printStackTrace();
	    IRandomAccessBucket bucket = null;
		lock (this) {
			if(hasResolvedBase) return;
		}
		while(true) {
			try {
			    bucket = baseMetadata.ToBucket(context.GetBucketFactory(Persistent()));
				if(logMINOR)
					Logger.Minor(this, "Metadata bucket is "+bucket.Size()+" bytes long");
				break;
			} catch (IOException e) {
				Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null), context);
				return;
			} catch (MetadataUnresolvedException e) {
				try {
					// Start the insert for the sub-Metadata.
					// Eventually it will generate a URI and call onEncode(), which will call back here.
					if(logMINOR) Logger.Minor(this, "Main metadata needs resolving: "+e);
					Resolve(e, context);
					return;
				} catch (IOException e1) {
					Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null), context);
					return;
				} catch (InsertException e2) {
					Fail(e2, context);
					return;
				}
			}
		}
		if(bucket == null) return;
		lock (this) {
			if(hasResolvedBase) return;
			hasResolvedBase = true;
		}
		InsertBlock block;
		block = new InsertBlock(bucket, null, targetURI);
		try {
			rootMetaPutHandler = new MetaPutHandler(this, this, null, block);

			if(logMINOR) Logger.Minor(this, "Inserting main metadata: "+rootMetaPutHandler+" for "+baseMetadata);
			rootMetaPutHandler.Start(context);
		} catch (InsertException e) {
			Fail(e, context);
			return;
		}
	}

	/**
	 * Start inserts for unresolved (too big) Metadata's. Eventually these will call back with an onEncode(),
	 * meaning they have the CHK, and we can progress to resolveAndStartBase().
	 * @param e
	 * @param container
	 * @param context
	 * @return
	 * @throws InsertException
	 * @throws IOException
	 */
	private void Resolve(MetadataUnresolvedException e, ClientContext context) {
		new Exception("RefactorME-resolve").PrintStackTrace();
		Metadata[] metas = e.mustResolve;
		foreach (Metadata m in metas) {
			if(logMINOR) Logger.Minor(this, "Resolving "+m);
			if(m.IsResolved()) {
				Logger.Error(this, "Already resolved: "+m+" in resolve() - race condition???");
				continue;
			}
			try {
				MetaPutHandler ph = new MetaPutHandler(this, this, null, m, context.GetBucketFactory(Persistent()));
				ph.Start(context);
			} catch (MetadataUnresolvedException e1) {
				Resolve(e1, context);
			}
		}
	}

	private void TryComplete(ClientContext context) {
		//debugDecompose("try complete");
		if(logDEBUG) Logger.Debug(this, "try complete", new Exception("trace tryComplete()"));
		lock (this) {
			if(finished || cancelled) {
				if(logMINOR) Logger.Minor(this, "Already "+(finished?"finished":"cancelled"));
				return;
			}
			if (!runningPutHandlers.JIsEmpty()) {
				if (logDEBUG) Logger.Debug(this, "Not finished, runningPutHandlers not empty.");
				return;
			}
			if (!containerPutHandlers.JIsEmpty()) {
				if (logDEBUG) Logger.Debug(this, "Not finished, containerPutHandlers not empty.");
				return;
			}
			if (containerMode) {
				if (rootContainerPutHandler != null) {
					if (logDEBUG) Logger.Debug(this, "Not finished, rootContainerPutHandler not empty.");
					return;
				}
			} else {
				if (rootMetaPutHandler != null) {
					if (logDEBUG) Logger.Debug(this, "Not finished, rootMetaPutHandler not empty.");
					return;
				}
			}
			finished = true;
		}
		Complete(context);
	}

	private void Complete(ClientContext context) {
		// FIXME we could remove the put handlers after inserting all files but not having finished the insert of the manifest
		// However it would complicate matters for no real gain in most cases...
		// Also doing it this way means we don't need to worry about
		cb.OnSuccess(this);
	}

	private void Fail(Exception e, ClientContext context) {
		InsertException ie = new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null);
		Fail(ie, context);
	}

	private void Fail(InsertException e, ClientContext context) {
		// Cancel all, then call the callback
		lock (this) {
			if(finished) return;
			finished = true;
		}
		CancelAndFinish(context);

		cb.OnFailure(e, this);
	}

	/**
	 * Cancel all running inserters.
	 */
	private void CancelAndFinish(ClientContext context) {
		PutHandler[] running;
		lock (this) {
			running = runningPutHandlers.ToArray();
		}

		if(logMINOR) Logger.Minor(this, "PutHandler's to cancel: "+running.Length);
		foreach (PutHandler putter in running) {
			putter.Cancel(context);
		}
		// TODO
//		ClientPutState[] runningMeta;
//		if(persistent())
//			container.activate(metadataPuttersByMetadata, 2);
//		synchronized(this) {
//			runningMeta = metadataPuttersByMetadata.values().toArray(new ClientPutState[metadataPuttersByMetadata.size()]);
//		}
//
//		if(logMINOR) Logger.minor(this, "Metadata putters to cancel: "+runningMeta.length);
//		for(ClientPutState putter : runningMeta) {
//			boolean active = true;
//			if(persistent) {
//				active = container.ext().isActive(putter);
//				if(!active) container.activate(putter, 1);
//			}
//			putter.cancel(container, context);
//			if(!active) container.deactivate(putter, 1);
//			if(persistent) container.activate(this, 1);
//		}
	}

	public override void Cancel(ClientContext context) {
		lock (this) {
			if(finished) return;
			if(base.Cancel()) return;
		}
		Fail(new InsertException(InsertExceptionMode.CANCELLED), context);
	}

	/** The number of blocks that will be needed to fetch the data. We put this in the top block metadata. */
	protected internal int minSuccessFetchBlocks;
	
	public virtual void AddBlock() {
		lock (this) {
			minSuccessFetchBlocks++;
		}
		base.AddBlock();
	}
	
	public virtual void AddBlocks(int num) {
		lock (this) {
			minSuccessFetchBlocks+=num;
		}
		base.AddBlocks(num);
	}
	
	/** Add one or more blocks to the number of requires blocks, and don't notify the clients. */
	public virtual void AddMustSucceedBlocks(int blocks) {
		lock (this) {
			minSuccessFetchBlocks += blocks;
		}
		base.AddMustSucceedBlocks(blocks);
	}

	/** Add one or more blocks to the number of requires blocks, and don't notify the clients. 
	 * These blocks are added to the minSuccessFetchBlocks for the insert, but not to the counter for what
	 * the requestor must fetch. */
	public virtual void AddRedundantBlocksInsert(int blocks) {
		base.AddMustSucceedBlocks(blocks);
	}

	protected override void InnerNotifyClients(ClientContext context) {
	    SplitfileProgressEvent e;
	    lock (this) {
	        e = new SplitfileProgressEvent(
	            this.totalBlocks,
	            this.successfulBlocks,
	            this.latestSuccess,
	            this.failedBlocks,
	            this.fatallyFailedBlocks,
	            this.latestFailure,
	            this.minSuccessBlocks,
	            this.minSuccessFetchBlocks,
	            this.blockSetFinalized);
	    }
		ctx.eventProducer.ProduceEvent(e, context);
	}

	public override int GetMinSuccessFetchBlocks() {
		return minSuccessFetchBlocks;
	}
	
	public virtual void BlockSetFinalized(ClientContext context) {
		base.BlockSetFinalized(context);
	}

	public override int CountFiles() {
		return numberOfFiles;
	}

	public override long TotalSize() {
		return totalSize;
	}

	protected internal virtual void OnFetchable(PutHandler handler) {
		//new Error("Trace_ME onFetchable").printStackTrace();
		if(CheckFetchable(handler)) {
			cb.OnFetchable(this);
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private bool CheckFetchable(PutHandler handler) {
		//new Error("RefactorME").printStackTrace();
		if (!putHandlersWaitingForFetchable.JRemove(handler)) {
			throw new InvalidOperationException("was not in putHandlersWaitingForFetchable! : "+handler);
		}
		if(fetchable) return false;
		if(!putHandlersWaitingForFetchable.JIsEmpty()) return false;
		fetchable = true;
		return true;
	}

	public override void OnTransition(IClientGetState oldState, IClientGetState newState, ClientContext context) {
		// Ignore
	}

	public override void OnTransition(IClientPutState from, IClientPutState to, ClientContext context) {
	    // Everything should be on the PutHandler's, right?
	    Logger.Error(this, "Ignoring transition from "+from+" to "+to+" on "+this);
		// Ignore
	}

	protected override void InnerToNetwork(ClientContext context) {
		// Ignore
	}

	private void TryStartParentContainer(PutHandler containerHandle2, ClientContext context) {
		//new Error("RefactorME").printStackTrace();
		if (containerHandle2 == null) throw new NullReferenceException();
		//if (perContainerPutHandlersWaitingForMetadata.get(containerHandle2).isEmpty() && perContainerPutHandlersWaitingForFetchable.get(containerHandle2).isEmpty()) {
		if (perContainerPutHandlersWaitingForMetadata.JGet(containerHandle2).JIsEmpty()) {
			perContainerPutHandlersWaitingForMetadata.JRemove(containerHandle2);
			containerHandle2.Start(context);
		} else {
			//System.out.println(" waiting m:"+perContainerPutHandlersWaitingForMetadata.get(containerHandle2).size()+" F:"+perContainerPutHandlersWaitingForFetchable.get(containerHandle2).size() + " for "+containerHandle2);
			if(logMINOR)
				Logger.Minor(this, "(spc) waiting m:"+perContainerPutHandlersWaitingForMetadata.JGet(containerHandle2).Size() + " for "+containerHandle2);
		}
	}

	// compose helper stuff

	protected internal virtual ClientMetadata GuessMime(string name, Freenet.Support.Api.ManifestElement me) {
		return GuessMime(name, me.mimeOverride);
	}

	protected internal virtual ClientMetadata GuessMime(string name, string mimetype) {
		string mimeType = mimetype;
		if((mimeType == null) && (name != null))
			mimeType = DefaultMIMETypes.GuessMIMEType(name, true);
		ClientMetadata cm;
		if(mimeType == null || mimeType.JEquals(DefaultMIMETypes.DEFAULT_MIME_TYPE))
			cm = null;
		else
			cm = new ClientMetadata(mimeType);
		return cm;
	}

	public virtual ContainerBuilder MakeArchive() {
		return new ContainerBuilder(this, false, null, null, true);
	}

	protected internal virtual ContainerBuilder GetRootContainer() {
		if (freeformMode) throw new InvalidOperationException("Already in freeform mode!");
		if (!containerMode) {
			containerMode = true;
			rootContainerBuilder = new ContainerBuilder(this, true);
		}
		return rootContainerBuilder;
	}

	protected internal virtual FreeFormBuilder GetRootBuilder() {
		if (containerMode) throw new InvalidOperationException("Already in container mode!");
		if (!freeformMode) {
			freeformMode = true;
			rootBuilder = new FreeFormBuilder(this);
		}
		return rootBuilder;
	}

	public abstract class ManifestBuilder {
	internal BaseManifestPutter outer;
        internal readonly Stack<IDictionary<string, object>> dirStack;
		/** Map from name to either a Metadata (to be included as-is), a ManifestElement (either a redirect
		 * or a file), or another HashMap. Eventually processed by e.g. ContainerInserter.makeManifest()
		 * (for a ContainerBuilder). */
		protected internal IDictionary<string, object> currentDir;

		internal virtual ClientMetadata MakeClientMetadata(string mime) {
			if (mime == null)
				return null;
			ClientMetadata cm = new ClientMetadata(mime.JTrim());
			if (cm.IsTrivial())
				return null;
			return cm;
		}

		internal ManifestBuilder(BaseManifestPutter outer) { this.outer = outer;
			dirStack = new Stack<IDictionary<string, object>>();
		}

		public virtual void PushCurrentDir() {
			dirStack.Push(currentDir);
		}

		public virtual void PopCurrentDir() {
			currentDir = dirStack.Pop();
		}

		/**
		 * make 'name' the current subdir (cd into it).<br>
		 * if it not exists, it is created.
		 *
		 * @param name name of the subdir
		 */
		public virtual void MakeSubDirCD(string name) {
			object dir = currentDir.JGet(name);
			if (dir != null) {
				currentDir = Metadata.ForceMap(dir);
			} else {
				currentDir = MakeSubDir(currentDir, name);
			}
		}

		internal virtual IDictionary<string, object> MakeSubDir(IDictionary<string, object> parentDir, string name) {
			if (parentDir.ContainsKey(name)) {
				throw new InvalidOperationException("Item '"+name+"' already exist!");
			}
			IDictionary<string, object> newDir = new JavaHashMap<string, object>();
			parentDir.JPut(name , newDir);
			return newDir;
		}

		/**
		 * add a ManifestElement, either a redirect (target uri given) or an external
		 * @param name
		 * @param element
		 * @param isDefaultDoc
		 */
		public virtual void AddElement(string name, Freenet.Support.Api.ManifestElement element, bool isDefaultDoc) {
			ClientMetadata cm = MakeClientMetadata(element.mimeOverride);

			if (element.GetData() != null) {
				AddExternal(name, element.GetData(), cm, isDefaultDoc);
				return;
			}
			if (element.targetURI != null) {
				AddRedirect(name, element.targetURI, cm, isDefaultDoc);
				return;
			}
			throw new InvalidOperationException("ME is neither a redirect nor dircet data. "+element);
		}

		/** Add a file as an external. It will be inserted separately and we will add a redirect to the
		 * metadata.
		 * @param name The name of the file (short name within the original folder, it's not in a container).
		 * @param data The data to be inserted.
		 * @param mimeOverride Optional MIME type override.
		 * @param isDefaultDoc If true, make this the default document.
		 */
		public virtual void AddExternal(string name, IRandomAccessBucket data, string mimeOverride, bool isDefaultDoc) {
			// Assert(data != null);
			ClientMetadata cm = MakeClientMetadata(mimeOverride);
			AddExternal(name, data, cm, isDefaultDoc);
		}

		public virtual void AddRedirect(string name, FreenetURI targetUri, string mimeOverride, bool isDefaultDoc) {
			ClientMetadata cm = MakeClientMetadata(mimeOverride);
			AddRedirect(name, targetUri, cm, isDefaultDoc);
		}

		public abstract void AddExternal(string name, IRandomAccessBucket data, ClientMetadata cm, bool isDefaultDoc);
		public abstract void AddRedirect(string name, FreenetURI targetUri, ClientMetadata cm, bool isDefaultDoc);
	}

	public class FreeFormBuilder : ManifestBuilder {
        protected internal FreeFormBuilder(BaseManifestPutter outer) : base(outer) {
			outer.rootDir = new JavaHashMap<string, object>();
			currentDir = outer.rootDir;
		}

		public override void AddExternal(string name, IRandomAccessBucket data, ClientMetadata cm, bool isDefaultDoc) {
			PutHandler ph;
			ph = new ExternPutHandler(outer, outer, null, name, data, cm);
//			putHandlersWaitingForMetadata.add(ph);
//			putHandlersWaitingForFetchable.add(ph);
			if(logMINOR) Logger.Minor(this, "Inserting separately as PutHandler: "+name+" : "+ph+" persistent="+ph.Persistent());
			outer.numberOfFiles++;
			outer.totalSize += data.Size();
			currentDir.JPut(name, ph);
			if (isDefaultDoc) {
				ph = new JokerPutHandler(outer, outer, null, name, name);
				currentDir.JPut("", ph);
			}
		}

		public override void AddRedirect(string name, FreenetURI targetURI2, ClientMetadata cm, bool isDefaultDoc) {
			PutHandler ph;
			ph = new JokerPutHandler(outer, outer, name, targetURI2, cm);
			currentDir.JPut(name, ph);
			if (isDefaultDoc)
				currentDir.JPut("", ph);
		}
	}
	
	public class ContainerBuilder : ManifestBuilder {
        /** Tree containing the status of the insert. Can have ManifestElement's (original files to
         * insert or bundle inside a container), HashMap's (more subdirs), Metadata (to be put into 
         * a container as metadata for e.g. an external file), a ContainerPutHandler or an 
         * ArchivePutHandler (for containers that are part of the structure, and external containers 
         * for overflow, respectively). */
        internal readonly IDictionary<string, object> _rootDir;
		internal readonly PutHandler selfHandle;

		internal ContainerBuilder(BaseManifestPutter outer, bool isRoot) : this(outer, isRoot, null, null, false) {
		}

		internal ContainerBuilder(BaseManifestPutter outer, PutHandler parent, string name) : this(outer, false, parent, name, false) {
		}

		internal ContainerBuilder(BaseManifestPutter outer, bool isRoot, PutHandler parent, string name, bool isArchive) : base(outer) {
			if (!outer.containerMode) {
				throw new InvalidOperationException("You can not add containers in free form mode!");
			}
			_rootDir = new JavaHashMap<string, object>();
			if (isArchive)
				selfHandle = new ArchivePutHandler(outer, outer,
						parent, name, _rootDir,
						(isRoot ? outer.targetURI
								: FreenetURI.EMPTY_CHK_URI));
			else
				selfHandle = new ContainerPutHandler(outer, outer,
						parent, name, _rootDir,
						(isRoot ? outer.targetURI
								: FreenetURI.EMPTY_CHK_URI), null, (isRoot ? null : outer.containerPutHandlers));
			currentDir = _rootDir;
			if (isRoot) {
				outer.rootContainerPutHandler = (ContainerPutHandler)selfHandle;
			} else {
				outer.containerPutHandlers.JAdd(selfHandle);
			}
			outer.perContainerPutHandlersWaitingForMetadata.JPut(selfHandle, new HashSet<PutHandler>());
			//perContainerPutHandlersWaitingForFetchable.put(selfHandle, new HashSet<PutHandler>());
			if (isArchive) outer.putHandlersArchiveTransformMap.JPut((ArchivePutHandler)selfHandle, new List<PutHandler>());
		}

		public virtual ContainerBuilder MakeSubContainer(string name) {
			ContainerBuilder subCon = new ContainerBuilder(outer, selfHandle, name);
			currentDir.JPut(name, subCon.selfHandle);
			outer.putHandlersTransformMap.JPut(subCon.selfHandle, currentDir);
			outer.perContainerPutHandlersWaitingForMetadata.JGet(selfHandle).JAdd(subCon.selfHandle);
			return subCon;
		}

		/**
		 * Add a ManifestElement, which can be a file in an archive, or a redirect.
		 * @param name The original name of the file (e.g. index.html).
		 * @param nameInArchive The fully qualified name of the file in the archive (e.g. testing/index.html).
		 * @param element The ManifestElement specifying the data, redirect, etc. Note that redirects are
		 * still included in containers, both for structural reasons and because the metadata can be large
		 * enough that we need to split it.
		 * @param isDefaultDoc If true, add a link from "" to this element, making it the default document
		 * in this container.
		 */
		public virtual void AddItem(string name, string nameInArchive, Freenet.Support.Api.ManifestElement element, bool isDefaultDoc) {
			Freenet.Support.Api.ManifestElement me = new Freenet.Support.Api.ManifestElement(element, name, nameInArchive);
			AddItem(name, me, isDefaultDoc);
		}

		public virtual void AddItem(string name, Freenet.Support.Api.ManifestElement element, bool isDefaultDoc) {
			currentDir.JPut(name, element);
			if (isDefaultDoc) {
				Metadata m = new Metadata(DocumentType.SYMBOLIC_SHORTLINK, null, null, name, null);
				currentDir.JPut("", m);
			}
			outer.numberOfFiles++;
			if(element.GetData() != null)
			    outer.totalSize += element.GetSize();
		}

		public override void AddRedirect(string name, FreenetURI targetUri, ClientMetadata cm, bool isDefaultDoc) {
			Metadata m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, targetUri, cm);
			currentDir.JPut(name, m);
			if (isDefaultDoc) {
				currentDir.JPut("", m);
			}
		}

		public override void AddExternal(string name, IRandomAccessBucket data, ClientMetadata cm, bool isDefaultDoc) {
			PutHandler ph = new ExternPutHandler(outer, outer, selfHandle, name, data, cm);
			outer.perContainerPutHandlersWaitingForMetadata.JGet(selfHandle).JAdd(ph);
			outer.putHandlersTransformMap.JPut(ph, currentDir);
			if (isDefaultDoc) {
				Metadata m = new Metadata(DocumentType.SYMBOLIC_SHORTLINK, null, null, name, null);
				currentDir.JPut("", m);
			}
			outer.numberOfFiles++;
			outer.totalSize += data.Size();
		}

		/** FIXME what is going on here? Why do we need to add a JokerPutHandler, when a lot of code just
		 * calls addItem()? */
		public virtual void AddArchiveItem(ContainerBuilder archive, string name, Freenet.Support.Api.ManifestElement element, bool isDefaultDoc) {
			// Assert(element.GetData() != null);
			archive.AddItem(name, new Freenet.Support.Api.ManifestElement(element, name, name), false);
			PutHandler ph = new JokerPutHandler(outer, outer, selfHandle, name, outer.GuessMime(name, element.mimeOverride));
			outer.putHandlersTransformMap.JPut(ph, currentDir);
			outer.perContainerPutHandlersWaitingForMetadata.JGet(selfHandle).JAdd(ph);
			outer.putHandlersArchiveTransformMap.JGet((ArchivePutHandler)archive.selfHandle).JAdd(ph);
			if (isDefaultDoc) {
				Metadata m = new Metadata(DocumentType.SYMBOLIC_SHORTLINK, null, null, name, null);
				currentDir.JPut("", m);
			}
			outer.numberOfFiles++;
			if(element.GetData() != null)
			    outer.totalSize += element.GetSize();
		}
	}
	
    protected override IClientBaseCallback GetCallback() {
        return cb;
    }
    
    public static IDictionary<string, object> BucketsByNameToManifestEntries(IDictionary<string,object> bucketsByName) {
        IDictionary<string,object> manifestEntries = new JavaHashMap<string,object>();
        foreach (KeyValuePair<string,object> entry in bucketsByName) {
            string name = entry.GetKey();
            object o = entry.GetValue();
            if(o is Freenet.Support.Api.ManifestElement) {
                manifestEntries.JPut(name, o);
            } else if(o is IBucket) {
                IRandomAccessBucket data = (IRandomAccessBucket) o;
                manifestEntries.JPut(name, new Freenet.Support.Api.ManifestElement(name, data, null, data.Size()));
            } else if(o is IDictionary<string, object>) {
                manifestEntries.JPut(name, BucketsByNameToManifestEntries(Metadata.ForceMap(o)));
            } else
                throw new ArgumentException(JavaString.ValueOf(o));
        }
        return manifestEntries;
    }
	
    public static Freenet.Support.Api.ManifestElement[] Flatten(IDictionary<string,object> manifestElements) {
        IList<Freenet.Support.Api.ManifestElement> v = new List<Freenet.Support.Api.ManifestElement>();
        Flatten(manifestElements, v, "");
        return v.ToArray();
    }
    
    public static void Flatten(IDictionary<string,object> manifestElements, IList<Freenet.Support.Api.ManifestElement> v, string prefix) {
        foreach (KeyValuePair<string,object> entry in manifestElements) {
            string name = entry.GetKey();
            string fullName = prefix.JIsEmpty() ? name : prefix+ '/' +name;
            object o = entry.GetValue();
            if(o is IDictionary<string, object>) {
                Flatten(Metadata.ForceMap(o), v, fullName);
            } else if(o is Freenet.Support.Api.ManifestElement) {
                Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement) o;
                v.JAdd(new Freenet.Support.Api.ManifestElement(me, fullName));
            } else
                throw new InvalidOperationException(JavaString.ValueOf(o));
        }
    }
    
    public override void OnShutdown(ClientContext context) {
        foreach (PutHandler h in runningPutHandlers)
            h.OnShutdown(context);
        if(rootContainerPutHandler != null)
            rootContainerPutHandler.OnShutdown(context);
        if(containerPutHandlers != null) {
            foreach (PutHandler h in containerPutHandlers)
                h.OnShutdown(context);
        }
        if(rootMetaPutHandler != null)
            rootMetaPutHandler.OnShutdown(context);
    }
    
    protected override void InnerOnResume(ClientContext context) {
        base.InnerOnResume(context);
        foreach (PutHandler h in runningPutHandlers)
            h.OnResume(context);
        if(rootContainerPutHandler != null)
            rootContainerPutHandler.OnResume(context);
        if(containerPutHandlers != null) {
            foreach (PutHandler h in containerPutHandlers)
                h.OnResume(context);
        }
        if(rootMetaPutHandler != null)
            rootMetaPutHandler.OnResume(context);
    }
}
