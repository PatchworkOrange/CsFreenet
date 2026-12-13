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

public abstract partial class FCPMessage {
	/*
	 * Fields used by FCP messages. These are in TitleCaps by convention.
	 */
	public const string BUILD = "Build";
	public const string CODE = "Code";
	public const string HTL = "HopsToLive";
	public const string IDENTIFIER = "Identifier";
	public const string LINK_LENGTHS = "LinkLengths";
	public const string LOCAL = "Local";
	public const string LOCATION = "Location";
	public const string OUTPUT_BANDWIDTH = "OutputBandwidth";
	public const string PROBE_IDENTIFIER = "ProbeIdentifier";
	public const string STORE_SIZE = "StoreSize";
	public const string TYPE = "Type";
	public const string UPTIME_PERCENT = "UptimePercent";
	public const string BULK_CHK_REQUEST_REJECTS = "Rejects.Bulk.Request.CHK";
	public const string BULK_SSK_REQUEST_REJECTS = "Rejects.Bulk.Request.SSK";
	public const string BULK_CHK_INSERT_REJECTS = "Rejects.Bulk.Insert.CHK";
	public const string BULK_SSK_INSERT_REJECTS = "Rejects.Bulk.Insert.SSK";
	public const string OUTPUT_BANDWIDTH_CLASS = "OutputBandwidthClass";
	public const string OVERALL_BULK_OUTPUT_CAPACITY_USAGE = "OverallBulkOutputCapacityUsage";
	

