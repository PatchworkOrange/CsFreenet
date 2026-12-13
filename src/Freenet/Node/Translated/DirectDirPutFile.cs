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

/**
 * Specialized DirPutFile for direct uploads.
 */
public partial class DirectDirPutFile : DirPutFile {

	private readonly IRandomAccessBucket data;
	private readonly long length;
	
	public static DirectDirPutFile Create(string name, string contentTypeOverride, SimpleFieldSet subset, 
			string identifier, bool global, IBucketFactory bf) {
		string s = subset.JGet("DataLength");
		if(s == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "UploadFrom=direct requires a DataLength for "+name, identifier, global);
		long length;
		IRandomAccessBucket data;
		try {
			length = JavaNum.ParseLong(s);
		} catch (FormatException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Could not parse DataLength: "+e.ToString(), identifier, global);
		}
		try {
			if(length == 0)
				data = new NullBucket();
			else
				data = bf.MakeBucket(length);
		} catch (IOException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INTERNAL_ERROR, "Internal error: could not allocate temp bucket: "+e.ToString(), identifier, global);
		}
		string mimeType;
		if(contentTypeOverride == null)
			mimeType = DirPutFile.GuessMIME(name);
		else
			mimeType = contentTypeOverride;
		return new DirectDirPutFile(name, mimeType, length, data);
	}
	
	private DirectDirPutFile(string name, string mimeType, long length, IRandomAccessBucket data) : base(name, mimeType) {
		this.length = length;
		this.data = data;
	}

	public virtual long BytesToRead() {
		return length;
	}

	public virtual void Read(Stream @is) {
		BucketTools.CopyFrom(data, @is, length);
	}

	public virtual void Write(Stream os) {
		BucketTools.CopyTo(data, os, length);
	}

	public override IRandomAccessBucket GetData() {
		return data;
	}

	public void JRead(Stream @is) => Read(@is);
}
