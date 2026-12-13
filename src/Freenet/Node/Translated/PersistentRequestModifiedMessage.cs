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
/**
 * Node answer message after a ModifyPerPersistentRequest message from client. 
 */
public partial class PersistentRequestModifiedMessage : FCPMessage {

    private readonly string ident;
    private readonly bool global;
    
    private readonly short priorityClass;
    private readonly string clientToken;
    
    public PersistentRequestModifiedMessage(string identifier, bool global, short priorityClass) : this(identifier, global, priorityClass, null) { // clientToken not set
    }

    public PersistentRequestModifiedMessage(string identifier, bool global, string clientToken) : this(identifier, global, (short)(-1), clientToken) { // priorityClass not set
    }

    public PersistentRequestModifiedMessage(string identifier, bool global, short priorityClass, string clientToken) {
        this.ident = identifier;
        this.global = global;
        this.priorityClass = priorityClass;
        this.clientToken = clientToken;
    }

    public override SimpleFieldSet GetFieldSet() {
        SimpleFieldSet fs = new SimpleFieldSet(true);
        fs.PutSingle("Identifier", ident);
        fs.JPut("Global", global);
        if(priorityClass >= 0)   fs.JPut("PriorityClass", priorityClass);
        if(clientToken != null ) fs.PutSingle("ClientToken", clientToken);
        return fs;
    }

    public override string GetName() {
        return "PersistentRequestModified";
    }

    public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
        throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "PersistentRequestModified goes from server to client not the other way around", ident, global);
    }

}
