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
 * A request to upload a file to a manifest.
 * A ClientPutComplexDir will contain many of these.
 */
public abstract partial class DirPutFile {

	internal string name;
	internal ClientMetadata meta;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(DirPutFile));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	protected internal DirPutFile(string name, string mimeType) {
		this.name = name;
		meta = new ClientMetadata(mimeType);
	}

	protected internal static string GuessMIME(string name) {
		// Guess it just from the name
		return DefaultMIMETypes.GuessMIMEType(name, true);
	}

	/**
	 * Create a DirPutFile from a SimpleFieldSet.
	 */
	public static DirPutFile Create(SimpleFieldSet subset, string identifier, bool global, IBucketFactory bf) {
		string name = subset.JGet("Name");
		if(name == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Missing field Name", identifier, global);
		string contentTypeOverride = subset.JGet("Metadata.ContentType");
		if(contentTypeOverride != null && !contentTypeOverride.JIsEmpty() && !DefaultMIMETypes.IsPlausibleMIMEType(contentTypeOverride)) {
			throw new MessageInvalidException(ProtocolErrorMessage.BAD_MIME_TYPE, "Bad MIME type in Metadata.ContentType", identifier, global);
		}
		string type = subset.JGet("UploadFrom");
		if((type == null) || type.JEqualsIgnoreCase("direct")) {
			return DirectDirPutFile.Create(name, contentTypeOverride, subset, identifier, global, bf);
		} else if(type.JEqualsIgnoreCase("disk")) {
			return DiskDirPutFile.Create(name, contentTypeOverride, subset, identifier, global);
		} else if(type.JEqualsIgnoreCase("redirect")) {
			return RedirectDirPutFile.Create(name, contentTypeOverride, subset, identifier, global);
		} else {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Unsupported or unknown UploadFrom: "+type, identifier, global);
		}
	}

	public virtual string GetName() {
		return name;
	}

	public virtual string GetMIMEType() {
		return meta.GetMIMEType();
	}

	public abstract IRandomAccessBucket GetData();

	public virtual ManifestElement GetElement() {
		string n = name;
		int idx = n.JLastIndexOf('/');
		if(idx != -1) n = n.JSubstring(idx+1);
		if(logMINOR)
			Logger.Minor(this, "Element name: "+name+" -> "+n);
		return new ManifestElement(n, GetData(), GetMIMEType(), GetData().Size());
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
