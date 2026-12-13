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
using FRIEND_TRUST = Freenet.Node.DarknetPeerNode.FRIEND_TRUST;
using FRIEND_VISIBILITY = Freenet.Node.DarknetPeerNode.FRIEND_VISIBILITY;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Fcp;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class AddPeer : FCPMessage {

	public const string NAME = "AddPeer";
	
	internal SimpleFieldSet fs;
	internal string identifier;
	internal FRIEND_TRUST trust;
	internal FRIEND_VISIBILITY visibility;
	
	public AddPeer(SimpleFieldSet fs) {
		this.fs = fs;
		this.identifier = fs.JGet("Identifier");
		fs.RemoveValue("Identifier");
		try {
			this.trust = FRIEND_TRUST.ValueOf(fs.JGet("Trust"));
			fs.RemoveValue("Trust");
		} catch (NullReferenceException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "AddPeer requires Trust", identifier, false);
		} catch (ArgumentException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid Trust value on AddPeer", identifier, false);
		}
		try {
			this.visibility = FRIEND_VISIBILITY.ValueOf(fs.JGet("Visibility"));
			fs.RemoveValue("Visibility");
		} catch (NullReferenceException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.MISSING_FIELD, "AddPeer requires Visibility", identifier, false);
		} catch (ArgumentException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_FIELD, "Invalid Visibility value on AddPeer", identifier, false);
		}
	}

	public override SimpleFieldSet GetFieldSet() {
		return new SimpleFieldSet(true);
	}

	public override string GetName() {
		return NAME;
	}
	
	public static StringBuilder GetReferenceFromURL(URL url) {
		StringBuilder @ref = new StringBuilder(1024);
		Stream @is = null;
		try {
			URLConnection uc = url.OpenConnection();
			@is = uc.GetInputStream();
			TextReader @in = JavaIO.Reader(JavaCharsets.NewReader(@is, MediaType.GetCharsetRobustOrUTF(uc.GetContentType())));
			string line;
			while ((line = @in.ReadLine()) != null) {
				@ref.Append( line ).Append('\n');
			}
			return @ref;
		} finally {
			Closer.Close(@is);
		}
	}

	public static StringBuilder GetReferenceFromFreenetURI(FreenetURI url, IHighLevelSimpleClient client)
			{
		StringBuilder @ref = new StringBuilder(1024); // the 1024 is the initial capacity
		Stream @is = null;
		try {
			@is = client.Fetch(url, 31000).AsBucket().GetInputStream(); // limit to 31k, which should suffice even if we add many more ipv6 addresses
			TextReader @in = JavaCharsets.NewReader(@is, MediaType.GetCharsetRobustOrUTF("text/plain"));
			string line;
			while ((line = @in.ReadLine()) != null) {
				@ref.Append( line ).Append('\n');
			}
			return @ref;
		} finally {
			Closer.Close(@is);
		}
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		if(!handler.HasFullAccess()) {
			throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "AddPeer requires full access", identifier, false);
		}
		string urlString = fs.JGet("URL");
		string fileString = fs.JGet("File");
		StringBuilder @ref = null;
		TextReader @in;
		if(urlString != null) {
			try {
				try {
					FreenetURI refUri = new FreenetURI(urlString);
					IHighLevelSimpleClient client = node.GetClientCore().MakeClient(
							RequestStarter.IMMEDIATE_SPLITFILE_PRIORITY_CLASS,
							true,
							true);
					@ref = AddPeer.GetReferenceFromFreenetURI(refUri, client);
				} catch (Exception e) when (e is MalformedURLException || e is FetchException) {
					Logger.Warning(this, "Url cannot be used as Freenet URI, trying to fetch as URL: " + urlString);
					URL url = new URL(urlString);
					@ref = AddPeer.GetReferenceFromURL(url);
				}
			} catch (MalformedURLException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.URL_PARSE_ERROR, "Error parsing ref URL <"+urlString+">: "+e.Message, identifier, false);
			} catch (IOException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.URL_PARSE_ERROR, "IO error while retrieving ref URL <"+urlString+">: "+e.Message, identifier, false);
			}
			@ref = new StringBuilder(@ref.ToString().JTrim());
			if(@ref.ToString().JIsEmpty()) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref from URL <"+urlString+ '>', identifier, false);
			}
			try {
				fs = new SimpleFieldSet(@ref.ToString(), false, true, true);
			} catch (IOException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref from URL <"+urlString+">: "+e.Message, identifier, false);
			}
		} else if(fileString != null) {
			FileInfo f = new FileInfo(fileString);
			if(!f.IsFile()) {
				throw new MessageInvalidException(ProtocolErrorMessage.NOT_A_FILE_ERROR, "The given ref file path <"+fileString+"> is not a file", identifier, false);
			}
			try {
				@in = JavaCharsets.NewReader(JavaIO.OpenRead(f), Encoding.UTF8);
				@ref = new StringBuilder(1024);
				string line;
				while((line = @in.ReadLine()) != null) {
					line = line.JTrim();
					@ref.Append( line ).Append('\n');
				}
				@in.Close();
			} catch (FileNotFoundException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.FILE_NOT_FOUND, "File not found when retrieving ref file <"+fileString+">: "+e.Message, identifier, false);
			} catch (IOException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.FILE_PARSE_ERROR, "IO error while retrieving ref file <"+fileString+">: "+e.Message, identifier, false);
			}
			@ref = new StringBuilder(@ref.ToString().JTrim());
			if(@ref.ToString().JIsEmpty()) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref from file <"+fileString+ '>', identifier, false);
			}
			try {
				fs = new SimpleFieldSet(@ref.ToString(), false, true, true);
			} catch (IOException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref from file <"+fileString+">: "+e.Message, identifier, false);
			}
		}
		fs.SetEndMarker( "End" );
		PeerNode pn;
		bool isOpennetRef = fs.GetBoolean("opennet", false);
		if(isOpennetRef) {
			try {
				pn = node.CreateNewOpennetNode(fs);
			} catch (FSParseException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref: "+e.Message, identifier, false);
			} catch (OpennetDisabledException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.OPENNET_DISABLED, "Error adding ref: "+e.Message, identifier, false);
			} catch (PeerParseException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref: "+e.Message, identifier, false);
			} catch (ReferenceSignatureVerificationException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_SIGNATURE_INVALID, "Error adding ref: "+e.Message, identifier, false);
			} catch (PeerTooOldException e) {
                throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref: "+e.Message, identifier, false);
            }
			if(JavaArrays.Equals(pn.peerECDSAPubKeyHash, node.GetOpennetPubKeyHash()))
				throw new MessageInvalidException(ProtocolErrorMessage.CANNOT_PEER_WITH_SELF, "Node cannot peer with itself", identifier, false);
			if(!node.AddPeerConnection(pn)) {
				throw new MessageInvalidException(ProtocolErrorMessage.DUPLICATE_PEER_REF, "Node already has a peer with that identity", identifier, false);
			}
			Console.WriteLine("Added opennet peer: "+pn);
		} else {
			try {
				pn = node.CreateNewDarknetNode(fs, trust, visibility);
			} catch (FSParseException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref: "+e.Message, identifier, false);
			} catch (PeerParseException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref: "+e.Message, identifier, false);
			} catch (ReferenceSignatureVerificationException e) {
				throw new MessageInvalidException(ProtocolErrorMessage.REF_SIGNATURE_INVALID, "Error adding ref: "+e.Message, identifier, false);
			} catch (PeerTooOldException e) {
                throw new MessageInvalidException(ProtocolErrorMessage.REF_PARSE_ERROR, "Error parsing ref: "+e.Message, identifier, false);
            }
			if(JavaArrays.Equals(pn.peerECDSAPubKeyHash, node.GetDarknetPubKeyHash()))
				throw new MessageInvalidException(ProtocolErrorMessage.CANNOT_PEER_WITH_SELF, "Node cannot peer with itself", identifier, false);
			if(!node.AddPeerConnection(pn)) {
				throw new MessageInvalidException(ProtocolErrorMessage.DUPLICATE_PEER_REF, "Node already has a peer with that identity", identifier, false);
			}
			Console.WriteLine("Added darknet peer: "+pn);
		}
		handler.Send(new PeerMessage(pn, true, true, identifier));
	}

}
