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
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using ManifestElement = Freenet.Support.Api.ManifestElement;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * <pre>
 * ClientPutComplexDir
 * &lt; ... standard ClientPutDir headers ... &gt;
 * Files.0.Name=hello.txt
 * Files.0.UploadFrom=direct
 * Files.0.Metadata.ContentType=text/plain
 * Files.0.DataLength=6
 *  ( upload the 6 bytes following this message as hello.txt, type plain text)
 * Files.1.Name=something.pdf
 * Files.1.UploadFrom=disk
 * Files.1.Filename=something.pdf
 *  ( upload something.pdf, guess the mime type from the filename )
 * Files.2.Name=toad.jpeg
 * Files.2.UploadFrom=redirect
 * Files.2.TargetURI=CHK@...,...,...
 * Files.2.Metadata.ContentType=image/jpeg
 *  ( not yet supported, but would be really useful! FIXME ! )
 * (note that the Files.x must always be a decimal integer. We use these for sort 
 *  order for UploadFrom=direct. they must be sequential and start at 0).
 * ...
 * End
 * &lt;data from above direct uploads, ***in alphabetical order***&gt;
 * </pre>
 */
public partial class ClientPutComplexDirMessage : ClientPutDirMessage {

	/** The files attached to this message, in a directory hierarchy */
	private readonly IDictionary<string, object /* <HashMap || DirPutFile> */> filesByName;
	/** Any files we want to read data from */
	private readonly JavaLinkedList<DirPutFile> filesToRead;
	/** Total number of bytes of attached data */
	private readonly long attachedBytes;
	
	public ClientPutComplexDirMessage(SimpleFieldSet fs, IBucketFactory bfTemp, PersistentTempBucketFactory bfPersistent) : base(fs) {
		
		filesByName = new JavaHashMap<string, object>();
		filesToRead = new JavaLinkedList<DirPutFile>();
		long totalBytes = 0;
		// Now parse the meat
		SimpleFieldSet files = fs.Subset("Files");
		if(files == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Missing Files section", identifier, global);
		bool logMINOR = Logger.ShouldLog(LogLevel.MINOR, this);
		for(int i=0;;i++) {
			SimpleFieldSet subset = files.Subset(JavaString.ValueOf(i));
			if(subset == null) break;
			DirPutFile f = DirPutFile.Create(subset, identifier, global, (persistence == Persistence.FOREVER) ? bfPersistent : bfTemp);
			AddFile(f);
			if(logMINOR) Logger.Minor(this, "Adding "+f);
			if(f is DirectDirPutFile) {
				totalBytes += ((DirectDirPutFile)f).BytesToRead();
				filesToRead.AddLast(f);
				if(logMINOR) Logger.Minor(this, "totalBytes now "+totalBytes);
			}
		}
		attachedBytes = totalBytes;
	}
	
	/**
	 * Add a file to the filesByName.
	 * @throws MessageInvalidException 
	 */
	private void AddFile(DirPutFile f) {
		AddFile(filesByName, f.GetName(), f);
	}
	
	private void AddFile(IDictionary<string, object> byName, string name, DirPutFile f) {
		int idx = name.JIndexOf('/');
		if(idx == -1) {
			byName.JPut(name, f);
		} else {
			string before = name.JSubstring(0, idx);
			string after = name.JSubstring(idx+1);
			object o = byName.JGet(before);
			if(o != null) {
				if (o is IDictionary<string, object>) {
					AddFile((IDictionary<string, object>) o, after, f);
					return;
				} else {
					throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "Cannot be both a file and a directory: "+before, identifier, global);
				}
			} else {
				o = new JavaHashMap<object, object>();
				byName.JPut(before, o);
				AddFile((IDictionary<string, object>) o, after, f);
			}
		}
	}

	internal const string NAME = "ClientPutComplexDir";
	
	public override string GetName() {
		return NAME;
	}

	internal override long DataLength() {
		return attachedBytes;
	}

	internal virtual string GetIdentifier() {
		return identifier;
	}

	public override void ReadFrom(Stream @is, IBucketFactory bf, FCPServer server) {
		foreach (DirPutFile f in filesToRead) {
			((DirectDirPutFile)f).JRead(@is);
		}
	}

	protected internal override void WriteData(Stream os) {
		foreach (DirPutFile f in filesToRead) {
			((DirectDirPutFile)f).Write(os);
		}
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		// Convert the hierarchical hashmap's of DirPutFile's to hierarchical hashmap's
		// of ManifestElement's.
		// Then simply create the ClientPutDir.
		IDictionary<string, object> manifestElements = new JavaHashMap<string, object>();
		ConvertFilesByNameToManifestElements(filesByName, manifestElements, node);
		handler.StartClientPutDir(this, manifestElements, false);
	}

	/**
	 * Convert a hierarchy of HashMap's containing DirPutFile's into a hierarchy of
	 * HashMap's containing ManifestElement's.
	 */
	private void ConvertFilesByNameToManifestElements(IDictionary<string, object> filesByName,
	        IDictionary<string, object> manifestElements, Freenet.Node.Node node) {
		
		foreach (KeyValuePair<string, object> entry in filesByName) {
			string tempName = entry.GetKey();
			object val = entry.GetValue();
			if(val is IDictionary<string, object>) {
				IDictionary<string, object> h = (IDictionary<string, object>) val;
				IDictionary<string, object> manifests = new JavaHashMap<string, object>();
				manifestElements.JPut(tempName, manifests);
				ConvertFilesByNameToManifestElements(h, manifests, node);
			} else {
				DirPutFile f = (DirPutFile) val;
				if(f is DiskDirPutFile && !node.GetClientCore().AllowUploadFrom(((DiskDirPutFile)f).GetFile()))
					throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "Not allowed to upload "+((DiskDirPutFile) f).GetFile(), identifier, global);
				ManifestElement e = f.GetElement();
				manifestElements.JPut(tempName, e);
			}
		}
	}

}
