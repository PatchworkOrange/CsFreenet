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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class ThrottleWindowManager {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(ThrottleWindowManager));
	
	private static readonly bool __staticInit1 = StaticInit1();
	
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	
	}

	internal static readonly float PACKET_DROP_DECREASE_MULTIPLE = 0.97f;
	internal static readonly float PACKET_TRANSMIT_INCREMENT = (4 * (1 - (PACKET_DROP_DECREASE_MULTIPLE * PACKET_DROP_DECREASE_MULTIPLE))) / 3;

	private long _totalPackets = 0, _droppedPackets = 0;
	private double _simulatedWindowSize = 2;
	
	private readonly Freenet.Node.Node node;
	
	public ThrottleWindowManager(double def, SimpleFieldSet fs, Freenet.Node.Node node) {
		this.node = node;
		if(fs != null) {
			_totalPackets = fs.GetInt("TotalPackets", 0);
			_droppedPackets = fs.GetInt("DroppedPackets", 0);
			_simulatedWindowSize = fs.GetDouble("SimulatedWindowSize", def);
		} else {
			_simulatedWindowSize = def;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double CurrentValue(bool realTime) {
		if (_simulatedWindowSize < 1.0) {
			_simulatedWindowSize = 1.0F;
		}
		return _simulatedWindowSize * Math.Max((int)1, node.GetPeers().CountNonBackedOffPeers(realTime));
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RejectedOverload() {
		_droppedPackets++;
		_totalPackets++;
		_simulatedWindowSize *= PACKET_DROP_DECREASE_MULTIPLE;
        if(logMINOR)
        	Logger.Minor(this, "request rejected overload: "+this);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void RequestCompleted() {
        _totalPackets++;
        _simulatedWindowSize += (PACKET_TRANSMIT_INCREMENT / _simulatedWindowSize);
        if(logMINOR)
        	Logger.Minor(this, "requestCompleted on "+this);
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override string ToString() {
		return  base.ToString()+" w: "
				+ _simulatedWindowSize + ", d:"
				+ (((float) _droppedPackets / (float) _totalPackets)) + '=' +_droppedPackets+ '/' +_totalPackets;
	}

	public virtual SimpleFieldSet ExportFieldSet(bool shortLived) {
		SimpleFieldSet fs = new SimpleFieldSet(shortLived);
		fs.PutSingle("Type", "ThrottleWindowManager");
		fs.JPut("TotalPackets", _totalPackets);
		fs.JPut("DroppedPackets", _droppedPackets);
		fs.JPut("SimulatedWindowSize", _simulatedWindowSize);
		return fs;
	}

	public virtual double RealCurrentValue() {
		return _simulatedWindowSize;
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate() {
			}
		
	}
}
