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
using static Freenet.Support.IO.DatastoreUtil;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http.Wizardsteps;

/**
 * Allows the user to select datastore size, considering available storage space when offering options.
 */
public partial class DATASTORE_SIZE : IStep {

	private readonly NodeClientCore core;
	private readonly Freenet.Config.Config config;

	public DATASTORE_SIZE(NodeClientCore core, Freenet.Config.Config config) {
		this.config = config;
		this.core = core;
	}

	public virtual void GetStep(IHTTPRequest request, PageHelper helper) {
		HTMLNode contentNode = helper.GetPageContent(WizardL10n.L10n("step4Title"));
		HTMLNode bandwidthInfoboxContent = helper.GetInfobox("infobox-header", WizardL10n.L10n("datastoreSize"),
		        contentNode, null, false);

		bandwidthInfoboxContent.AddChild("#", WizardL10n.L10n("datastoreSizeLong"));
		HTMLNode bandwidthForm = helper.AddFormChild(bandwidthInfoboxContent, ".", "dsForm");
		HTMLNode result = bandwidthForm.AddChild("select", "name", "ds");

		long maxSize = MaxDatastoreSize(core.GetNode());

		long autodetectedSize = CanAutoconfigureDatastoreSize();
		if(maxSize < autodetectedSize) autodetectedSize = maxSize;

		Option<long> sizeOption = (Option<long>) config.JGet("node").GetOption("storeSize");
		Option<long> clientCacheSizeOption = (Option<long>) config.JGet("node").GetOption("clientCacheSize");
		Option<long> slashdotCacheSizeOption = (Option<long>) config.JGet("node").GetOption("slashdotCacheSize");
		if(!sizeOption.IsDefault()) {
			long current = sizeOption.GetValue() + clientCacheSizeOption.GetValue() + slashdotCacheSizeOption.GetValue();
			result.AddChild("option",
			        new string[] { "value", "selected" },
			        new string[] { SizeUtil.FormatSize(current), "on" }, WizardL10n.L10n("currentPrefix")+" "+SizeUtil.FormatSize(current));
		} else if(autodetectedSize != -1) {
			result.AddChild("option",
			        new string[] { "value", "selected" },
			        new string[] { SizeUtil.FormatSize(autodetectedSize), "on" }, SizeUtil.FormatSize(autodetectedSize));
		}
		if(autodetectedSize != 512*1024*1024) {
			result.AddChild("option", "value", "512M", "512 MiB");
		}
		// We always allow at least 1GB
		result.AddChild("option", "value", "1G", "1 GiB");
		if(maxSize >= 2L*1024*1024*1024) {
			if(autodetectedSize != -1 || !sizeOption.IsDefault()) {
				result.AddChild("option", "value", "2G", "2 GiB");
			} else {
				result.AddChild("option",
				        new string[] { "value", "selected" },
				        new string[] { "2G", "on" }, "2GiB");
			}
		}
		if(maxSize >= 3L*1024*1024*1024) result.AddChild("option", "value", "3G", "3 GiB");
		if(maxSize >= 5L*1024*1024*1024) result.AddChild("option", "value", "5G", "5 GiB");
		if(maxSize >= 10L*1024*1024*1024) result.AddChild("option", "value", "10G", "10 GiB");
		if(maxSize >= 20L*1024*1024*1024) result.AddChild("option", "value", "20G", "20 GiB");
		if(maxSize >= 50L*1024*1024*1024) result.AddChild("option", "value", "50G", "50 GiB");
		if(maxSize >= 200L*1024*1024*1024) result.AddChild("option", "value", "200G", "200GiB");
		if(maxSize >= 500L*1024*1024*1024) result.AddChild("option", "value", "500G", "500GiB");

		//Put buttons below dropdown.
		HTMLNode below = bandwidthForm.AddChild("div");
		below.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "back", NodeL10n.GetBase().GetString("Toadlet.back")});
		below.AddChild("input",
		        new string[] { "type", "name", "value" },
		        new string[] { "submit", "next", NodeL10n.GetBase().GetString("Toadlet.next")});
	}

	public virtual string PostStep(IHTTPRequest request) {
		// drop down options may be 6 chars or less, but formatted ones e.g. old value if re-running can be more
		bool firsttime = true;

		if (request.IsPartSet("singlestep")) {
			firsttime = false;
		}
		_setDatastoreSize(request.GetPartAsStringFailsafe("ds", 20), firsttime, config, this);
        if (firsttime) {
            return FirstTimeWizardToadlet.WIZARD_STEP.BANDWIDTH.Name();
        } else {
            return FirstTimeWizardToadlet.WIZARD_STEP.COMPLETE.Name();
        }
	}


	public static void SetDatastoreSize(string selectedStoreSize, Freenet.Config.Config config, object callback) {
		_setDatastoreSize(selectedStoreSize, true, config, callback);
	}

	private static void _setDatastoreSize(
			string selectedStoreSize,
			bool firsttime,
			Freenet.Config.Config config,
			object callback) {
		try {
			long size = Fields.ParseLong(selectedStoreSize);

			long maxDatastoreSize = DatastoreUtil.MaxDatastoreSize();
			if (size > maxDatastoreSize) {
				throw new InvalidConfigValueException("Attempting to set DatastoreSize (" + size
						+ ") larger than maxDatastoreSize (" + maxDatastoreSize / oneGiB + " GiB)");
			}

			// client cache: 10% up to 200MB
			long clientCacheSize = Math.Min(size / 10, 200*1024*1024);
			// recent requests cache / slashdot cache / ULPR cache
			int upstreamLimit = config.JGet("node").GetInt("outputBandwidthLimit");
			int downstreamLimit = config.JGet("node").GetInt("inputBandwidthLimit");
			// is used for remote stuff, so go by the minimum of the two
			int limit;
			if (downstreamLimit <= 0) limit = upstreamLimit;
			else limit = Math.Min(downstreamLimit, upstreamLimit);
			// 35KB/sec limit has been seen to have 0.5 store writes per second.
			// So saying we want to have space to cache everything is only doubling that ...
			// OTOH most stuff is at low enough HTL to go to the datastore and thus not to
			// the slashdot cache, so we could probably cut this significantly...
			long lifetime = config.JGet("node").GetLong("slashdotCacheLifetime");
			long maxSlashdotCacheSize = (lifetime / 1000) * limit;
			long slashdotCacheSize = Math.Min(size / 10, maxSlashdotCacheSize);

			long storeSize = size - (clientCacheSize + slashdotCacheSize);

			Console.WriteLine("Setting datastore size to "+Fields.LongToString(storeSize, true));
			config.JGet("node").JSet("storeSize", Fields.LongToString(storeSize, true));
			if (firsttime) config.JGet("node").JSet("storeType", "salt-hash");
			Console.WriteLine("Setting client cache size to "+Fields.LongToString(clientCacheSize, true));
			config.JGet("node").JSet("clientCacheSize", Fields.LongToString(clientCacheSize, true));
			if (firsttime) config.JGet("node").JSet("clientCacheType", "salt-hash");
			Console.WriteLine("Setting slashdot/ULPR/recent requests cache size to "+Fields.LongToString(slashdotCacheSize, true));
			config.JGet("node").JSet("slashdotCacheSize", Fields.LongToString(slashdotCacheSize, true));


			Logger.Normal(callback, "The storeSize has been set to " + selectedStoreSize);
		} catch(ConfigException e) {
			Logger.Error(callback, "Should not happen, please report!" + e, e);
		}
	}

	public static long MaxDatastoreSize(Freenet.Node.Node node) {
		long maxMemory = NodeStarter.GetMemoryLimitBytes();
		if(maxMemory == long.MaxValue) return 1024*1024*1024; // Treat as don't know.
		if(maxMemory < 128*1024*1024) return 1024*1024*1024; // 1GB default if don't know or very small memory.
		// Don't use the first 100MB for slot filters.
		long available = maxMemory - 100*1024*1024;
		// Don't use more than 50% of available memory for slot filters.
		available = available / 2;
		// Slot filters are 4 bytes per slot.
		long slots = available / 4;
		// There are 3 types of keys. We want the number of { SSK, CHK, pubkey } i.e. the number of slots in each store.
		slots /= 3;
		// We return the total size, so we don't need to worry about cache vs store or even client cache.
		// One key of all 3 types combined uses Node.sizePerKey bytes on disk. So we get a size.
		long maxSize =slots * Freenet.Node.Node.sizePerKey;

		// Datastore can never be larger than free disk space, assuming datastore is zero now.
		FileInfo storeDir = node.GetStoreDir();
		long freeSpace = storeDir.GetUsableSpace();
		FileInfo[] files = storeDir.ListFiles();

		for (int i = 0; i < files.Length; i++) {
			freeSpace += files[i].Length;
		}

		if (freeSpace < maxSize) {
			maxSize = freeSpace;
		}

		// Leave some margin.
		maxSize = maxSize - 1024*1024*1024;

		return maxSize;
	}
   
	private long CanAutoconfigureDatastoreSize() {
		return DatastoreUtil.AutodetectDatastoreSize(core, config);
    }
}
