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
 * FCP message: Modify a persistent request.
 * 
 * ModifyPersistentRequest
 * Identifier=request identifier
 * Verbosity=1023 // change verbosity
 * PriorityClass=1 // change priority class
 * ClientToken=new client token // change client token
 * MaxRetries=100 // change max retries
 * Global=true
 * EndMessage
 */
public partial class ModifyPersistentRequest : FCPMessage {

	internal const string NAME = "ModifyPersistentRequest";
	
	internal string identifier;
	internal bool global;
	// negative means don't change
	internal short priorityClass;
	internal string clientToken;
	
	internal ModifyPersistentRequest(SimpleFieldSet fs) {
		this.global = fs.GetBoolean("Global", false);
		this.identifier = fs.JGet("Identifier");
		this.clientToken = fs.JGet("ClientToken");
		if(identifier == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Missing field: Identifier", null, global);
		string prio = fs.JGet("PriorityClass");
		if(prio != null) {
			try {
				priorityClass = Java.ParseShort(prio);
				if(!RequestStarter.IsValidPriorityClass(priorityClass))
					throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid priority class "+priorityClass+" - range is "+RequestStarter.PAUSED_PRIORITY_CLASS+" to "+RequestStarter.MAXIMUM_PRIORITY_CLASS, identifier, global);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Could not parse PriorityClass: "+e.Message, identifier, global);
			}
		} else
			priorityClass = -1;
	}
	
	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		fs.PutSingle("Identifier", identifier);
		fs.JPut("Global", global);
		fs.JPut("PriorityClass", priorityClass);
		if(clientToken != null)
			fs.PutSingle("ClientToken", clientToken);
		return fs;
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		
		ClientRequest req = handler.GetRebootRequest(global, handler, identifier);
		if(req == null) {
		    try {
                node.GetClientCore().GetClientContext().jobRunner.Queue(new PersistentJob_Anon1(this, handler), NativeThread.NORM_PRIORITY);
            } catch (PersistenceDisabledException e) {
                ProtocolErrorMessage msg = new ProtocolErrorMessage(ProtocolErrorMessage.NO_SUCH_IDENTIFIER, false, null, identifier, global);
                handler.Send(msg);
            }
		} else {
			req.ModifyRequest(clientToken, priorityClass, node.GetClientCore().GetFCPServer());
		}
	}


	public partial class PersistentJob_Anon1 : IPersistentJob {
	internal ModifyPersistentRequest outer;

		internal FCPConnectionHandler handler;
		internal PersistentJob_Anon1(ModifyPersistentRequest outer, FCPConnectionHandler handler) { this.outer = outer; this.handler = handler; }

                    
                    public virtual bool Run(ClientContext context) {
                        ClientRequest req = handler.GetForeverRequest(outer.global, handler, outer.identifier);
                        if(req==null){
                            Logger.Error(this, "Huh ? the request is null!");
                            ProtocolErrorMessage msg = new ProtocolErrorMessage(ProtocolErrorMessage.NO_SUCH_IDENTIFIER, false, null, outer.identifier, outer.global);
                            handler.Send(msg);
                            return false;
                        } else {
                            req.ModifyRequest(outer.clientToken, outer.priorityClass, handler.GetServer());
                        }
                        return true;
                    }
                    
                
	}
}
