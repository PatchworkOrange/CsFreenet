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
public abstract partial class DataCarryingMessage : BaseDataCarryingMessage {

    /** If this is a message from the client, then the Bucket was created by createBucket() and 
     * will be a RandomAccessBucket. However if it is a message we are sending to the client, it 
     * may not be. FIXME split up into two classes? */
	protected internal IBucket bucket;
	
	internal virtual IRandomAccessBucket CreateBucket(IBucketFactory bf, long length, FCPServer server) {
		return bf.MakeBucket(length);
	}
	
	internal abstract string GetIdentifier();
	internal abstract bool IsGlobal();

	protected internal bool freeOnSent;
	
	internal virtual void SetFreeOnSent() {
		freeOnSent = true;
	}

	public override void ReadFrom(Stream @is, IBucketFactory bf, FCPServer server) {
		long len = DataLength();
		if(len < 0) return;
		if(len == 0) {
			bucket = new NullBucket();
			return;
		}
		IRandomAccessBucket tempBucket;
		try {
			tempBucket = CreateBucket(bf, len, server);
		} catch (IOException e) {
			Logger.Error(this, "Bucket error: "+e, e);
			FileUtil.Copy(@is, new NullOutputStream(), len);
			throw new MessageInvalidException(ProtocolErrorMessage.INTERNAL_ERROR, e.ToString(), GetIdentifier(), IsGlobal());
		} catch (PersistenceDisabledException e) {
            Logger.Error(this, "Bucket error: "+e, e);
            FileUtil.Copy(@is, new NullOutputStream(), len);
            throw new MessageInvalidException(ProtocolErrorMessage.PERSISTENCE_DISABLED, null, GetIdentifier(), IsGlobal());
        }
		BucketTools.CopyFrom(tempBucket, @is, len);
		this.bucket = tempBucket;
	}
	
	protected internal override void WriteData(Stream os) {
		long len = DataLength();
		if(len > 0) BucketTools.CopyTo(bucket, os, len);
		if(freeOnSent) bucket.Free(); // Always transient so no removeFrom() needed.
	}
	
	internal override string GetEndString() {
		return "Data";
	}
	
	/** Should only be called from code parsing a message sent to us, in which case Bucket will be a
     * RandomAccessBucket, which it needs to be as it's likely to be inserted. If we are sending a 
     * message to the client, it might not be. FIXME split up into two classes? */
    public virtual IRandomAccessBucket GetRandomAccessBucket() {
        return (IRandomAccessBucket) bucket;
    }
	
}
