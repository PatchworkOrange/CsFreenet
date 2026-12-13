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
 * Insert a directory from disk as a manifest.
 * 
 * ClientPutDiskDirMessage
 * < generic fields from ClientPutDirMessage >
 * Filename=<filename>
 * AllowUnreadableFiles=<unless true, any unreadable files cause the whole request to fail>
 * End
 * 
 * FIXME this should use the same code as makeDiskDirManifest does for internal
 * directory inserts.
 */
public partial class ClientPutDiskDirMessage : ClientPutDirMessage {

	public const string NAME = "ClientPutDiskDir";
	
	internal FileInfo dirname;
	internal bool allowUnreadableFiles;
	internal bool includeHiddenFiles;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ClientPutDiskDirMessage));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	public ClientPutDiskDirMessage(SimpleFieldSet fs) : base(fs) {
		allowUnreadableFiles = fs.GetBoolean("AllowUnreadableFiles", false);
		includeHiddenFiles = fs.GetBoolean("includeHiddenFiles", false);
		string fnam = fs.JGet("Filename");
		if(fnam == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Filename missing", identifier, global);
		dirname = new FileInfo(fnam);
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		if(!handler.GetServer().GetCore().AllowUploadFrom(dirname))
			throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "Not allowed to upload from "+dirname, identifier, global);
		// Create a directory listing of Buckets of data, mapped to ManifestElement's.
		// Directories are sub-HashMap's.
		IDictionary<string, object> buckets = MakeBucketsByName(dirname, "");
		handler.StartClientPutDir(this, buckets, true);
	}

    /**
     * Create a map of String -> Bucket for every file in a directory
     * and its subdirs.
     * @throws MessageInvalidException 
     */
    private IDictionary<string, object> MakeBucketsByName(FileInfo thisdir, string prefix) {
    	
    	if(logMINOR)
    		Logger.Minor(this, "Listing directory: "+thisdir);
    	
    	IDictionary<string, object> ret = new JavaHashMap<string, object>();
    	
    	FileInfo[] filelist= thisdir.ListFiles();
    	if(filelist == null)
    		throw new MessageInvalidException(ProtocolErrorMessage.FILE_NOT_FOUND, "No such directory!", identifier, global);
    	for(int i = 0 ; i < filelist.Length ; i++) {
    		if(filelist[i].IsHidden() && !includeHiddenFiles) continue;
                //   Skip unreadable files and dirs
		//   Skip files nonexistent (dangling symlinks) - check last
	        if (filelist[i].CanRead() && filelist[i].JExists()) {
	        	if (filelist[i].IsFile()) {
	        		FileInfo f = filelist[i];
	        		
	        		FileBucket bucket = new FileBucket(f, true, false, false, false);
	        		
	        		ret.JPut(f.GetName(), new ManifestElement(f.GetName(), prefix + f.GetName(), bucket, DefaultMIMETypes.GuessMIMEType(f.GetName(), true), f.Length));
	        	} else if(filelist[i].IsDirectory()) {
	        		IDictionary<string, object> subdir = MakeBucketsByName(JavaIO.NewFile(thisdir, filelist[i].GetName()), prefix
					        + filelist[i].GetName() + '/');
	        		ret.JPut(filelist[i].GetName(), subdir);
	        	} else if(!allowUnreadableFiles) {
	        		throw new MessageInvalidException(ProtocolErrorMessage.FILE_NOT_FOUND, "Not directory and not file: "+filelist[i], identifier, global);
	        	}
	        } else {
	        	if(!allowUnreadableFiles)
	        		throw new MessageInvalidException(ProtocolErrorMessage.FILE_NOT_FOUND, "Not readable or doesn't exist: "+filelist[i], identifier, global);
	        }
    	}
    	return ret;
	}

	internal override long DataLength() {
		return 0;
	}

	internal virtual string GetIdentifier() {
		return identifier;
	}

	public override void ReadFrom(Stream @is, IBucketFactory bf, FCPServer server) {
		// Do nothing
	}

	protected internal override void WriteData(Stream os) {
		// Do nothing
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
