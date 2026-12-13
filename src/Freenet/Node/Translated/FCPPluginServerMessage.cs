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
 * This class produces the network format for a FCP message which is send from a FCP server
 * plugin to a FCP client.<br>
 * It is the inverse of {@link FCPPluginClientMessage} which parses the on-network format of client
 * to server messages.<br><br>
 * 
 * There is a similar class {@link FCPPluginMessage} which serves as a container of FCP plugin
 * messages which are produced and consumed by the actual server and client plugin implementations.
 * Consider this class here as an internal representation of FCP plugin messages used solely
 * for encoding server-to-client messages, while the other one is the external representation used
 * for both server and client messages.
 * 
 * ATTENTION: The on-network name of this message is different: It is {@value #NAME}. The class
 * previously had the same name but it was decided to rename it: Previously, it was only allowed
 * for the server to send messages to the client as a direct <i>reply</i> to a message. Nowadays,
 * the server can send messages to the client any time he wants, even if there hasn't been a client
 * message for a long time. So the class was renamed to FCPPluginServerMessage to prevent the
 * misconception that it would be reply only, and also to make the name symmetrical to class
 * {@link FCPPluginClientMessage}. To stay backward compatible, it was decided to keep the raw
 * network message name as is. <br>
 * TODO: Would it technically be possible to add a second name to the on-network data so we
 * can get rid of the old name after a transition period?<br><br>
 * 
 * @link FCPPluginConnection
 *     FCPPluginConnection gives an overview of how plugin messaging works in general.
 * @link FCPPluginConnectionImpl
 *     FCPPluginConnectionImpl gives an overview of the internal code paths which messages take.
 * @author
 *     saces
 * @author
 *     xor (xor@freenetproject.org)
 */
public partial class FCPPluginServerMessage : DataCarryingMessage {
	
    /**
     * On-network format name of the message.
     * 
     * ATTENTION: This one is different to the class name. For an explanation, see the class-level
     * JavaDoc {@link FCPPluginServerMessage}.
     */
	private const string NAME = "FCPPluginReply";
	
    public const string PARAM_PREFIX = "Replies";

    /** @see FCPPluginMessage#data */
	private readonly long dataLength;

	/** @see PluginManager#getPluginFCPServer(String) */
	private readonly string plugname;

    /** @see FCPPluginMessage#identifier */
	private readonly string identifier;

    /** @see FCPPluginMessage#params */
	private readonly SimpleFieldSet plugparams;

    /** @see FCPPluginMessage#success */
    private readonly bool? success;

    /** @see FCPPluginMessage#errorCode */
    private readonly string errorCode;

    /** @see FCPPluginMessage#errorMessage */
    private readonly string errorMessage;

    /**
     * @deprecated
     *     Use {@link #FCPPluginServerMessage(String, String, SimpleFieldSet, Bucket, Boolean,
     *     String, String)}.<br><br>
     * 
     *     <b>ATTENTION:</b> Upon removal of this constructor, you should remove the backend
     *     constructor so the only remaining constructor is the one which consumes a
     *     {@link FCPPluginMessage}. Then you should remove all the member variables from this class
     *     which duplicate the members of that class, and instead store a reference to an object of
     *     the other class.
     */
    public FCPPluginServerMessage(string pluginname, string identifier2, SimpleFieldSet fs,
            IBucket bucket2) : this(pluginname, identifier2, fs, bucket2, null, null, null) {
    }

    /**
     * @param pluginname
     *     The class name of the plugin which is sending the message.<br>
     *     Must not be null.<br>
     *     See {@link PluginManager#getPluginInfoByClassName(String)}.
     */
    public FCPPluginServerMessage(string pluginname, FCPPluginMessage message) : this(pluginname, message.identifier, message.@params, message.data, message.success,
            message.errorCode, message.errorMessage) {
        
        ; // Assert(pluginname != null)
    }

    /**
     * The parameters match the member variables of {@link FCPPluginMessage}, and thus their JavaDoc
     * applies.
     */
    public FCPPluginServerMessage(string pluginname, string identifier2, SimpleFieldSet fs,
            IBucket bucket2, bool? success, string errorCode, string errorMessage) {
        
        bucket = bucket2;
        if (bucket == null)
            dataLength = -1;
        else {
            bucket.SetReadOnly();
            dataLength = bucket.Size();
        }
        plugname = pluginname;
        identifier = identifier2;
        plugparams = fs;
        this.success = success;
        this.errorCode = errorCode;
        this.errorMessage = errorMessage;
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
	
	internal override string GetEndString() {
		if (DataLength() > 0)
			return "Data";
		else
			return "EndMessage";
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		sfs.PutSingle("PluginName", plugname);
		sfs.PutSingle("Identifier", identifier);
		if (DataLength() > 0)
			sfs.JPut("DataLength", DataLength());

        // The sfs.put() would throw IllegalArgumentException if plugparams.isEmpty() == true.
        if(plugparams != null && !plugparams.JIsEmpty()) {
            sfs.JPut(PARAM_PREFIX, plugparams);
        }

        if(success != null) {
            sfs.JPut("Success", success.Value);
            
            if(!success.Value && errorCode != null) {
                sfs.PutSingle("ErrorCode", errorCode);
                
                if(errorMessage != null) {
                    sfs.PutSingle("ErrorMessage", errorMessage);
                }
            }
        }
		return sfs;
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, NAME + " goes from server to client not the other way around", null, false);
	}

}
