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

/**
 * FCP Message which is received from a client and requests a network probe of a specific type.
 * <ul>
 * <li>Identifier: Optional; identifier to match probe request with results.</li>
 * <li>type: Mandatory; denotes the desired response type. Valid values are:
 *     <ul>
 *     <li>BANDWIDTH - returns outgoing bandwidth limit in KiB per second.</li>
 *     <li>BUILD - returns Freenet build / main version.</li>
 *     <li>IDENTIFIER - returns identifier and integer 7-day uptime percentage.</li>
 *     <li>LINK_LENGTHS - returns link lengths between the endpoint and its connected peers.</li>
 *     <li>LOCATION - returns the endpoint's location.</li>
 *     <li>REJECT_STATS - returns CHK and SSK reject percentage for bulk inserts and bulk requests.</li>
 *     <li>STORE_SIZE - returns store size in GiB.</li>
 *     <li>UPTIME_48H - returns 48-hour uptime percentage.</li>
 *     <li>UPTIME_7D - returns 7-day uptime percentage.</li>
 *     </ul></li>
 * <li>hopsToLive: Optional; approximately how many hops the probe will take before possibly returning a result.
 *                            Valid values are [1, Probe.MAX_HTL]. If omitted Probe.MAX_HTL is used.</li>
 * </ul>
 */
public partial class ProbeRequest : FCPMessage {
	public const string NAME = "ProbeRequest";

	private readonly string identifier;
	private readonly Freenet.Node.Probe.ProbeType type;
	private readonly byte htl;

	public ProbeRequest(SimpleFieldSet fs) {
		/* If not defined in the field set Identifier will be null. As adding a null value to the field set does
		 * not actually add something under the key, it will also be omitted in the response messages.
		 */
		this.identifier = fs.JGet(IDENTIFIER);

		try {
			this.type =  Freenet.Node.Probe.ProbeType.ValueOf(fs.JGet(TYPE));

			//If HTL is not specified default to MAX_HTL.
			this.htl = fs.JGet(HTL) == null ? Probe.MAX_HTL : (byte)fs.GetByte(HTL);

			if (this.htl < 0) {
				throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE,
				                                  "hopsToLive cannot be negative.", null, false);
			}

		} catch (ArgumentException e) {
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "Unrecognized parse probe type \"" + fs.JGet(TYPE) + "\": " + e, null, false);
		} catch (FSParseException e) {
			//Getting a String from a SimpleFieldSet does not throw - it can at worst return null.
			throw new MessageInvalidException(ProtocolErrorMessage.INVALID_MESSAGE, "Unable to parse hopsToLive \"" + fs.JGet(HTL) + "\": " + e, null, false);
		}
	}

	public override SimpleFieldSet GetFieldSet() {
		return new SimpleFieldSet(true);
	}

	public override string GetName() {
		return NAME;
	}

	public override void Run(FCPConnectionHandler handler, Freenet.Node.Node node) {
		if(!handler.HasFullAccess()) {
			throw new MessageInvalidException(ProtocolErrorMessage.ACCESS_DENIED, "Probe requires full access.", identifier, false);
		}

		IListener listener = Anon.Of(new Anon_Listener(), __a => { __a.onError_ = (error, code, local) => {
				handler.Send(new ProbeError(identifier, error, code, local));
			}; __a.onRefused_ = () => {
				handler.Send(new ProbeRefused(identifier));
			}; __a.onOutputBandwidth_ = (outputBandwidth) => {
				handler.Send(new ProbeBandwidth(identifier, outputBandwidth));
			}; __a.onBuild_ = (build) => {
				handler.Send(new ProbeBuild(identifier, build));
			}; __a.onIdentifier_ = (probeIdentifier, percentageUptime) => {
				handler.Send(new ProbeIdentifier(identifier, probeIdentifier, percentageUptime));
			}; __a.onLinkLengths_ = (linkLengths) => {
				handler.Send(new ProbeLinkLengths(identifier, linkLengths));
			}; __a.onLocation_ = (location) => {
				handler.Send(new ProbeLocation(identifier, location));
			}; __a.onStoreSize_ = (storeSize) => {
				handler.Send(new ProbeStoreSize(identifier, storeSize));
			}; __a.onUptime_ = (uptimePercent) => {
				handler.Send(new ProbeUptime(identifier, uptimePercent));
			}; __a.onRejectStats_ = (stats) => {
				handler.Send(new ProbeRejectStats(identifier, stats));
			}; __a.onOverallBulkOutputCapacity_ = (bandwidthClassForCapacityUsage, capacityUsage) => {
				handler.Send(new ProbeOverallBulkOutputCapacityUsage(identifier, bandwidthClassForCapacityUsage, capacityUsage));
			}; });
		node.StartProbe(htl, node.GetRandom().NextLong(), type, listener);
	}
}
