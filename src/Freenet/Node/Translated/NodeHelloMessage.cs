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
using Version = Freenet.Node.Version;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;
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
 * NodeHello
 *
 * NodeHello
 * FCPVersion=<protocol version>
 * Node=Fred
 * Version=0.7.0,401
 * EndMessage
 */
public partial class NodeHelloMessage : FCPMessage {
	public const string NAME = "NodeHello";
	
	private readonly string id;
		
	public NodeHelloMessage(string id) {
		this.id = id;
	}
	
	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		// FIXME
		sfs.PutSingle("FCPVersion", "2.0");
		sfs.PutSingle("Node", "Fred");
		sfs.PutSingle("Version", Version.GetVersionString());
		sfs.JPut("Build", Version.BuildNumber());
		sfs.PutSingle("Revision", Version.CvsRevision());
		sfs.JPut("ExtBuild", NodeStarter.extBuildNumber);
		sfs.PutSingle("ExtRevision", NodeStarter.extRevisionNumber);
		sfs.JPut("Testnet", Freenet.Node.Node.IsTestnetEnabled());
		sfs.PutSingle("CompressionCodecs", ICompressor.COMPRESSOR_TYPE.GetHelloCompressorDescriptor());
		sfs.PutSingle("ConnectionIdentifier", id);
		sfs.PutSingle("NodeLanguage", NodeL10n.GetBase().GetSelectedLanguage().ToString());
		return sfs;
	}

	public override string GetName() {
		return NodeHelloMessage.NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "NodeHello goes from server to client not the other way around", null, false);
	}

}
