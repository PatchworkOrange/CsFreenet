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

public partial class RedirectDirPutFile : DirPutFile {

	internal FreenetURI targetURI;

        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RedirectDirPutFile));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}
	
	public static RedirectDirPutFile Create(string name, string contentTypeOverride, SimpleFieldSet subset, 
			string identifier, bool global) {
		string target = subset.JGet("TargetURI");
		if(target == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "TargetURI missing but UploadFrom=redirect", identifier, global);
		FreenetURI targetURI;
		try {
			targetURI = new FreenetURI(target);
		} catch (MalformedURLException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid TargetURI: "+e, identifier, global);
		}
        if(logMINOR)
        	Logger.Minor(typeof(RedirectDirPutFile), "targetURI = "+targetURI);
        string mimeType;
        if(contentTypeOverride != null)
        	mimeType = contentTypeOverride;
        else
        	mimeType = GuessMIME(name);
        return new RedirectDirPutFile(name, mimeType, targetURI);
	}
	
	public RedirectDirPutFile(string name, string mimeType, FreenetURI targetURI) : base(name, mimeType) {
		this.targetURI = targetURI;
	}

	public override IRandomAccessBucket GetData() {
		return null;
	}

	public override ManifestElement GetElement() {
		return new ManifestElement(name, targetURI, GetMIMEType());
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
