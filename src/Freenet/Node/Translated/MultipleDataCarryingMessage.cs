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

public abstract partial class MultipleDataCarryingMessage : BaseDataCarryingMessage {

	//The iteration order matters, hence a LinkedHashMap
	protected internal IDictionary<string, IBucket> buckets = new OrderedDictionary<string, IBucket>();
	
	protected internal bool freeOnSent;
	
	internal virtual void SetFreeOnSent() {
		freeOnSent = true;
	}

	//We can't read an arbitrary multiple data carrying message from an InputStream
	//This class is only used to send such messages to the client
	public override void ReadFrom(Stream @is, IBucketFactory bf, FCPServer server) {
		throw new NotSupportedException();
	}
	
	protected internal override void WriteData(Stream os) {
			foreach (KeyValuePair<string, IBucket> entry in buckets) {
				IBucket bucket = entry.GetValue();
				BucketTools.CopyTo(bucket, os, bucket.Size());
				if(freeOnSent) bucket.Free(); // Always transient so no removeFrom() needed.
			}
	}
	
	public override SimpleFieldSet GetFieldSet() {
		int dataLength = 0;
		SimpleFieldSet fs = new SimpleFieldSet(true);
		foreach (KeyValuePair<string, IBucket> entry in buckets) {
			string field = entry.GetKey();
			IBucket bucket = entry.GetValue();
			fs.JPut(field + "Length", bucket.Size());
			dataLength += (int)bucket.Size();
		}
		fs.JPut("DataLength", dataLength);
		return fs;
	}
	
	internal override long DataLength() {
		int dataLength = 0;
		foreach (IBucket bucket in buckets.Values)
			dataLength += (int)bucket.Size();
		return dataLength;
	}
	
	internal override string GetEndString() {
		return "Data";
	}
}