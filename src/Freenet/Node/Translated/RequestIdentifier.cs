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

/** Identifies a request and its client. Stable serialization format - must not change without
 * version bump, must maintain back compatibility within reason. This is initially used to check 
 * for whether we've already loaded a request, but it will also be used for last-resort restarting
 * a request when serialization has failed.
 * @author toad
 */
public partial class RequestIdentifier {
    
    public partial class RequestType : JavaEnum<RequestType> {
	public static readonly RequestType GET = new RequestType(0, "GET");
	public static readonly RequestType PUT = new RequestType(1, "PUT");
	public static readonly RequestType PUTDIR = new RequestType(2, "PUTDIR");

	internal RequestType(int __ordinal, string __name) : base(__ordinal, __name) { }
}
    
    internal static readonly int MAGIC = 0x25ebd38d;
    internal const short VERSION = 1;
    
    internal bool globalQueue;
    internal string clientName;
    internal string identifier;
    public readonly RequestType type;
    
    public RequestIdentifier(bool globalQueue, string clientName, string identifier, 
            RequestType type) {
        this.globalQueue = globalQueue;
        this.clientName = clientName;
        this.identifier = identifier;
        this.type = type;
    }
    
    public RequestIdentifier(IDataInput dis) {
        int magic = dis.ReadInt();
        if(magic != MAGIC) throw new IOException("Bad magic");
        short version = dis.ReadShort();
        if(version != VERSION) throw new IOException("Bad version");
        this.globalQueue = dis.ReadBoolean();
        if(globalQueue)
            clientName = null;
        else
            clientName = dis.ReadUTF();
        identifier = dis.ReadUTF();
        RequestType[] types = RequestType.Values();
        short typeKey = dis.ReadShort();
        if(typeKey < 0 || typeKey >= types.Length) throw new IOException("Bogus type");
        type = types[typeKey];
    }
    
    public virtual void WriteTo(IDataOutput dos) {
        dos.WriteInt(MAGIC);
        dos.WriteShort(VERSION);
        dos.WriteBoolean(globalQueue);
        if(!globalQueue)
            dos.WriteUTF(clientName);
        dos.WriteUTF(identifier);
        dos.WriteShort(type.Ordinal());
    }
    
    /** Only compare the identifier, not the type. */
    public virtual bool SameIdentifier(RequestIdentifier other) {
        if(globalQueue != other.globalQueue) return false;
        if(!globalQueue) {
            if(!clientName.JEquals(other.clientName)) return false;
        }
        if (globalQueue != other.globalQueue)
            return false;
        if(!identifier.JEquals(other.identifier)) return false;
        return true;
    }

    public int GetHashCode() {
        int prime = 31;
        int result = 1;
        result = prime * result + ((clientName == null) ? 0 : clientName.GetHashCode());
        result = prime * result + (globalQueue ? 1231 : 1237);
        result = prime * result + ((identifier == null) ? 0 : identifier.GetHashCode());
        // Intentionally don't include the type at all.
        return result;
    }

    public bool Equals(object obj) {
        if (this == obj)
            return true;
        if (obj == null)
            return false;
        if(!(obj is RequestIdentifier))
            return false;
        RequestIdentifier other = (RequestIdentifier) obj;
        if(globalQueue != other.globalQueue) return false;
        if(!globalQueue) {
            if(!clientName.JEquals(other.clientName)) return false;
        }
        if (globalQueue != other.globalQueue)
            return false;
        if(!identifier.JEquals(other.identifier)) return false;
        if (type != other.type)
            return false;
        return true;
    }
}