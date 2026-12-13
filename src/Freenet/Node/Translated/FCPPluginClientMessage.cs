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
using SendDirection = Freenet.Clients.Fcp.IFCPPluginConnection.SendDirection;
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
 * This class parses the network format for a FCP message which is send from a FCP client
 * to a FCP server plugin.<br>
 * It is the inverse of {@link FCPPluginServerMessage} which produces the on-network format of
 * server to client messages.<br>
 * 
 * There is a similar class {@link FCPPluginMessage} which serves as a container of FCP plugin
 * messages which are produced and consumed by the actual server and client plugin implementations.
 * Consider this class here as an internal representation of FCP plugin messages used solely
 * for parsing client-to-server messages, while the other one is the external representation used
 * for both server and client messages.
 * Also notice that interface {@link FCPPluginConnection} consumes only objects of type
 * {@link FCPPluginMessage}, not of this class here: As the external representation to both server
 * and client, it does not care whether a message is from the server or the client, and is
 * only interested in the external representation {@link FCPPluginMessage} of the message.<br><br>
 * 
 * ATTENTION: The on-network name of this message is different: It is {@value #NAME}. The class
 * previously had the same name but it was decided to rename it to fix the name clash with the
 * aforementioned external representation class {@link FCPPluginMessage}. To stay backward
 * compatible, it was decided to keep the raw network message name as is.<br>
 * TODO: Would it technically be possible to add a second name to the on-network data so we
 * can get rid of the old name after a transition period?<br><br>
 * 
 * @link FCPPluginConnection
 *     FCPPluginConnection gives an overview of how plugin messaging works in general.
 * @link FCPPluginConnectionImpl
 *     FCPPluginConnectionImpl gives an overview of the internal code paths which messages take.
 * @author saces
 * @author xor (xor@freenetproject.org)
 * 
 * FCPPluginMessage
 * Identifer=me
 * PluginName=plugins.HelloFCP.HelloFCP
 * Param.Itemname1=value1
 * Param.Itemname2=value2
 * ...
 * 
 * EndMessage
 *    or
 * DataLength=datasize
 * Data
 * <datasize> bytes of data
 * 
 */
public partial class FCPPluginClientMessage : DataCarryingMessage {
	
    /**
     * On-network format name of the message.
     * 
     * ATTENTION: This one is different to the class name. For an explanation, see the class-level
     * JavaDoc {@link FCPPluginClientMessage}.
     */
	public const string NAME = "FCPPluginMessage";
	
	public const string PARAM_PREFIX = "Param";

    /** @see FCPPluginMessage#identifier */
	private readonly string identifier;

    /** @see PluginManager#getPluginFCPServer(String) */
	private readonly string pluginname;

    /** @see FCPPluginMessage#data */
	private readonly long dataLength;

    /** @see FCPPluginMessage#params */
	private readonly SimpleFieldSet plugparams;

    /** @see FCPPluginMessage#success */
    private readonly bool? success;

    /** @see FCPPluginMessage#errorCode */
    private readonly string errorCode;

    /** @see FCPPluginMessage#errorMessage */
    private readonly string errorMessage;

    internal FCPPluginClientMessage(SimpleFieldSet fs) {
		identifier = fs.JGet("Identifier");
		if(identifier == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, NAME + " must contain a Identifier field", null, false);
		pluginname = fs.JGet("PluginName");
		if(pluginname == null)
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, NAME + " must contain a PluginName field", identifier, false);
		
		bool havedata = "Data".JEquals(fs.GetEndMarker());
		
		string dataLengthString = fs.JGet("DataLength");
		
		if(!havedata && (dataLengthString != null))
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "A nondata message can't have a DataLength field", identifier, false);

		if(havedata) {
			if (dataLengthString == null)
				throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "Need DataLength on a Datamessage", identifier, false);
		
			try {
				dataLength = JavaNum.ParseLong(dataLengthString, 10);
			} catch (FormatException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.ERROR_PARSING_NUMBER, "Error parsing DataLength field: "+e.Message, identifier, false);
			}
		} else {
			dataLength = -1;
		}
		
        SimpleFieldSet maybePlugparams = fs.Subset(PARAM_PREFIX);
        // subset() will return null if the subset is empty. To make server code more robust, we
        // hand out an empty mock SimpleFieldSet in that case.
        plugparams = maybePlugparams != null ? maybePlugparams : new SimpleFieldSet(true);

        if(fs.JGet("Success") != null) {
            try {
                success = fs.GetBoolean("Success");
            } catch(FSParseException e) {
                throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD,
                    "Success must be a boolean (yes, no, true or false)", identifier, false);
            }
        } else {
            success = null;
        }
        
        if(success != null && success == false) {
            errorCode = fs.JGet("ErrorCode");
            errorMessage = errorCode != null ? fs.JGet("ErrorMessage") : null;
        } else {
            errorCode = errorMessage = null;
        }
	}

	internal override string GetIdentifier() {
		return identifier;
	}

	internal override bool IsGlobal() {
		return false;
	}

	internal override long DataLength() {
		return dataLength;
	}

	public override SimpleFieldSet GetFieldSet() {
		return null;
	}

	public override string GetName() {
		return NAME;
	}

    protected internal virtual FCPPluginMessage ConstructFCPPluginMessage() {
        return FCPPluginMessage.ConstructRawMessage(null, identifier, plugparams, this.bucket,
            success, errorCode, errorMessage);
    }

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
        // There are 2 code paths for deploying plugin messages:
        // 1. The new interface FCPPluginConnection. This is only available if the plugin implements
        //    the new interface FredPluginFCPMessageHandler.ServerSideFCPMessageHandler
        // 2. The old class PluginTalker. This is available if the plugin implements the old
        //    interface FredPluginFCP.
        // We first try code path 1 by doing FCPConnectionHandler.getFCPPluginConnection(): That
        // function will only yield a result if the new interface is implemented.
        // If that fails, we try the old code path of PluginTalker, which will fail if the plugin
        // also does not implement the old interface and thus is no FCP server at all.
        // If both fail, we finally send a MessageInvalidException.
        
        IFCPPluginConnection serverConnection = null;
        
        try {
            serverConnection = handler.GetFCPPluginConnection(pluginname);
        } catch (PluginNotFoundException e1) {
            // Do not send an error yet: Allow plugins which only implement the old interface to
            // keep working.
            // TODO: Once we remove class PluginTalker, we should throw here as we do below.
        }
        
        if(serverConnection != null) {
            FCPPluginMessage message = ConstructFCPPluginMessage();
            
            // Call this here instead of in the above try{} because the above
            // handler.getFCPPluginConnection() might also throw IOException in the future and we
            // don't want to mix that up with the one whose reason is that the plugin does not
            // support the new interface: In the case of send() throwing, it would indicate that the
            // plugin DOES support the new interface but was unloaded meanwhile. So we can exit the
            // function then, we don't have to try the old interface.
            try {
                serverConnection.Send(SendDirection.ToServer, message);
            } catch (IOException e) {
                throw new MessageInvalidException(ProtocolErrorMessage.NO_SUCH_PLUGIN,
                    pluginname + " not found or is not a FCPPlugin", identifier, false);
            }
            return;
        }
        
        // Now follows the legacy code
        
		PluginTalker pt;
		try {
			pt = new PluginTalker(node, handler, pluginname, identifier, handler.HasFullAccess());
		} catch (PluginNotFoundException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.NO_SUCH_PLUGIN, pluginname + " not found or is not a FCPPlugin", identifier, false);
		}
		
		pt.Send(plugparams, this.bucket);

	}

}
