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
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/** A record of stats during a single hour */
public partial class HourlyStatsRecord {
	private const int N_DISTANCE_GROUPS = 16;
	private readonly bool completeHour;
	private bool finishedReporting;

	/**(Logarithmic) routing distances grouped by HTL*/
	private StatsLine[] byHTL;

	/**HTL grouped by (logarithmic) routing distance*/
	private StatsLine[] byDist;

	private JavaDate beginTime;
	private readonly Freenet.Node.Node node;

	/** Public constructor.
	  *
	  * @param completeHour Whether this record began at the start of the hour
	  */
	public HourlyStatsRecord(Freenet.Node.Node node, bool completeHour) {
		this.node = node;
		this.completeHour = completeHour;
		finishedReporting = false;
		byHTL = new StatsLine[node.MaxHTL() + 1];
		for (int i = 0; i < byHTL.Length; i++) byHTL[i] = new StatsLine(this);
		byDist = new StatsLine[N_DISTANCE_GROUPS];
		for (int i = 0; i < byDist.Length; i++) byDist[i] = new StatsLine(this);

		beginTime = new JavaDate();
	}

	/** Mark this record as complete and stop recording. */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void MarkFinal() {
		finishedReporting = true;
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
		if (finishedReporting) throw new InvalidOperationException(
				"Attempted to modify completed stats record.");
		if (htl < 0) throw new ArgumentException("Invalid HTL.");
		if (location < 0 || location > 1)
			throw new ArgumentException("Invalid location.");
		htl = Math.Min(htl, node.MaxHTL());
		double rawDist = Location.Distance(node.GetLocation(), location);
		if (rawDist <= 0.0) rawDist = double.Epsilon;
		double logDist = Math.Log(rawDist) / Math.Log(2.0);
		; // assert logDist < (-1.0 + 0x1.0p-1022/* Double.MIN_NORMAL */)
		int distBucket = ((int)Math.Floor(-1 * logDist));
		if (distBucket >= byDist.Length) distBucket = byDist.Length - 1;
		
		if(ssk) {
			byHTL[htl].locDiffSSK.Report(logDist);
		} else {
			byHTL[htl].locDiffCHK.Report(logDist);
		}

		if (success) {
			if (ssk) {
				if (local) {
					byHTL[htl].sskLocalSuccess.Report(logDist);
					byDist[distBucket].sskLocalSuccess.Report(htl);
				} else {
					byHTL[htl].sskRemoteSuccess.Report(logDist);
					byDist[distBucket].sskRemoteSuccess.Report(htl);
				}
			} else {
				if (local) {
					byHTL[htl].chkLocalSuccess.Report(logDist);
					byDist[distBucket].chkLocalSuccess.Report(htl);
				} else {
					byHTL[htl].chkRemoteSuccess.Report(logDist);
					byDist[distBucket].chkRemoteSuccess.Report(htl);
				}
			}
		} else {
			if (ssk) {
				byHTL[htl].sskFailure.Report(logDist);
				byDist[distBucket].sskFailure.Report(htl);
			} else {
				byHTL[htl].chkFailure.Report(logDist);
				byDist[distBucket].chkFailure.Report(htl);
			}
		}
	}

	public virtual void Log() {
		Logger.Normal(this, ToString());
	}

