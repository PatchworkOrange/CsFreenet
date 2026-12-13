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
using DocumentType = Freenet.Client.Metadata.DocumentType;
using SimpleManifestComposer = Freenet.Client.Metadata.SimpleManifestComposer;
using PutHandler = Freenet.Client.Async.BaseManifestPutter.PutHandler;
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
 * Insert a bunch of files as single Archive with .metadata
 * pack the container/archive, then hand it off to SimpleFileInserter
 *
 * TODO persistence
 * TODO add a MAX_SIZE for the final container(file)
 * 
 * @author saces
 * 
 */
public class ContainerInserter : IClientPutState{
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ContainerInserter));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(ContainerInserter));


	public class ContainerElement {
		internal readonly IBucket data;
		internal readonly string targetInArchive;
		
		internal ContainerElement(IBucket data2, string targetInArchive2) {
			data = data2;
			targetInArchive = targetInArchive2;
		}
	}

	private List<ContainerElement> containerItems;

	private readonly BaseClientPutter parent;
	private readonly IPutCompletionCallback cb;
	private bool cancelled;
	private bool finished;
	private readonly bool persistent;
	/** See ContainerBuilder._rootDir. */
	private readonly IDictionary<string, object> origMetadata;
	private readonly ARCHIVE_TYPE archiveType;
	private readonly FreenetURI targetURI;
	private readonly object token;
	private readonly InsertContext ctx;
	private readonly bool reportMetadataOnly;
	private readonly bool dontCompress;
	internal byte[] forceCryptoKey;
	internal byte cryptoAlgorithm;
	private readonly bool realTimeFlag;

	/**
	 * Insert a bunch of files as single Archive with .metadata
	 * 
	 * @param parent2
	 * @param cb2
	 * @param metadata2
	 * @param targetURI2 The caller need to clone it for persistance
	 * @param ctx2
	 * @param dontCompress2
	 * @param reportMetadataOnly2
	 * @param token2
	 * @param archiveType2
	 * @param freeData
	 * @param forceCryptoKey
	 * @param cryptoAlgorithm
	 * @param realTimeFlag
	 * 
	 */
	public ContainerInserter(
			BaseClientPutter parent2, 
			IPutCompletionCallback cb2, 
			IDictionary<string, object> metadata2,
			FreenetURI targetURI2,
			InsertContext ctx2,
			bool dontCompress2,
			bool reportMetadataOnly2,
			object token2,
			ARCHIVE_TYPE archiveType2,
			bool freeData,
			byte[] forceCryptoKey,
			byte cryptoAlgorithm,
			bool realTimeFlag) {
		parent = parent2;
		cb = cb2;
		hashCode = base.GetHashCode();
		persistent = parent.Persistent();
		origMetadata = metadata2;
		archiveType = archiveType2;
		targetURI = targetURI2;
		token = token2;
		ctx = ctx2;
		dontCompress = dontCompress2;
		reportMetadataOnly = reportMetadataOnly2;
		containerItems = new List<ContainerElement>();
		this.forceCryptoKey = forceCryptoKey;
		this.cryptoAlgorithm = cryptoAlgorithm;
		this.realTimeFlag = realTimeFlag;
	}

	public virtual void Cancel(ClientContext context) {
		lock (this) {
			if(cancelled) return;
			cancelled = true;
		}
		// Must call onFailure so get removeFrom()'ed
		cb.OnFailure(new InsertException(InsertExceptionMode.CANCELLED), this, context);
	}

	public virtual BaseClientPutter GetParent() {
		return parent;
	}

	public virtual object GetToken() {
		return token;
	}

	public virtual void Schedule(ClientContext context) {
		Start(context);
	}


	private void Start(ClientContext context) {
		if(logDEBUG) Logger.Debug(this, "Atempt to start a container inserter", new Exception("debug"));
		
		MakeMetadata(context);
		
		lock (this) {
			if(finished) return;
		}
		
		InsertBlock block;
		Stream os = null;
		try {
		    IRandomAccessBucket outputBucket = context.GetBucketFactory(persistent).MakeBucket(-1);
			os = new BufferedStream(outputBucket.GetOutputStream());
			string mimeType = (archiveType == ARCHIVE_TYPE.TAR ?
				CreateTarBucket(os) :
				CreateZipBucket(os));
			os = null; // create*Bucket closes os
			if(logMINOR)
				Logger.Minor(this, "Archive size is "+outputBucket.Size());
			
			if(logMINOR) Logger.Minor(this, "We are using "+archiveType);
			
			// Now we have to insert the Archive we have generated.
			
			// Can we just insert it, and not bother with a redirect to it?
			// Thereby exploiting implicit manifest support, which will pick up on .metadata??
			// We ought to be able to !!
			block = new InsertBlock(outputBucket, new ClientMetadata(mimeType), targetURI);
		} catch (IOException e) {
			Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null), context);
			return;
		} finally {
			Closer.Close(os);
		}
		
		bool dc = dontCompress;
		if (!dontCompress) {
			dc = (archiveType == ARCHIVE_TYPE.ZIP);
		}
		
		// Treat it as a splitfile for purposes of determining reinsert count.
		SingleFileInserter sfi = new SingleFileInserter(parent, cb, block, false, ctx, realTimeFlag, dc, reportMetadataOnly, token, archiveType, true, null, true, persistent, 0, 0, null, cryptoAlgorithm, forceCryptoKey, -1);
		if(logMINOR)
			Logger.Minor(this, "Inserting container: "+sfi+" for "+this);
		cb.OnTransition(this, sfi, context);
		try {
			sfi.Schedule(context);
		} catch (InsertException e) {
			Fail(new InsertException(InsertExceptionMode.BUCKET_ERROR, e, null), context);
			return;
		}
	}

	private void MakeMetadata(ClientContext context) {

		IBucket bucket = null;
		int x = 0;

		Metadata md = MakeManifest(origMetadata, "");

		while(true) {
			try {
				bucket = md.ToBucket(context.GetBucketFactory(persistent));
				containerItems.JAdd(new ContainerElement(bucket, ".metadata"));
				return;
			} catch (MetadataUnresolvedException e) {
				try {
					x = Resolve(e, x, null, null, context);
				} catch (IOException e1) {
					Fail(new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null), context);
					return;
				}
			} catch (IOException e) {
				Fail(new InsertException(InsertExceptionMode.INTERNAL_ERROR, e, null), context);
				return;
			}
		}
		
	}

	private int Resolve(MetadataUnresolvedException e, int x, FreenetURI key, string element2, ClientContext context) {
		Metadata[] metas = e.mustResolve;
		foreach (Metadata m in metas) {
			try {
				IBucket bucket = m.ToBucket(context.GetBucketFactory(persistent));
				string nameInArchive = ".metadata-"+(x++);
				containerItems.JAdd(new ContainerElement(bucket, nameInArchive));
				m.Resolve(nameInArchive);
			} catch (MetadataUnresolvedException e1) {
				x = Resolve(e, x, key, element2, context);
			}
		}
		return x;
	}

	private void Fail(InsertException e, ClientContext context) {
		// Cancel all, then call the callback
		lock (this) {
			if(finished) return;
			finished = true;
		}
		cb.OnFailure(e, this, context);
	}

	// A persistent hashCode is helpful in debugging, and also means we can put
	// these objects into sets etc when we need to.
	
	private readonly int hashCode;
	
	public int GetHashCode() {
		return hashCode;
	}
	
	/**
	** OutputStream os will be close()d if this method returns successfully.
	*/
	private string CreateTarBucket(Stream os) {
		if(logMINOR) Logger.Minor(this, "Create a TAR Bucket");
		
		Freenet.Compat.Tar.TarArchiveOutputStream tarOS = new Freenet.Compat.Tar.TarArchiveOutputStream(os);
		try {
			tarOS.SetLongFileMode(Freenet.Compat.Tar.TarArchiveOutputStream.LONGFILE_GNU);
			Freenet.Compat.Tar.TarArchiveEntry ze;

			foreach (ContainerElement ph in containerItems) {
				if (logMINOR)
					Logger.Minor(this, "Putting into tar: " + ph + " data length " + ph.data.Size() + " name " + ph.targetInArchive);
				ze = new Freenet.Compat.Tar.TarArchiveEntry(ph.targetInArchive);
				ze.SetModTime(0);
				long size = ph.data.Size();
				ze.SetSize(size);
				tarOS.PutArchiveEntry(ze);
				BucketTools.CopyTo(ph.data, tarOS, size);
				tarOS.CloseArchiveEntry();
			}
		} finally {
			tarOS.Close();
		}
		
		return ARCHIVE_TYPE.TAR.mimeTypes[0];
	}
	
	private string CreateZipBucket(Stream os) {
		if(logMINOR) Logger.Minor(this, "Create a ZIP Bucket");
		
		Freenet.Compat.Zip.ZipOutputStream zos = new Freenet.Compat.Zip.ZipOutputStream(os);
		try {
			Freenet.Compat.Zip.ZipEntry ze;

			foreach (ContainerElement ph in containerItems) {
				ze = new Freenet.Compat.Zip.ZipEntry(ph.targetInArchive);
				ze.SetTime(0);
				zos.PutNextEntry(ze);
				BucketTools.CopyTo(ph.data, zos, ph.data.Size());
				zos.CloseEntry();
			}
		} finally {
			zos.Close();
		}

		return ARCHIVE_TYPE.ZIP.mimeTypes[0];
	}

	private Metadata MakeManifest(IDictionary<string, object> manifestElements, string archivePrefix) {
		SimpleManifestComposer smc = new Metadata.SimpleManifestComposer();
		foreach (KeyValuePair<string, object> me in manifestElements) {
			string name = me.GetKey();
			object o = me.GetValue();
			if(o is IDictionary<string, object>) {
				IDictionary<string,object> hm = (IDictionary<string, object>) o;
				IDictionary<string,object> subMap = new JavaHashMap<string,object>();
				//System.out.println("Decompose: "+name+" (SubDir)");
				smc.AddItem(name, MakeManifest(hm, archivePrefix+name+ '/'));
				if(logDEBUG)
					Logger.Debug(this, "Sub map for "+name+" : "+subMap.Size()+" elements from "+hm.Size());
			} else if (o is Metadata) {
				//already Metadata, take it as is
				//System.out.println("Decompose: "+name+" (Metadata)");
				smc.AddItem(name, (Metadata)o);
			} else {
				Freenet.Support.Api.ManifestElement element = (Freenet.Support.Api.ManifestElement) o;
				string mimeType = element.GetMimeType();
				ClientMetadata cm;
				if(mimeType == null || mimeType.JEquals(DefaultMIMETypes.DEFAULT_MIME_TYPE))
					cm = null;
				else
					cm = new ClientMetadata(mimeType);
				Metadata m;
				if(element.targetURI != null) {
					//System.out.println("Decompose: "+name+" (ManifestElement, Redirect)");
					m = new Metadata(DocumentType.SIMPLE_REDIRECT, null, null, element.targetURI, cm);
				} else {
					//System.out.println("Decompose: "+name+" (ManifestElement, Data)");
					containerItems.JAdd(new ContainerElement(element.GetData(), archivePrefix+name));
					m = new Metadata(DocumentType.ARCHIVE_INTERNAL_REDIRECT, null, null, archivePrefix+element.fullName, cm);
				}
				smc.AddItem(name, m);
			}
		}
		return smc.GetMetadata();
	}
	
	private bool resumed = false;

    public virtual void OnResume(ClientContext context) {
        lock (this) {
            if(resumed) return;
            resumed = true;
        }
        if(cb != null && cb != parent)
            cb.OnResume(context);
        if(containerItems != null) {
            foreach (ContainerElement e in containerItems) {
                if(e.data != null)
                    e.data.OnResume(context);
            }
        }
        ResumeMetadata(origMetadata, context);
        // Do not call start(). start() immediately transitions to another state.
    }
    
    public static void ResumeMetadata(IDictionary<string, object> map, ClientContext context) {
        IDictionary<string, object> manifestElements = map;
        foreach (object o in manifestElements.Values) {
            if(o is IDictionary<string, object>) {
                ResumeMetadata((IDictionary<string, object>)o, context);
            } else if(o is Freenet.Support.Api.ManifestElement) {
                Freenet.Support.Api.ManifestElement e = (Freenet.Support.Api.ManifestElement) o;
                e.OnResume(context);
            } else if(o is Metadata) {
                // Ignore
            } else if(o is PutHandler) {
                PutHandler handler = (PutHandler) o;
                handler.OnResume(context);
            } else if(o is Freenet.Support.Api.ManifestElement) {
                ((Freenet.Support.Api.ManifestElement)o).OnResume(context);
            } else throw new ArgumentException("Unknown manifest element: "+o);
        }
    }

    public virtual void OnShutdown(ClientContext context) {
        // Ignore.
    }
}
