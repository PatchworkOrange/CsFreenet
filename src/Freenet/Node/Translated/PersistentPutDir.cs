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
public partial class PersistentPutDir : FCPMessage {

	internal const string name = "PersistentPutDir";
	
	internal string identifier;
	internal FreenetURI uri;
	internal FreenetURI privateURI;
	internal int verbosity; 
	internal short priorityClass;
	internal Persistence persistence; 
	internal bool global;
	private readonly IDictionary<string, object> manifestElements;
	internal string defaultName;
	internal string token;
	internal bool started;
	internal int maxRetries;
	internal bool wasDiskPut;
	private readonly SimpleFieldSet cached;
	internal bool dontCompress;
	internal string compressorDescriptor;
	internal bool realTime;
	internal byte[] splitfileCryptoKey;
	internal InsertContext.CompatibilityMode compatMode;
	
	public PersistentPutDir(string identifier, FreenetURI publicURI, FreenetURI privateURI, int verbosity, short priorityClass,
	        Persistence persistence, bool global, string defaultName, IDictionary<string, object> manifestElements,
	        string token, bool started, int maxRetries, bool dontCompress, string compressorDescriptor, bool wasDiskPut, bool realTime, byte[] splitfileCryptoKey,
	        InsertContext.CompatibilityMode cmode) {
		this.identifier = identifier;
		this.uri = publicURI;
		this.privateURI = privateURI;
		this.verbosity = verbosity;
		this.priorityClass = priorityClass;
		this.persistence = persistence;
		this.global = global;
		this.defaultName = defaultName;
		this.manifestElements = manifestElements;
		this.token = token;
		this.started = started;
		this.maxRetries = maxRetries;
		this.wasDiskPut = wasDiskPut;
		this.dontCompress = dontCompress;
		this.compressorDescriptor = compressorDescriptor;
		this.realTime = realTime;
		this.splitfileCryptoKey = splitfileCryptoKey;
		this.compatMode = cmode;
		cached = GenerateFieldSet();
	}

	private SimpleFieldSet GenerateFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(false); // false because this can get HUGE
		fs.PutSingle("Identifier", identifier);
		fs.PutSingle("URI", uri.ToString(false, false));
		if(privateURI != null)
			fs.PutSingle("PrivateURI", privateURI.ToString(false, false));
		fs.JPut("Verbosity", verbosity);
		fs.PutSingle("Persistence", persistence.ToString().JToLowerCase());
		fs.JPut("PriorityClass", priorityClass);
		fs.JPut("Global", global);
		fs.PutSingle("PutDirType", wasDiskPut ? "disk" : "complex");
		fs.PutOverwrite("CompatibilityMode", compatMode.Name());
		SimpleFieldSet files = new SimpleFieldSet(false);
		// Flatten the hierarchy, it can be reconstructed on restarting.
		// Storing it directly would be a PITA.
		// FIXME/RESOLVE: The new BaseManifestPutter's container mode does not hold the origin data,
		//                 after composing the PutHandlers (done in BaseManifestPutter), they are 'lost':
		//                 A resumed half done container put can not get the complete file list from BaseManifestPutter.
		//                 Is it really necessary to include the file list here?
		ManifestElement[] elements = BaseManifestPutter.Flatten(manifestElements);
		fs.PutSingle("DefaultName", defaultName);
		for(int i=0;i<elements.Length;i++) {
			string num = JavaString.ValueOf(i);
			ManifestElement e = elements[i];
			string mimeOverride = e.GetMimeTypeOverride();
			SimpleFieldSet subset = new SimpleFieldSet(false);
			FreenetURI tempURI = e.GetTargetURI();
			subset.PutSingle("Name", e.GetName());
			if(tempURI != null) {
				subset.PutSingle("UploadFrom", "redirect");
				subset.PutSingle("TargetURI", tempURI.ToString());
			} else {
				IBucket origData = e.GetData();
				IBucket data = origData;
				if(data is DelayedFreeBucket) {
					data = ((DelayedFreeBucket)data).GetUnderlying();
				} else if(data is DelayedFreeRandomAccessBucket) {
				    data = ((DelayedFreeRandomAccessBucket)data).GetUnderlying();
				}
				subset.JPut("DataLength", e.GetSize());
				if(mimeOverride != null)
					subset.PutSingle("Metadata.ContentType", mimeOverride);
				// What to do with the bucket?
				// It is either a persistent encrypted bucket or a file bucket ...
				if(data == null) {
					Logger.Error(this, "Bucket already freed: "+e.GetData()+" for "+e+" for "+e.GetName()+" for "+identifier);
				} else if(data is FileBucket) {
					subset.PutSingle("UploadFrom", "disk");
					subset.PutSingle("Filename", ((FileBucket)data).GetFile().GetPath());
				} else if (data is PaddedEphemerallyEncryptedBucket || data is NullBucket || data is PersistentTempFileBucket || data is TempBucketFactory.TempBucket || data is EncryptedRandomAccessBucket) {
					subset.PutSingle("UploadFrom", "direct");
				} else {
					throw new InvalidOperationException("Don't know what to do with bucket: "+data);
				}
			}
			files.JPut(num, subset);
		}
		files.JPut("Count", elements.Length);
		fs.JPut("Files", files);
		if(token != null)
			fs.PutSingle("ClientToken", token);
		fs.JPut("Started", started);
		fs.JPut("MaxRetries", maxRetries);
		fs.JPut("DontCompress", dontCompress);
		if(compressorDescriptor != null)
			fs.PutSingle("Codecs", compressorDescriptor);
		fs.JPut("RealTime", realTime);
		if(splitfileCryptoKey != null)
			fs.PutSingle("SplitfileCryptoKey", HexUtil.BytesToHex(splitfileCryptoKey));
		return fs;
	}

	public override SimpleFieldSet GetFieldSet() {
		return cached;
	}

	public override string GetName() {
		return name;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "PersistentPut goes from server to client not the other way around", identifier, global);
	}

}
