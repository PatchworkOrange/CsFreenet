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

namespace Freenet.Node;

/** Statistics tracking for performance analysis. */
public partial class HourlyStats {
	private HourlyStatsRecord prevRecord;
	private HourlyStatsRecord currentRecord;
	private HourlyStatsRecord totalRecord;

	private DateTime lastHourlyTime;
	private DateTime currentTime;

	private readonly Freenet.Node.Node node;

	/** Public constructor. */
	public HourlyStats(Freenet.Node.Node node) {
		this.node = node;
		prevRecord = null;
		currentRecord = new HourlyStatsRecord(node, false);
		totalRecord = new HourlyStatsRecord(node, false);
		lastHourlyTime = DateTime.UtcNow;
		currentTime = DateTime.UtcNow;
	}

	/** Report an incoming accepted remote request.
	  *
	  * @param ssk Whether the request was an ssk
	  * @param success Whether the request succeeded
	  * @param local If the request succeeded, whether it succeeded locally
	  * @param htl The htl counter the request had when it arrived
	  * @param location The routing location of the request
	  */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RemoteRequest(bool ssk, bool success, bool local,
			int htl, double location) {
		DateTime now = DateTime.UtcNow;
		currentTime = now;
		if (lastHourlyTime.Hour != currentTime.Hour) {
			//new hour, cycle things.
			lastHourlyTime = now;
			prevRecord = currentRecord;
			currentRecord = new HourlyStatsRecord(node, true);
			prevRecord.MarkFinal();
			prevRecord.Log();
		}

		currentRecord.RemoteRequest(ssk, success, local, htl, location);
		totalRecord.RemoteRequest(ssk, success, local, htl, location);
	}

	public virtual void FillRemoteRequestHTLsBox(HTMLNode html) {
		totalRecord.FillRemoteRequestHTLsBox(html);
	}
}
