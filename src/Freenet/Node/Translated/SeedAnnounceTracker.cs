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
using static Freenet.Compat.TimeUnit;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/** Tracks announcements by IP address to identify nodes that announce repeatedly. */
public partial class SeedAnnounceTracker {
	
	private readonly LRUMap<InetAddress, TrackerItem> itemsByIP = 
		LRUMap<InetAddress, TrackerItem>.CreateSafeMap(InetAddressComparator.COMPARATOR);
	
	// This should be plenty for now and limits memory usage to something reasonable.
	private static readonly int MAX_SIZE = 100*1000;

	/** A single IP address's behaviour */
	public partial class TrackerItem {
	internal SeedAnnounceTracker outer;

		
		internal TrackerItem(SeedAnnounceTracker outer, InetAddress addr) { this.outer = outer;
			this.addr = addr;
		}
		
		internal readonly InetAddress addr;
		internal int totalSeedConnects;
		internal int totalAnnounceRequests;
		internal int totalAcceptedAnnounceRequests;
		internal int totalCompletedAnnounceRequests;
		internal int totalSentRefs;
		internal int lastVersion;
		
		public virtual void AcceptedAnnounce() {
			totalAnnounceRequests++;
			totalAcceptedAnnounceRequests++;
		}

		public virtual void RejectedAnnounce() {
			totalAnnounceRequests++;
		}

		public virtual void Connected() {
			totalSeedConnects++;
		}

		public virtual void SetVersion(int ver) {
			if(ver <= 0) return;
			lastVersion = ver;
		}

		public virtual void Completed(int forwardedRefs) {
			totalCompletedAnnounceRequests++;
			totalSentRefs += forwardedRefs;
		}
		
	}
	
	// Reset every 2 hours.
	// FIXME implement something smoother.
	internal static readonly long RESET_TIME = ((long)(2) * 3600000);

	private long lastReset;

	/** If the IP has had at least 5 noderefs, and is out of date, 80% chance of rejection.
	 * If the IP has had 10 noderefs, 75% chance of rejection. */
	public virtual bool AcceptAnnounce(SeedClientPeerNode source, JavaRandom fastRandom) {
		InetAddress addr = source.GetPeer().GetAddress();
		int ver = source.GetVersionNumber();
		bool badVersion = source.IsUnroutableOlderVersion();
		long now = Java.CurrentTimeMillis();
		lock (this) {
			if(lastReset - now > RESET_TIME) {
				itemsByIP.Clear();
				lastReset = now;
			}
			TrackerItem item = itemsByIP.JGet(addr);
			if(item == null) {
				item = new TrackerItem(this, addr);
			} else {
				if(item.totalSentRefs > 5 && badVersion) {
					if(fastRandom.NextInt(5) != 0)
						return false;
				} else if(item.totalSentRefs > 10) {
					if(fastRandom.NextInt(4) != 0)
						return false;
				}
			}
			item.AcceptedAnnounce();
			item.SetVersion(ver);
			itemsByIP.Push(addr, item);
			while(itemsByIP.Size() > MAX_SIZE)
				itemsByIP.PopKey();
			return true;
		}
	}
	
	public virtual void RejectedAnnounce(SeedClientPeerNode source) {
		InetAddress addr = source.GetPeer().GetAddress();
		int ver = source.GetVersionNumber();
		lock (this) {
			TrackerItem item = itemsByIP.JGet(addr);
			if(item == null)
				item = new TrackerItem(this, addr);
			item.RejectedAnnounce();
			item.SetVersion(ver);
			itemsByIP.Push(addr, item);
			while(itemsByIP.Size() > MAX_SIZE)
				itemsByIP.PopKey();
		}
	}

	public virtual void OnConnectSeed(SeedClientPeerNode source) {
		InetAddress addr = source.GetPeer().GetAddress();
		int ver = source.GetVersionNumber();
		lock (this) {
			TrackerItem item = itemsByIP.JGet(addr);
			if(item == null)
				item = new TrackerItem(this, addr);
			item.Connected();
			item.SetVersion(ver);
			itemsByIP.Push(addr, item);
			while(itemsByIP.Size() > MAX_SIZE)
				itemsByIP.PopKey();
		}
	}
	
	public virtual void CompletedAnnounce(SeedClientPeerNode source, int forwardedRefs) {
		InetAddress addr = source.GetPeer().GetAddress();
		int ver = source.GetVersionNumber();
		lock (this) {
			TrackerItem item = itemsByIP.JGet(addr);
			if(item == null)
				item = new TrackerItem(this, addr);
			item.Completed(forwardedRefs);
			item.SetVersion(ver);
			itemsByIP.Push(addr, item);
			while(itemsByIP.Size() > MAX_SIZE)
				itemsByIP.PopKey();
		}
	}
	
	public virtual void DrawSeedStats(HTMLNode content) {
		TrackerItem[] topItems = GetTopTrackerItems(20);
		if(topItems.Length == 0) return;
		HTMLNode table = content.AddChild("table", "border", "0");
		HTMLNode row = table.AddChild("tr");
		row.AddChild("th", L10nStats("seedTableIP"));
		row.AddChild("th", L10nStats("seedTableConnections"));
		row.AddChild("th", L10nStats("seedTableAnnouncements"));
		row.AddChild("th", L10nStats("seedTableAccepted"));
		row.AddChild("th", L10nStats("seedTableCompleted"));
		row.AddChild("th", L10nStats("seedTableForwarded"));
		row.AddChild("th", L10nStats("seedTableVersion"));
		foreach (TrackerItem item in topItems) {
			row = table.AddChild("tr");
			row.AddChild("td", item.addr.GetHostAddress());
			row.AddChild("td", JavaString.ValueOf(item.totalSeedConnects));
			row.AddChild("td", JavaString.ValueOf(item.totalAnnounceRequests));
			row.AddChild("td", JavaString.ValueOf(item.totalAcceptedAnnounceRequests));
			row.AddChild("td", JavaString.ValueOf(item.totalCompletedAnnounceRequests));
			row.AddChild("td", JavaString.ValueOf(item.totalSentRefs));
			row.AddChild("td", JavaString.ValueOf(item.lastVersion));
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private TrackerItem[] GetTopTrackerItems(int count) {
		TrackerItem[] items = new TrackerItem[itemsByIP.Size()];
		itemsByIP.ValuesToArray(items);
		JavaArrays.Sort(items, new Comparator_Anon1(this));
		int topLength = Math.Min(count, items.Length);
		return JavaArrays.CopyOfRange(items, items.Length - topLength, items.Length);
	}

	private string L10nStats(string key) {
		return NodeL10n.GetBase().GetString("StatisticsToadlet."+key);
	}


	public partial class Comparator_Anon1 : IComparer<TrackerItem> {
	internal SeedAnnounceTracker outer;

		internal Comparator_Anon1(SeedAnnounceTracker outer) : base() { this.outer = outer; }

			
			public virtual int Compare(TrackerItem arg0, TrackerItem arg1) {
				int a = Math.Max(arg0.totalAnnounceRequests, arg0.totalSeedConnects);
				int b = Math.Max(arg1.totalAnnounceRequests, arg1.totalSeedConnects);
				if(a > b) return 1;
				if(b > a) return -1;
				if(arg0.totalAcceptedAnnounceRequests > arg1.totalAcceptedAnnounceRequests)
					return 1;
				else if(arg0.totalAcceptedAnnounceRequests < arg1.totalAcceptedAnnounceRequests)
					return -1;
				return 0;
			}
			
		
	}
}
