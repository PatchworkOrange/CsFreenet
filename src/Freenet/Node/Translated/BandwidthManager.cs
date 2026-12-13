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

public partial class BandwidthManager {

    private const long DELAY_HOURS = 24;

    private int lastOfferedInputBandwidth;
    private int lastOfferedOutputBandwidth;

    private readonly Freenet.Node.Node node;

    internal BandwidthManager(Freenet.Node.Node node) {
        this.node = node;
    }

    public virtual void Start() {
        // TODO: move to "on upgrade"?
        /* offer upgrade of the connection speed on upgrade, if auto-detected
         * speed is much higher than the set speed, or even better: if the
         * detected speed increased significantly since the last offer. */
        node.GetTicker().QueueTimedJob(new Runnable_Anon1(this), ((long)(DELAY_HOURS) * 3600000));
    }

    public static void CheckOutputBandwidthLimit(int obwLimit) {
        if (obwLimit <= 0) {
            throw new InvalidConfigValueException(NodeL10n.GetBase().GetString("Node.bwlimitMustBePositive"));
        }

        if (obwLimit < Node.GetMinimumBandwidth()) {
            throw LowBandwidthLimit(obwLimit);
        }

        // Fixme: Node outputThrottle.changeNanosAndBucketSize(SECONDS.toNanos(1) / obwLimit, ...
        if (obwLimit > TimeUnit.SECONDS.ToNanos(1)) {
            throw new InvalidConfigValueException(
                    NodeL10n.GetBase().GetString("Node.outputBwlimitMustBeLessThan",
                            "max", JavaString.ValueOf(TimeUnit.SECONDS.ToNanos(1))));
        }
    }

    public static void CheckInputBandwidthLimit(int ibwLimit) {
        if (ibwLimit == -1) { // Reserved value for limit based on output limit.
            return;
        }

        if(ibwLimit <= 1) {
            throw new InvalidConfigValueException(
                    NodeL10n.GetBase().GetString("Node.bandwidthLimitMustBePositiveOrMinusOne"));
        }

        if (ibwLimit < Node.GetMinimumBandwidth()) {
            throw LowBandwidthLimit(ibwLimit);
        }
    }

    /**
     * Returns an exception with an explanation that the given bandwidth limit is too low.
     *
     * See the Node.bandwidthMinimum localization string.
     * @param limit Bandwidth limit in bytes.
     */
    private static InvalidConfigValueException LowBandwidthLimit(int limit) {
        return new InvalidConfigValueException(NodeL10n.GetBase().GetString("Node.bandwidthMinimum",
                new string[] { "limit", "minimum" },
                new string[] { JavaString.ValueOf(limit), JavaString.ValueOf(Node.GetMinimumBandwidth()) }));
    }

	public partial class Runnable_Anon1 : IRunnable {
	internal BandwidthManager outer;

		internal Runnable_Anon1(BandwidthManager outer) : base() { this.outer = outer; }

            public virtual void Run() {
                try {
                    IFredPluginBandwidthIndicator bandwidthIndicator = outer.node.GetIpDetector().GetBandwidthIndicator();
                    if (!outer.node.GetConfig().JGet("node").GetBoolean("connectionSpeedDetection") ||
                            bandwidthIndicator == null) {
                        return;
                    }

                    int detectedInputBandwidth = bandwidthIndicator.GetDownstreamMaxBitRate() / 8;
                    int detectedOutputBandwidth = bandwidthIndicator.GetUpstramMaxBitRate() / 8;

                    int currentInputBandwidth = outer.node.GetConfig().JGet("node").GetInt("inputBandwidthLimit");
                    int currentOutputBandwidth = outer.node.GetConfig().JGet("node").GetInt("outputBandwidthLimit");

                    if (detectedInputBandwidth > currentInputBandwidth * 3 &&
                            detectedInputBandwidth > outer.lastOfferedInputBandwidth * 3 ||
                        detectedOutputBandwidth > currentOutputBandwidth * 3 &&
                                detectedOutputBandwidth > outer.lastOfferedOutputBandwidth * 3) {
                        outer.lastOfferedInputBandwidth = Math.Max(detectedInputBandwidth / 2, currentInputBandwidth);
                        outer.lastOfferedOutputBandwidth = Math.Max(detectedOutputBandwidth / 2, currentOutputBandwidth);

                        UpgradeConnectionSpeedUserAlert.CreateAlert(outer.node,
                                new BandwidthLimit(outer.lastOfferedInputBandwidth, outer.lastOfferedOutputBandwidth, null, false));
                    }
                } catch (Exception e) {
                    Logger.Minor(this, e.Message);
                    throw e;
                } finally {
                    outer.node.GetTicker().QueueTimedJob(this, ((long)(DELAY_HOURS) * 3600000));
                }
            }
        
	}
}
