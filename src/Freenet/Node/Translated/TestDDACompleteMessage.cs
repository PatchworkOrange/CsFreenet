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
using DDACheckJob = Freenet.Clients.Fcp.FCPConnectionHandler.DDACheckJob;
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
 * client -> node: DDARequest { WantRead=true, WantWrite=true, Dir=/tmp/blah }
 * node -> client: DDAReply { Dir=/tmp/blah, ReadFilename=random1, WriteFilename=random2, ContentToWrite=random3 }
 * client -> node: DDAResponse { Dir=/tmp/blah, ReadContent=blah }
 * node -> client: DDAComplete { Dir=/tmp/blah, ReadAllowed=true, WriteAllowed=true }
 * 
 * @author Florent Daigni&egrave;re &lt;nextgens@freenetproject.org&gt;
 *
 */
public partial class TestDDACompleteMessage : FCPMessage {
	public const string name = "TestDDAComplete";
	public const string READ_ALLOWED = "ReadDirectoryAllowed";
	public const string WRITE_ALLOWED = "WriteDirectoryAllowed";

	internal DDACheckJob checkJob;
	internal string readContentFromClient;
	private readonly FCPConnectionHandler handler;
	
	public TestDDACompleteMessage(FCPConnectionHandler handler, DDACheckJob job, string readContent) {
		this.checkJob = job;
		this.readContentFromClient = readContent;
		this.handler = handler;
	}

	public override SimpleFieldSet GetFieldSet() {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		
		sfs.PutSingle(TestDDARequestMessage.DIRECTORY, checkJob.directory.ToString());
		
		bool isReadAllowed = false; 
		bool isWriteAllowed = false;
		
		if(checkJob.readFilename != null) {
			isReadAllowed = (readContentFromClient != null) &&  (checkJob.readContent.JEquals(readContentFromClient));
			// cleanup in any case : we created it!... let's hope the client will do the same on its side.
			checkJob.readFilename.JDelete();
			sfs.PutSingle(READ_ALLOWED, JavaString.ValueOf(isReadAllowed));
		}
		
		if(checkJob.writeFilename != null) {
			FileInfo maybeWrittenFile = checkJob.writeFilename;
			if (maybeWrittenFile.JExists() && maybeWrittenFile.IsFile() && maybeWrittenFile.CanRead()) {
				try {
				    string existingContent = FileUtil.ReadUTF(maybeWrittenFile).ToString().JTrim();
					isWriteAllowed = checkJob.writeContent.JEquals(existingContent);
				} catch (IOException e) {
					Logger.Error(this, "Caught an IOE trying to read the file (" + maybeWrittenFile + ")! " + e.Message);
				}
			}
			sfs.PutSingle(WRITE_ALLOWED, JavaString.ValueOf(isWriteAllowed));
		}
		
		// FIXME this really shouldn't be a side-effect!
		handler.RegisterTestDDAResult(checkJob.directory.ToString(), isReadAllowed, isWriteAllowed);
		
		return sfs;
	}

	public override string GetName() {
		return name;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, name + " goes from server to client not the other way around", name, false);
	}
}
