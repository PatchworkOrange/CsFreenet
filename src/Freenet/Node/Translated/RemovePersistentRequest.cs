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
 * Client telling node to remove a (completed or not) persistent request.
 */
public partial class RemovePersistentRequest : FCPMessage {

	internal const string NAME = "RemoveRequest";
	internal const string ALT_NAME = "RemovePersistentRequest";
	
	internal string identifier;
	internal bool global;
	
	public RemovePersistentRequest(SimpleFieldSet fs) {
		this.global = fs.GetBoolean("Global", false);
		this.identifier = fs.JGet("Identifier");
		if(identifier == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Must have Identifier", null, global);
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle("Identifier", identifier);
		return fs;
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		ClientRequest req = handler.RemovePersistentRebootRequest(global, identifier);
		if(req == null && !global) {
			req = handler.RemoveRequestByIdentifier(identifier, true);
		}
		if(req == null) {
		    try {
                handler.GetServer().GetCore().GetClientContext().jobRunner.Queue(new PersistentJob_Anon1(this, handler), NativeThread.HIGH_PRIORITY);
            } catch (PersistenceDisabledException e) {
                FCPMessage err = new ProtocolErrorMessage(ProtocolErrorMessage.PERSISTENCE_DISABLED, false, "Persistence disabled and non-persistent request not found", identifier, global);
                handler.Send(err);
            }
		}
	}


	public partial class PersistentJob_Anon1 : IPersistentJob {
	internal RemovePersistentRequest outer;

		internal FCPConnectionHandler handler;
		internal PersistentJob_Anon1(RemovePersistentRequest outer, FCPConnectionHandler handler) { this.outer = outer; this.handler = handler; }

                    
                    public virtual bool Run(ClientContext context) {
                        try {
                            ClientRequest req = handler.RemovePersistentForeverRequest(outer.global, outer.identifier);
                            if(req == null) {
                                Logger.Error(this, "Huh ? the request is null!");
                                return false;
                            }
                            return true;
                        } catch (MessageInvalidException e) {
                            FCPMessage err = new ProtocolErrorMessage(e.protocolCode, false, e.Message, e.ident, e.global);
                            handler.Send(err);
                            return false;
                        }
                    }
                    
                
	}
}
