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

namespace Freenet.Clients.Http.Wizardsteps;

/**
 * A bandwidth usage rate limit, measured in bytes.
 */
public partial class BandwidthLimit {

	/**
	 * Seconds in 30 days. Used for limit calculations.
	 */
	public static readonly double secondsPerMonth = 2592000d;

	/*
	 * Bandwidth used if both the upload and download limit are at the minimum. In GB. Assumes 24/7 uptime.
	 * 49.4384765625 GiB
	 */
	public static readonly Double minMonthlyLimit = 2 * Freenet.Node.Node.GetMinimumBandwidth() * secondsPerMonth / DatastoreUtil.oneGiB;

	/**
	 * Download limit in bytes.
	 */
	public readonly long downBytes;

	/**
	 * Upload limit in bytes.
	 */
	public readonly long upBytes;
	
	public readonly string descriptionKey;
	
	public readonly bool maybeDefault;

	public BandwidthLimit(long downBytes, long upBytes, string descriptionKey, bool maybeDefault) {
		this.downBytes = downBytes;
		this.upBytes = upBytes;
		this.descriptionKey = descriptionKey;
		this.maybeDefault = maybeDefault;
	}

	/**
	 * Calculate download and upload limit
	 * @param bytesPerMonth monthly bandwidth limit
	 */
	public BandwidthLimit(long bytesPerMonth) {
		/*
		 * Fraction of total limit used for download. Asymptotically from 0.5 at the minimum cap to 0.8.
		 *
		 * Q: Why do we do this? It does not actually work, since download cannot be larger than upload
		 *  for any long amount of time.
		 * A: Upload is limited because maxing it out increases latency... http://bufferbloat.net/
		 *  And fred (line most layered P2Ps) deals very poorly with high-latency links
		 *
		 * This 50/50 split is consistent with the assumption in the definition of minCap that the upload and
		 * download limits are equal.
		 */
		double bytesPerSecond = bytesPerMonth / secondsPerMonth;
		double minBytesPerSecond = Freenet.Node.Node.GetMinimumBandwidth();
		double bwinc = bytesPerSecond - 2 * minBytesPerSecond; // min for up and min for down
		double asymptoticDlFraction = 4.0 / 5.0;
		double dllimit = minBytesPerSecond + (bwinc * asymptoticDlFraction);
		double ullimit = minBytesPerSecond + (bwinc * (1 - asymptoticDlFraction));
		downBytes = (long) Math.Ceiling(dllimit);
		upBytes = (long) Math.Ceiling(ullimit);
		descriptionKey = "Monthly bandwidth limit";
		maybeDefault = false;
	}
}
