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
public partial class FCPConnectionInputHandler : IRunnable {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(FCPConnectionInputHandler));
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(FCPConnectionInputHandler));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	internal FCPConnectionHandler handler;

	internal FCPConnectionInputHandler(FCPConnectionHandler handler) {
		this.handler = handler;
	}

	internal virtual void Start() {
		if (handler.GetSocket() == null)
			return;
		handler.GetServer().GetNode().GetExecutor().Execute(this, "FCP input handler for "+handler.GetSocket().GetRemoteSocketAddress());
	}

	public virtual void Run() {
		try {
			RealRun();
		} catch (TooLongException e) {
			Logger.Normal(this, "Caught "+e.Message, e);
		} catch (IOException e) {
			Logger.Normal(this, "Caught "+e, e);
		} catch (Exception t) {
			Logger.Error(this, "Caught "+t, t);
			t.PrintStackTrace();
		}
		handler.Close();
		handler.ClosedInput();
	}

	public virtual void RealRun() {
		Stream @is = new BufferedInputStream(handler.GetSocket().GetInputStream(), 4096);
		LineReadingInputStream lis = new LineReadingInputStream(@is);

		bool firstMessage = true;

		while(true) {
			SimpleFieldSet fs;
			if(WrapperManager.HasShutdownHookBeenTriggered()) {
				FCPMessage msg = new ProtocolErrorMessage(ProtocolErrorMessage.SHUTTING_DOWN,true,"The node is shutting down","Node",false);
				handler.Send(msg);
				Closer.Close(@is);
				return;
			}
			// Read a message
			string messageType = lis.ReadLine(128, 128, true);
			if(messageType == null) {
				Closer.Close(@is);
				return;
			}
			if(messageType.JIsEmpty())
				continue;
			fs = new SimpleFieldSet(lis, 4096, 128, true, true, true);

			// check for valid endmarker
			if (!firstMessage && fs.GetEndMarker() != null && (!fs.GetEndMarker().JStartsWith("End")) && (!"Data".JEquals(fs.GetEndMarker()))) {
				FCPMessage err = new ProtocolErrorMessage(ProtocolErrorMessage.MESSAGE_PARSE_ERROR, false, "Invalid end marker: "+fs.GetEndMarker(), fs.JGet("Identifer"), fs.GetBoolean("Global", false));
				handler.Send(err);
				continue;
			}

			FCPMessage msg_1;
			try {
				if(logDEBUG)
					Logger.Debug(this, "Incoming FCP message:\n"+messageType+'\n'+fs.ToString());
				msg_1 = FCPMessage.Create(messageType, fs, handler.bf, handler.GetServer().GetCore().GetPersistentTempBucketFactory());
				if(msg_1 == null) continue;
			} catch (MessageInvalidException e) {
				if(firstMessage) {
					FCPMessage err = new ProtocolErrorMessage(ProtocolErrorMessage.CLIENT_HELLO_MUST_BE_FIRST_MESSAGE, true, null, null, false);
					handler.Send(err);
					handler.Close();
					Closer.Close(@is);
					return;
				} else {
					FCPMessage err = new ProtocolErrorMessage(e.protocolCode, false, e.Message, e.ident, e.global);
					handler.Send(err);
				}
				continue;
			}
			if(firstMessage && !(msg_1 is ClientHelloMessage)) {
				FCPMessage err = new ProtocolErrorMessage(ProtocolErrorMessage.CLIENT_HELLO_MUST_BE_FIRST_MESSAGE, true, null, null, false);
				handler.Send(err);
				handler.Close();
				Closer.Close(@is);
				return;
			}
			if(msg_1 is BaseDataCarryingMessage) {
				// FIXME tidy up - coalesce with above and below try { } catch (MIE) {}'s?
				try {
					((BaseDataCarryingMessage)msg_1).ReadFrom(lis, handler.bf, handler.GetServer());
				} catch (MessageInvalidException e) {
					FCPMessage err = new ProtocolErrorMessage(e.protocolCode, false, e.Message, e.ident, e.global);
					handler.Send(err);
					continue;
				}
			}
			if((!firstMessage) && (msg_1 is ClientHelloMessage)) {
				FCPMessage err = new ProtocolErrorMessage(ProtocolErrorMessage.NO_LATE_CLIENT_HELLOS, false, null, null, false);
				handler.Send(err);
				continue;
			}
			try {
				if(logDEBUG)
					Logger.Debug(this, "Parsed message: "+msg_1+" for "+handler);
				msg_1.Run(handler, handler.GetServer().GetNode());
			} catch (MessageInvalidException e) {
				FCPMessage err = new ProtocolErrorMessage(e.protocolCode, false, e.Message, e.ident, e.global);
				handler.Send(err);
				continue;
			}
			firstMessage = false;
			if(handler.IsClosed()) {
				Closer.Close(@is);
				return;
			}
		}
	}


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate() {
			}
		
	}
}
