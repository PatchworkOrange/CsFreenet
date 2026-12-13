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
using InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class PutFailedMessage : FCPMessage {
    internal InsertExceptionMode code;
	internal string codeDescription;
	internal string extraDescription;
	internal string shortCodeDescription;
	internal FailureCodeTracker tracker;
	internal FreenetURI expectedURI;
	internal string identifier;
	internal bool global;
	internal bool isFatal;

	public PutFailedMessage(InsertException e, string identifier, bool global) {
		this.code = e.GetMode();
		this.codeDescription = InsertException.GetMessage(code);
		this.shortCodeDescription = InsertException.GetShortMessage(code);
		this.extraDescription = e.extra;
		this.tracker = e.errorCodes;
		this.expectedURI = e.uri;
		this.identifier = identifier;
		this.global = global;
		this.isFatal = InsertException.IsFatal(code);
	}

	/**
	 * Construct from a fieldset. Used in serialization of persistent requests.
	 * Will need to be made more tolerant of syntax errors if is used in an FCP
	 * client library. FIXME.
	 * @param useVerboseFields If true, read in verbose fields (CodeDescription
	 * etc), if false, reconstruct them from the error code.
	 * @throws MalformedURLException 
	 */
	public PutFailedMessage(SimpleFieldSet fs, bool useVerboseFields) {
		identifier = fs.JGet("Identifier");
		if(identifier == null) throw new NullReferenceException();
		global = fs.GetBoolean("Global", false);
		code = InsertExceptionMode.GetByCode(JavaNum.ParseInt(fs.JGet("Code")));
		
		if(useVerboseFields) {
			codeDescription = fs.JGet("CodeDescription");
			isFatal = fs.GetBoolean("Fatal", false);
			shortCodeDescription = fs.JGet("ShortCodeDescription");
		} else {
			codeDescription = InsertException.GetMessage(code);
			isFatal = InsertException.IsFatal(code);
			shortCodeDescription = InsertException.GetShortMessage(code);
		}
		
		extraDescription = fs.JGet("ExtraDescription");
		string euri = fs.JGet("ExpectedURI");
		if(euri != null && !euri.JIsEmpty())
			expectedURI = new FreenetURI(euri);
		else
			expectedURI = null;
		SimpleFieldSet trackerSubset = fs.Subset("Errors");
		if(trackerSubset != null) {
			tracker = new FailureCodeTracker(true, trackerSubset);
		} else {
			tracker = null;
		}
	}

	public override SimpleFieldSet GetFieldSet() {
		return GetFieldSet(true);
	}
	
	public virtual SimpleFieldSet GetFieldSet(bool verbose) {
		SimpleFieldSet fs = new SimpleFieldSet(true);
		if(identifier == null)
			throw new NullReferenceException();
		fs.PutSingle("Identifier", identifier);
		fs.JPut("Global", global);
		fs.JPut("Code", code.code);
		if(verbose)
			fs.PutSingle("CodeDescription", codeDescription);
		if(extraDescription != null)
			fs.PutSingle("ExtraDescription", extraDescription);
		if(tracker != null) {
			fs.Tput("Errors", tracker.ToFieldSet(verbose));
		}
		if(verbose)
			fs.JPut("Fatal", isFatal);
		if(verbose)
			fs.PutSingle("ShortCodeDescription", shortCodeDescription);
		if(expectedURI != null)
			fs.PutSingle("ExpectedURI", expectedURI.ToString());
		return fs;
	}

	public override string GetName() {
		return "PutFailed";
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node)
			{
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "PutFailed goes from server to client not the other way around", identifier, global);
	}

	public virtual string GetShortFailedMessage() {
		return shortCodeDescription;
	}

	public virtual string GetLongFailedMessage() {
		if(extraDescription != null)
			return shortCodeDescription + ": " + extraDescription;
		else
			return shortCodeDescription;
	}

}