	private static JavaDateFormat utcDateTime;
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		utcDateTime = new JavaDateFormat("yyyyMMdd HH:mm:ss.SSS");
		utcDateTime.TimeZone = TimeZoneInfo.Utc;
		return true;
	}

	private static readonly DecimalFormat fix3p3pct = new DecimalFormat("##0.000%");
	private static readonly DecimalFormat fix4p = new DecimalFormat("#.0000");

	private static double FixNaN(double d) {
		if (double.IsNaN(d)) return 0.0;
		return d;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override string ToString() {
		StringBuilder s = new StringBuilder();
		s.Append("HourlyStats: Report for hour beginning with UTC ");
		s.Append(utcDateTime.Format(beginTime)).Append("\n");
		s.Append("HourlyStats: Node uptime (ms):\t").Append(node.GetUptime()).Append("\n");
		s.Append("HourlyStats: build:\t").Append(Version.BuildNumber()).Append("\n");
		s.Append("HourlyStats: CompleteHour: ").Append(completeHour);
		s.Append("\tFinished: ").Append(finishedReporting).Append("\n");

		for (int i = byHTL.Length - 1; i >= 0; i--) {
			s.Append("HourlyStats: HTL\t").Append(i).Append("\t");
			s.Append(byHTL[i].ToString()).Append("\n");
		}
		for (int i = 0; i < byDist.Length; i++) {
			s.Append("HourlyStats: logDist\t").Append(i).Append("\t");
			s.Append(byDist[i].ToString()).Append("\n");
		}
		return s.ToString();
	}

	public virtual void FillRemoteRequestHTLsBox(HTMLNode html) {
		HTMLNode table = html.AddChild("table");
		HTMLNode row = table.AddChild("tr");
		row.AddChild("th", "HTL");
		row.AddChild("th", "CHKs");
		row.AddChild("th", "SSKs");
		char nbsp = (char)160;
		int totalCHKLS = 0;
		int totalCHKRS = 0;
		int totalCHKT = 0;
		int totalSSKLS = 0;
		int totalSSKRS = 0;
		int totalSSKT = 0;
		lock (this) {
			for(int htl = byHTL.Length - 1; htl > 0; htl--) {
				row = table.AddChild("tr");
				row.AddChild("td", JavaString.ValueOf(htl));
				StatsLine line = byHTL[htl];
				int chkLS = (int)line.chkLocalSuccess.CountReports();
				int chkRS = (int)line.chkRemoteSuccess.CountReports();
				int chkF = (int)line.chkFailure.CountReports();
				int chkT = chkLS + chkRS + chkF;
				int sskLS = (int)line.sskLocalSuccess.CountReports();
				int sskRS = (int)line.sskRemoteSuccess.CountReports();
				int sskF = (int)line.sskFailure.CountReports();
				int sskT = sskLS + sskRS + sskF;
				
				double locdiffCHK = line.locDiffCHK.CurrentValue();
				locdiffCHK = Math.Pow(2.0, locdiffCHK);
				double locdiffSSK = line.locDiffSSK.CurrentValue();
				locdiffSSK = Math.Pow(2.0, locdiffSSK);

				double chkRate = 0.0;
				double sskRate = 0.0;
				if (chkT > 0) chkRate = ((double)(chkLS + chkRS)) / (chkT);
				if (sskT > 0) sskRate = ((double)(sskLS + sskRS)) / (sskT);

				row.AddChild("td", fix3p3pct.Format(chkRate) + nbsp + "(" + chkLS + "," + chkRS + "," + chkT + ")"+nbsp+"("+fix4p.Format(locdiffCHK)+")");
				row.AddChild("td", fix3p3pct.Format(sskRate) + nbsp + "(" + sskLS + "," + sskRS + "," + sskT + ")"+nbsp+"("+fix4p.Format(locdiffSSK)+")");

				totalCHKLS += chkLS;
				totalCHKRS+= chkRS;
				totalCHKT += chkT;
				totalSSKLS += sskLS;
				totalSSKRS += sskRS;
				totalSSKT += sskT;
			}
			double totalCHKRate = 0.0;
			double totalSSKRate = 0.0;
			if (totalCHKT > 0) totalCHKRate = ((double)(totalCHKLS + totalCHKRS)) / totalCHKT;
			if (totalSSKT > 0) totalSSKRate = ((double)(totalSSKLS + totalSSKRS)) / totalSSKT;

			row = table.AddChild("tr");
			row.AddChild("td", "Total");
			row.AddChild("td", fix3p3pct.Format(totalCHKRate) + nbsp + "("+ totalCHKLS + "," + totalCHKRS + "," + totalCHKT + ")");
			row.AddChild("td", fix3p3pct.Format(totalSSKRate) + nbsp + "("+ totalSSKLS + "," + totalSSKRS + "," + totalSSKT + ")");
		}
	}

	public partial class StatsLine {
	internal HourlyStatsRecord outer;

		internal TrivialRunningAverage chkLocalSuccess;
		internal TrivialRunningAverage chkRemoteSuccess;
		internal TrivialRunningAverage chkFailure;
		internal TrivialRunningAverage sskLocalSuccess;
		internal TrivialRunningAverage sskRemoteSuccess;
		internal TrivialRunningAverage sskFailure;
		internal TrivialRunningAverage locDiffCHK;
		internal TrivialRunningAverage locDiffSSK;

		internal StatsLine(HourlyStatsRecord outer) { this.outer = outer;
			chkLocalSuccess = new TrivialRunningAverage();
			chkRemoteSuccess = new TrivialRunningAverage();
			chkFailure = new TrivialRunningAverage();
			sskLocalSuccess = new TrivialRunningAverage();
			sskRemoteSuccess = new TrivialRunningAverage();
			sskFailure = new TrivialRunningAverage();
			locDiffCHK = new TrivialRunningAverage();
			locDiffSSK = new TrivialRunningAverage();
		}

		public override string ToString() {
			StringBuilder sb = new StringBuilder();

			sb.Append(chkLocalSuccess.CountReports()).Append("\t");
			sb.Append(chkRemoteSuccess.CountReports()).Append("\t");
			sb.Append(chkFailure.CountReports()).Append("\t");
			sb.Append(sskLocalSuccess.CountReports()).Append("\t");
			sb.Append(sskRemoteSuccess.CountReports()).Append("\t");
			sb.Append(sskFailure.CountReports()).Append("\t");

			sb.Append(fix4p.Format(FixNaN(chkLocalSuccess.CurrentValue()))).Append("\t");
			sb.Append(fix4p.Format(FixNaN(chkRemoteSuccess.CurrentValue()))).Append("\t");
			sb.Append(fix4p.Format(FixNaN(chkFailure.CurrentValue()))).Append("\t");
			sb.Append(fix4p.Format(FixNaN(sskLocalSuccess.CurrentValue()))).Append("\t");
			sb.Append(fix4p.Format(FixNaN(sskRemoteSuccess.CurrentValue()))).Append("\t");
			sb.Append(fix4p.Format(FixNaN(sskFailure.CurrentValue()))).Append("\t");
			return sb.ToString();
		}
	}
}
