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

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class DiskDirPutFile : DirPutFile {

	internal FileInfo file;
	
	public static DiskDirPutFile Create(string name, string contentTypeOverride, SimpleFieldSet subset, 
			string identifier, bool global) {
		string s = subset.JGet("Filename");
		if(s == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Missing field: Filename on "+name, identifier, global);
		FileInfo file = new FileInfo(s);
		string mimeType;
		if(contentTypeOverride == null)
			mimeType = GuessMIME(name, file);
		else
			mimeType = contentTypeOverride;
		return new DiskDirPutFile(name, mimeType, file);
	}
	
	// FIXME implement FileHash support
	public DiskDirPutFile(string name, string mimeType, FileInfo f) : base(name, mimeType) {
 		this.file = f;
	}

	protected internal static string GuessMIME(string name, FileInfo file) {
		string mime = DirPutFile.GuessMIME(name);
		if(mime == null) {
			mime = DefaultMIMETypes.GuessMIMEType(file.GetName(), false /* fixme? */);
		}
		return mime;
	}

	public override IRandomAccessBucket GetData() {
		return new FileBucket(file, true, false, false, false);
	}

	public virtual FileInfo GetFile() {
		return file;
	}

}
