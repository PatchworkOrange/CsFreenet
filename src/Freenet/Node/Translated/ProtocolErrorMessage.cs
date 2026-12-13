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
 * ProtocolError (some problem parsing the other side's FCP messages, or other
 * problem not related to Freenet)
 * 
 * ProtocolError
 * Code=1
 * CodeDescription=ClientHello must be first message
 * ExtraDescription=Duh
 * Fatal=false // means the connection stays open
 * [Identifier=<ident> if we managed to parse one]
 * EndMessage
 */
public partial class ProtocolErrorMessage : FCPMessage {
    internal const int CLIENT_HELLO_MUST_BE_FIRST_MESSAGE = 1;
	internal const int NO_LATE_CLIENT_HELLOS = 2;
	internal const int MESSAGE_PARSE_ERROR = 3;
	internal const int FREENET_URI_PARSE_ERROR = 4;
	internal const int MISSING_FIELD = 5;
	internal const int ERROR_PARSING_NUMBER = 6;
	public const int INVALID_MESSAGE = 7;
	internal const int INVALID_FIELD = 8;
	internal const int FILE_NOT_FOUND = 9;
	internal const int DISK_TARGET_EXISTS = 10;
	//static final int FILENAME_AND_TEMP_FILENAME_MUST_BE_IN_SAME_DIR = 11;
	internal const int COULD_NOT_CREATE_FILE = 12;
	internal const int COULD_NOT_WRITE_FILE = 13;
	internal const int COULD_NOT_RENAME_FILE = 14;
	internal const int NO_SUCH_IDENTIFIER = 15;
	internal const int NOT_SUPPORTED = 16;
	internal const int INTERNAL_ERROR = 17;
	internal const int SHUTTING_DOWN = 18;
	internal const int NO_SUCH_NODE_IDENTIFIER = 19;  // Unused
	internal const int URL_PARSE_ERROR = 20;
	internal const int REF_PARSE_ERROR = 21;
	internal const int FILE_PARSE_ERROR = 22;
	internal const int NOT_A_FILE_ERROR = 23;
	internal const int ACCESS_DENIED = 24;
	internal const int DIRECT_DISK_ACCESS_DENIED = 25;
	internal const int COULD_NOT_READ_FILE = 26;
	internal const int REF_SIGNATURE_INVALID = 27;
	internal const int CANNOT_PEER_WITH_SELF = 28;
	internal const int DUPLICATE_PEER_REF = 29;
	internal const int OPENNET_DISABLED = 30;
	internal const int DARKNET_ONLY = 31;
	internal const int NO_SUCH_PLUGIN = 32;
	internal const int PERSISTENCE_DISABLED = 33;
	internal const int TOO_MANY_FILES_IN_INSERT = 34;
	internal const int BAD_MIME_TYPE = 35;
	internal const int WRONG_RETURN_TYPE = 36;
	internal const int IO_ERROR = 37;
	internal const int PLUGINS_DISABLED = 38;
	
	internal int code;
	internal string extra;
	internal bool fatal;
	internal string ident;
	internal bool global;
	
	private string CodeDescription() {
		// FIXME l10n?
		switch(code) {
		case CLIENT_HELLO_MUST_BE_FIRST_MESSAGE:
			return "ClientHello must be first message";
		case NO_LATE_CLIENT_HELLOS:
			return "No late ClientHello's accepted";
		case MESSAGE_PARSE_ERROR:
			return "Unknown message parsing error";
		case FREENET_URI_PARSE_ERROR:
			return "Error parsing freenet URI";
		case MISSING_FIELD:
			return "Missing field";
		case ERROR_PARSING_NUMBER:
			return "Error parsing a numeric field";
		case INVALID_MESSAGE:
			return "Don't know what to do with message";
		case INVALID_FIELD:
			return "Invalid field value";
		case FILE_NOT_FOUND:
			return "File not found, not a file or not readable";
		case DISK_TARGET_EXISTS:
			return "Disk target exists, refusing to overwrite for security reasons";
		case COULD_NOT_CREATE_FILE:
			return "Could not create file";
		case COULD_NOT_WRITE_FILE:
			return "Could not write file";
		case COULD_NOT_RENAME_FILE:
			return "Could not rename file";
		case NO_SUCH_IDENTIFIER:
			return "No such identifier";
		case NOT_SUPPORTED:
			return "Not supported";
		case INTERNAL_ERROR:
			return "Internal error";
		case SHUTTING_DOWN:
			return "Shutting down";
		case NO_SUCH_NODE_IDENTIFIER:  // Unused
			return "No such nodeIdentifier";
		case URL_PARSE_ERROR:
			return "Error parsing URL";
		case REF_PARSE_ERROR:
			return "Reference could not be parsed";
		case FILE_PARSE_ERROR:
			return "File could not be read";
		case NOT_A_FILE_ERROR:
			return "Filepath is not a file";
		case ACCESS_DENIED:
			return "Access denied";
		case DIRECT_DISK_ACCESS_DENIED:
			return "Direct Disk Access operation denied: did you send a FileHash field ? Did you use TestDDA?";
		case COULD_NOT_READ_FILE:
			return "Could not read file";
		case REF_SIGNATURE_INVALID:
			return "Reference signature failed to verify";
		case CANNOT_PEER_WITH_SELF:
			return "Node cannot peer with itself";
		case DUPLICATE_PEER_REF:
			return "Node already has a peer with that ref";
		case OPENNET_DISABLED:
			return "Opennet is currently disabled in the node's configuration";
		case DARKNET_ONLY:
			return "Operation only available on a darknet peer";
		case NO_SUCH_PLUGIN:
			return "No such plugin";
		case TOO_MANY_FILES_IN_INSERT:
			return "Too many files in a single folder on a freesite insert";
		case BAD_MIME_TYPE:
			return "Bad MIME type";
		case WRONG_RETURN_TYPE:
		    return "Not supported for that return type";
		case IO_ERROR:
		    return "Disk I/O error";
		case PERSISTENCE_DISABLED:
		    return "Persistence disabled (e.g. encrypted queue waiting for password?)";
		default:
			Logger.Error(this, "Unknown error code: "+code, new Exception("debug"));
		return "(Unknown)";
		}
	}

	public ProtocolErrorMessage(int code, bool fatal, string extra, string ident, bool global) {
		this.code = code;
		this.extra = extra;
		this.fatal = fatal;
		this.ident = ident;
		this.global = global;
	}

	public ProtocolErrorMessage(SimpleFieldSet fs) {
		ident = fs.JGet("Identifier");
		code = JavaNum.ParseInt(fs.JGet("Code"));
		extra = fs.JGet("ExtraDescription");
		fatal = fs.GetBoolean("Fatal", false);
		global = fs.GetBoolean("Global", false);
	}
	
	protected internal ProtocolErrorMessage() {
	    // For serialization.
	    code = 0;
	    extra = null;
	    fatal = false;
	    ident = null;
	    global = false;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		if(ident != null)
			sfs.PutSingle("Identifier", ident);
		sfs.JPut("Code", code);
		sfs.PutSingle("CodeDescription", CodeDescription());
		if(extra != null)
			sfs.PutSingle("ExtraDescription", extra);
		sfs.JPut("Fatal", fatal);
		sfs.JPut("Global", global);
		return sfs;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		Logger.Error(this, "Client reported protocol error");
	}

	public override string GetName() {
		return "ProtocolError";
	}

	public override string ToString() {
		return base.ToString()+":"+code+":"+extra+":"+fatal+":"+ident+":"+global;
	}

}
