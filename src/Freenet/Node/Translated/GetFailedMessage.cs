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
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class GetFailedMessage : FCPMessage {
    internal FetchExceptionMode code;
	internal string extraDescription;
	internal FailureCodeTracker tracker;
	internal bool isFatal;
	internal string identifier;
	internal bool global;
	internal long expectedDataLength;
	internal string expectedMimeType;
	internal bool finalizedExpected;
	internal FreenetURI redirectURI;
	       
        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(GetFailedMessage));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	public GetFailedMessage(FetchException e, string identifier, bool global) {
		if(logMINOR)
			Logger.Minor(this, "Creating get failed from "+e+" for "+identifier, e);
		this.tracker = e.errorCodes;
		this.code = e.mode;
		this.extraDescription = e.extraMessage;
		this.isFatal = e.IsFatal();
		this.identifier = identifier;
		this.global = global;
		this.expectedDataLength = e.expectedSize;
		this.expectedMimeType = e.GetExpectedMimeType();
		this.finalizedExpected = e.FinalizedSize();
		this.redirectURI = e.newURI;
	}

	/**
	 * Construct from a fieldset. Used in serialization of persistent requests.
	 * Will need to be made more tolerant of syntax errors if is used in an FCP
	 * client library. FIXME.
	 * @param useVerboseFields If true, read in verbose fields (CodeDescription
	 * etc), if false, reconstruct them from the error code.
	 */
	public GetFailedMessage(SimpleFieldSet fs, bool useVerboseFields) {
		identifier = fs.JGet("Identifier");
		if(identifier == null) throw new NullReferenceException();
		code = FetchExceptionMode.GetByCode(JavaNum.ParseInt(fs.JGet("Code")));
		
		if(useVerboseFields) {
			isFatal = fs.GetBoolean("Fatal", false);
		} else {
			isFatal = FetchException.IsFatal(code);
		}
		
		extraDescription = fs.JGet("ExtraDescription");
		SimpleFieldSet trackerSubset = fs.Subset("Errors");
		if(trackerSubset != null) {
			tracker = new FailureCodeTracker(true, trackerSubset);
		} else {
			tracker = null;
		}
		expectedMimeType = fs.JGet("ExpectedMimeType");
		finalizedExpected = fs.GetBoolean("FinalizedExpected", false);
		string s = fs.JGet("ExpectedDataLength");
		if(s != null) {
			expectedDataLength = JavaNum.ParseLong(s);
		} else
			expectedDataLength = -1;
		s = fs.JGet("RedirectURI");
		if(s != null)
			this.redirectURI = new FreenetURI(s);
		else
			this.redirectURI = null;
		this.global = fs.GetBoolean("Global", false);
	}
	
	protected internal GetFailedMessage() {
	    // For serialization.
	    code = null;
	    extraDescription = null;
	    tracker = null;
	    isFatal = false;
	    identifier = null;
	    global = false;
	    expectedDataLength = 0;
	    expectedMimeType = null;
	    finalizedExpected = false;
	    redirectURI = null;
	}

    public override SimpleFieldSet GetFieldSet() {
		return GetFieldSet(true);
	}
	
	/**
	 * Write to a SimpleFieldSet for storage or transmission.
	 * @param verbose If true, include fields which derive directly from static
	 * stuff on InsertException (and therefore can be omitted if talking to self
	 * or another node).
	 */
	public virtual SimpleFieldSet GetFieldSet(bool verbose) {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		sfs.JPut("Code", code.code);
		if(verbose)
			sfs.PutSingle("CodeDescription", GetFailedMessageText());
		if(extraDescription != null)
			sfs.PutSingle("ExtraDescription", extraDescription);
		if(verbose)
			sfs.JPut("Fatal", isFatal);
		if(tracker != null) {
			sfs.Tput("Errors", tracker.ToFieldSet(verbose));
		}
		if(verbose)
			sfs.PutSingle("ShortCodeDescription", GetShortFailedMessage());
		sfs.PutSingle("Identifier", identifier);
		sfs.JPut("Global", global);
		if(expectedDataLength > -1) {
			sfs.JPut("ExpectedDataLength", expectedDataLength);
		}
		if(expectedMimeType != null)
			sfs.PutSingle("ExpectedMetadata.ContentType", expectedMimeType);
		if(finalizedExpected)
			sfs.PutSingle("FinalizedExpected", "true");
		if(redirectURI != null)
			sfs.PutSingle("RedirectURI", redirectURI.ToString(false, false));
		return sfs;
	}

	public override string GetName() {
		return "GetFailed";
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "GetFailed goes from server to client not the other way around", identifier, global);
	}
	
	public string GetFailedMessageText() {
	    return FetchException.GetMessage(code);
	}

	public virtual string GetShortFailedMessage() {
	    return FetchException.GetShortMessage(code);
	}
	
	public virtual string GetLongFailedMessage() {
		if(extraDescription != null)
			return GetFailedMessageText() + ": " + extraDescription;
		else
			return GetFailedMessageText();
	}
	
	internal const int VERSION = 1;

    public virtual void WriteTo(DataOutputStream dos) {
        dos.WriteInt(VERSION);
        // Do not write anything redundant.
        dos.WriteInt(code.code);
        WritePossiblyNull(extraDescription, dos);
        dos.WriteBoolean(finalizedExpected);
        WritePossiblyNull(redirectURI == null ? null : redirectURI.ToString(), dos);
    }
    
    public GetFailedMessage(DataInputStream dis, RequestIdentifier reqID,
            long expectedSize, string expectedType) {
        int version = dis.ReadInt();
        if(version != VERSION) throw new StorageFormatException("Bad version in GetFailedMessage");
        int x = dis.ReadInt();
        try {
            code = FetchExceptionMode.GetByCode(x);
        } catch (ArgumentException e) {
            throw new StorageFormatException("Bad error code");
        }
        this.isFatal = FetchException.IsFatal(code);
        this.extraDescription = ReadPossiblyNull(dis);
        this.finalizedExpected = dis.ReadBoolean();
        string s = ReadPossiblyNull(dis);
        if(s != null) {
            try {
                redirectURI = new FreenetURI(s);
            } catch (MalformedURLException e) {
                throw new StorageFormatException("Bad redirect URI in GetFailedMessage: "+e);
            }
        } else {
            redirectURI = null;
        }
        this.global = reqID.globalQueue;
        this.identifier = reqID.identifier;
        this.tracker = null; // Don't save that level of detail.
        this.expectedDataLength = expectedSize;
        this.expectedMimeType = expectedType;
        
    }

    private string ReadPossiblyNull(DataInputStream dis) {
        if(dis.ReadBoolean()) {
            return dis.ReadUTF();
        } else {
            return null;
        }
    }

    private void WritePossiblyNull(string s, DataOutputStream dos) {
        if(s != null) {
            dos.WriteBoolean(true);
            dos.WriteUTF(s);
        } else {
            dos.WriteBoolean(false);
        }
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
