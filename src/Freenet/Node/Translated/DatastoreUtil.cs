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

namespace Freenet.Support.IO;

public partial class DatastoreUtil {

    public static readonly long oneMiB = 1024 * 1024;
    public static readonly long oneGiB = 1024 * 1024 * 1024;

    public static long MaxDatastoreSize() {
        long maxDatastoreSize;

        // check ram limitations
        long maxMemory = NodeStarter.GetMemoryLimitBytes();
        if (maxMemory == long.MaxValue || maxMemory < 128 * oneMiB) {
            maxDatastoreSize = oneGiB; // 1GB default if don't know or very small memory.
        } else {
            // Don't use the first 100MB for slot filters.
            long available = maxMemory - 100 * oneMiB;
            // Don't use more than 50% of available memory for slot filters.
            available = available / 2;
            // Slot filters are 4 bytes per slot.
            long slots = available / 4;
            // There are 3 types of keys. We want the number of { SSK, CHK, pubkey } i.e. the number of slots in each store.
            slots /= 3;
            // We return the total size, so we don't need to worry about cache vs store or even client cache.
            // One key of all 3 types combined uses Node.sizePerKey bytes on disk. So we get a size.
            maxDatastoreSize = slots * Freenet.Node.Node.sizePerKey; // in total this is (RAM - 100 MiB) / 24 * ~32 KiB
        }

        // check free disc space
        try {
            long unallocatedSpace = new FileInfo(".").GetUsableSpace();
            // TODO: leave some free space
            // probably limit 256GB see comments of the autodetectDatastoreSize method
            return Math.Min(unallocatedSpace, maxDatastoreSize);
        } catch (IOException e) {
            Logger.Error(typeof(DatastoreUtil), "Error querying space", e);
        }

        return maxDatastoreSize;
    }

    public static long AutodetectDatastoreSize(NodeClientCore core, Freenet.Config.Config config) {
        if (!config.JGet("node").GetOption("storeSize").IsDefault()) {
            return -1;
        }

        long freeSpace = core.GetNode().GetStoreDir().GetUsableSpace();

        if (freeSpace <= 0) {
            return -1;
        } else {
            long shortSize;
            // Maximum for Freenet: 256GB. That's a 128MiB bloom filter.
            long bloomFilter128MiBMax = 256 * oneGiB;
            // Maximum to suggest to keep Disk I/O managable. This
            // value might need revisiting when hardware or
            // filesystems change.
            long diskIoMax = 100 * oneGiB;

            // Choose a suggested store size based on available free space.
            if (freeSpace > 50 * oneGiB) {
                // > 50 GiB: Use 10% free space; minimum 10 GiB. Limited by bloom filters and disk I/O.
                shortSize = Math.Max(10 * oneGiB,
                        Math.Min(freeSpace / 10,
                                Math.Min(diskIoMax,
                                        bloomFilter128MiBMax)));
            } else if (freeSpace > 5 * oneGiB) {
                // > 5 GiB: Use 20% free space, minimum 2 GiB.
                shortSize = Math.Max(freeSpace / 5, 2 * oneGiB);
            } else if (freeSpace > 2 * oneGiB) {
                // > 2 GiB: 512 MiB.
                shortSize = 512 * oneMiB;
            } else {
                // <= 2 GiB: 256 MiB.
                shortSize = 256 * oneMiB;
            }

            return shortSize;
        }
    }
}