        private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(FCPMessage));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	public virtual void Send(Stream os) {
		SimpleFieldSet sfs = GetFieldSet();
		if(sfs == null) {
			Logger.Warning(this, "Not sending message "+this);
			return;
		}
		sfs.SetEndMarker(GetEndString());
		string msg = sfs.ToString();
		os.Write((GetName()+ '\n').JGetBytesUtf8());
		os.Write(msg.JGetBytesUtf8());
		if(logDEBUG) {
			Logger.Debug(this, "Outgoing FCP message:\n"+GetName()+'\n'+sfs.ToString());
			Logger.Debug(this, "Being handled by "+this);
		}
	}

	internal virtual string GetEndString() {
		return "EndMessage";
	}
	
	public abstract SimpleFieldSet GetFieldSet();

	public abstract string GetName();
	
	/**
	 * Create a message from a SimpleFieldSet, and the message's name, if possible. 
	 */
	public static FCPMessage Create(string name, SimpleFieldSet fs, IBucketFactory bfTemp, PersistentTempBucketFactory bfPersistent) {
		if(name.JEquals(AddPeer.NAME))
			return new AddPeer(fs);
		if(name.JEquals(ClientGetMessage.NAME))
			return new ClientGetMessage(fs);
		if(name.JEquals(ClientHelloMessage.NAME))
			return new ClientHelloMessage(fs);
		if(name.JEquals(ClientPutComplexDirMessage.NAME))
			return new ClientPutComplexDirMessage(fs, bfTemp, bfPersistent);
		if(name.JEquals(ClientPutDiskDirMessage.NAME))
			return new ClientPutDiskDirMessage(fs);
		if(name.JEquals(ClientPutMessage.NAME))
			return new ClientPutMessage(fs);
		if(name.JEquals(SendBookmarkMessage.NAME))
			return new SendBookmarkMessage(fs);
		if(name.JEquals(SendURIMessage.NAME))
			return new SendURIMessage(fs);
		if(name.JEquals(SendTextMessage.NAME))
			return new SendTextMessage(fs);
		if(name.JEquals(DisconnectMessage.NAME))
			return new DisconnectMessage(fs);
		if(name.JEquals(FCPPluginClientMessage.NAME))
			return new FCPPluginClientMessage(fs);
		if(name.JEquals(GenerateSSKMessage.NAME))
			return new GenerateSSKMessage(fs);
		if(name.JEquals(GetConfig.NAME))
			return new GetConfig(fs);
		if(name.JEquals(GetNode.NAME))
			return new GetNode(fs);
		if(name.JEquals(GetPluginInfo.NAME))
			return new GetPluginInfo(fs);
		if(name.JEquals(GetRequestStatusMessage.NAME))
			return new GetRequestStatusMessage(fs);
		if(name.JEquals(ListPeerMessage.NAME))
			return new ListPeerMessage(fs);
		if(name.JEquals(ListPeersMessage.NAME))
			return new ListPeersMessage(fs);
		if(name.JEquals(ListPeerNotesMessage.NAME))
			return new ListPeerNotesMessage(fs);
		if(name.JEquals(ListPersistentRequestsMessage.NAME))
			return new ListPersistentRequestsMessage(fs);
		if(name.JEquals(LoadPlugin.NAME))
			return new LoadPlugin(fs);
		if(name.JEquals(ModifyConfig.NAME))
			return new ModifyConfig(fs);
		if(name.JEquals(ModifyPeer.NAME))
			return new ModifyPeer(fs);
		if(name.JEquals(ModifyPeerNote.NAME))
			return new ModifyPeerNote(fs);
		if(name.JEquals(ModifyPersistentRequest.NAME))
			return new ModifyPersistentRequest(fs);
		if(name.JEquals(ReloadPlugin.NAME))
			return new ReloadPlugin(fs);
		if(name.JEquals(RemovePeer.NAME))
			return new RemovePeer(fs);
		if(name.JEquals(RemovePersistentRequest.NAME)
				|| name.JEquals(RemovePersistentRequest.ALT_NAME))
			return new RemovePersistentRequest(fs);
		if(name.JEquals(RemovePlugin.NAME))
			return new RemovePlugin(fs);
		if(name.JEquals(ShutdownMessage.NAME))
			return new ShutdownMessage();
		if(name.JEquals(WatchFeedsMessage.NAME))
			return new WatchFeedsMessage(fs);
		if(name.JEquals(SubscribeUSKMessage.NAME))
			return new SubscribeUSKMessage(fs);
		if(name.JEquals(WatchFeedsMessage.NAME))
			return new WatchFeedsMessage(fs);
		if(name.JEquals(UnsubscribeUSKMessage.NAME))
			return new UnsubscribeUSKMessage(fs);
		if(name.JEquals(TestDDARequestMessage.NAME))
			return new TestDDARequestMessage(fs);
		if(name.JEquals(TestDDAResponseMessage.NAME))
			return new TestDDAResponseMessage(fs);
		if(name.JEquals(WatchGlobal.NAME))
			return new WatchGlobal(fs);
		if(name.JEquals(ProbeRequest.NAME)) return new ProbeRequest(fs);
		if(name.JEquals(FilterMessage.NAME))
			return new FilterMessage(fs, bfTemp);
		if(name.JEquals("Void"))
			return null;

		throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "Unknown message name "+name, null, false);
	}
	
	/**
	 * Create a message from a SimpleFieldSet, and the message's name, if possible. 
	 * Useful for FCPClients
	 */
	public static FCPMessage Create(string name, SimpleFieldSet fs) {
		return FCPMessage.Create(name, fs, null, null);
	}

	/**
	 * Returns an FCP message that delegates the methods {@link #getFieldSet()}, {@link #getName()},
	 * and {@link #run(FCPConnectionHandler, Node)} to the given FCP message, adding a
	 * “ListRequestIdentifier” field to the {@link SimpleFieldSet} returned by {@link
	 * #getFieldSet()}.
	 *
	 * @param fcpMessage
	 *         The FCP message to wrap
	 * @param listRequestIdentifier
	 *         The list request identifier to add (may be {@code null} in which case nothing is
	 *         added)
	 * @return The new FCP message
	 */
	public static FCPMessage WithListRequestIdentifier(FCPMessage fcpMessage, string listRequestIdentifier) {
		if ((listRequestIdentifier == null) || (fcpMessage == null)) {
			return fcpMessage;
		}
		return new FCPMessage_Anon1(fcpMessage, listRequestIdentifier);
	}

	/** Do whatever it is that we do with this type of message. 
	 * @throws MessageInvalidException */
	public abstract void Run(FCPConnectionHandler handler, Freenet.Node.Node node) ;


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class FCPMessage_Anon1 : FCPMessage {
		internal FCPMessage fcpMessage;
		internal string listRequestIdentifier;
		internal FCPMessage_Anon1(FCPMessage fcpMessage, string listRequestIdentifier) : base() { this.fcpMessage = fcpMessage; this.listRequestIdentifier = listRequestIdentifier; }

			public override void Send(Stream os) {
				fcpMessage.Send(os);
			}

			internal override string GetEndString() {
				return fcpMessage.GetEndString();
			}

			public override SimpleFieldSet GetFieldSet() {
				SimpleFieldSet fieldSet = fcpMessage.GetFieldSet();
				fieldSet.PutOverwrite("ListRequestIdentifier", listRequestIdentifier);
				return fieldSet;
			}

			public override string GetName() {
				return fcpMessage.GetName();
			}

			public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
				fcpMessage.Run(handler, node);
			}
		
	}
}
