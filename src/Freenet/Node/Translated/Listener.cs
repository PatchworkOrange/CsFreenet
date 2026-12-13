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

namespace Freenet.Node.Probe;

/**
 * Listener for the different types of probe results.
 */
public partial interface IListener {
	/**
	 * An error occurred.
	 * @param error type: What error occurred. Can be one of Probe.ProbeError.
	 * @param code Code byte value. If the error is an UNKNOWN or UNRECOGNIZED_TYPE which occurred locally this
	 *             contains the unrecognized code from the message. Otherwise it is null.
	 * @param local True if the error occurred locally and was not prompted by an error relayed from a remote node.
	 *              False if the error was relayed from a remote node.
	 */
	void OnError(Freenet.Node.Probe.ProbeError error, byte? code, bool local);

	/**
	 * Endpoint opted not to respond with the requested information.
	 */
	void OnRefused();

	/**
	 * Output bandwidth limit result.
	 * @param outputBandwidth endpoint's reported output bandwidth limit in KiB per second.
	 */
	void OnOutputBandwidth(float outputBandwidth);

	/**
	 * Build result.
	 * @param build endpoint's reported build / main version.
	 */
	void OnBuild(int build);

	/**
	 * Identifier result.
	 * @param identifier identifier given by endpoint.
	 * @param uptimePercentage quantized noisy 7-day uptime percentage
	 */
	void OnIdentifier(long identifier, byte uptimePercentage);

	/**
	 * Link length result.
	 * @param linkLengths endpoint's reported link lengths.
	 */
	void OnLinkLengths(float[] linkLengths);

	/**
	 * Location result.
	 * @param location location given by endpoint.
	 */
	void OnLocation(float location);

	/**
	 * Store size result.
	 * @param storeSize endpoint's reported store size in GiB multiplied by Gaussian noise.
	 */
	void OnStoreSize(float storeSize);

	/**
	 * Uptime result.
	 * @param uptimePercentage endpoint's reported percentage uptime in the last requested period; either
	 *                         48 hour or 7 days.
	 */
	void OnUptime(float uptimePercentage);

	/**
	 * Reject stats.
	 * @param stats Array of 4 bytes, with the percentage rejections for (bulk only): CHK request, 
	 * SSK request, CHK insert, SSK insert. Negative value = insufficient data. Positive value = 
	 * percentage rejected.	
	 */
	void OnRejectStats(byte[] stats);

	/** Capacity usage and approximate bandwidth class */
	void OnOverallBulkOutputCapacity(byte bandwidthClassForCapacityUsage, float capacityUsage);
}
