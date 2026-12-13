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
using NETWORK_THREAT_LEVEL = Freenet.Node.SecurityLevels.NETWORK_THREAT_LEVEL;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Tracks config parameters related to a NodeCrypto. The NodeCrypto may or may not exist. If it exists,
 * parameter changes are passed on to it, if it doesn't, they can be changed trivially.
 * 
 * Allows users to set the opennet port number while opennet is disabled, enable opennet on the fly etc.
 * @author toad
 */
public partial class NodeCryptoConfig {
	/** Port number. -1 = choose a random available port number at activation time. */
	private int portNumber;
	
	/** Bind address. 0.0.0.0 = all addresses. */
	private FreenetInetAddress bindTo;
	
	/** If nonzero, 1/dropProbability = probability of UdpSocketHandler dropping a packet (for debugging
	 * purposes; not static as we may need to simulate some nodes with more loss than others). */
	private int dropProbability;
	
	/** The NodeCrypto, if there is one */
	private NodeCrypto crypto;
	
	/** Whether we should prevent multiple connections to the same IP (taking into account other
	 * NodeCrypto's - this will usually be set for opennet but not for darknet). */
	private bool oneConnectionPerAddress;
	
	/** If true, we will allow to connect to nodes via local (LAN etc) IP addresses,
	 * regardless of any per-peer setting. */
	private bool alwaysAllowLocalAddresses;
	
	/** If true, assume we are NATed regardless of the evidence, and therefore always send
	 * aggressive handshakes (every 10-30 seconds). */
	private bool assumeNATed;
	
	/** If true, include local addresses on noderefs */
	public bool includeLocalAddressesInNoderefs;
	
	/** If false we won't make any effort do disguise the length of packets */
	private bool paddDataPackets;
	
	internal NodeCryptoConfig(SubConfig config, int sortOrder, bool isOpennet, SecurityLevels securityLevels) {
		config.Register("listenPort", -1 /* means random */, sortOrder++, true, true,
				isOpennet ? "Node.opennetPort" : "Node.port", 
				isOpennet ? "Node.opennetPortLong" : "Node.portLong", 
						new IntCallback_Anon1(this), false);
		
		try{
			portNumber = config.GetInt("listenPort");
		}catch (Exception e){
			// FIXME is this really necessary?
			Logger.Error(this, "Caught "+e, e);
			Console.Error.WriteLine(e);
			e.PrintStackTrace();
			portNumber = -1;
		}
		
		config.Register("bindTo", "0.0.0.0", sortOrder++, true, true, "Node.bindTo", "Node.bindToLong", new NodeBindtoCallback(this));
		
		try {
			bindTo = new FreenetInetAddress(config.GetString("bindTo"), false);
			
		} catch (UnknownHostException e) {
			throw new NodeInitException(NodeInitException.EXIT_COULD_NOT_BIND_USM, "Invalid bindTo: "+config.GetString("bindTo"));
		}
		
		config.Register("testingDropPacketsEvery", 0, sortOrder++, true, false, "Node.dropPacketEvery", "Node.dropPacketEveryLong",
				new IntCallback_Anon2(this), false);
		dropProbability = config.GetInt("testingDropPacketsEvery"); 
		
		config.Register("oneConnectionPerIP", isOpennet, sortOrder++, true, false,
				(isOpennet ? "OpennetManager" : "Node") + ".oneConnectionPerIP",
				(isOpennet ? "OpennetManager" : "Node") + ".oneConnectionPerIPLong",
				new BooleanCallback_Anon1(this));
		oneConnectionPerAddress = config.GetBoolean("oneConnectionPerIP");
		
		if(isOpennet) {
			securityLevels.AddNetworkThreatLevelListener(new SecurityLevelListener_Anon1(this));
		}
		
		config.Register("alwaysAllowLocalAddresses", !isOpennet, sortOrder++, true, false, "Node.alwaysAllowLocalAddresses", "Node.alwaysAllowLocalAddressesLong",
				new BooleanCallback_Anon2(this));
		alwaysAllowLocalAddresses = config.GetBoolean("alwaysAllowLocalAddresses");
		
		config.Register("assumeNATed", true, sortOrder++, true, true, "Node.assumeNATed", "Node.assumeNATedLong", new BooleanCallback_Anon3(this));
		assumeNATed = config.GetBoolean("assumeNATed");
		
		// Include local IPs in noderef file
		
		config.Register("includeLocalAddressesInNoderefs", !isOpennet, sortOrder++, true, false, "NodeIPDectector.inclLocalAddress", "NodeIPDectector.inclLocalAddressLong", new BooleanCallback_Anon4(this));
		
		includeLocalAddressesInNoderefs = config.GetBoolean("includeLocalAddressesInNoderefs");
		
		// enable/disable Padding of outgoing packets (won't affect auth-packets)
		
		config.Register("paddDataPackets", true, sortOrder++, true, false, "Node.paddDataPackets", "Node.paddDataPacketsLong", new BooleanCallback_Anon5(this));
		
		paddDataPackets = config.GetBoolean("paddDataPackets");
	}

	/** The number of config options i.e. the amount to increment sortOrder by */
	public const int OPTION_COUNT = 3;
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void Starting(NodeCrypto crypto2) {
		if(crypto != null) throw new InvalidOperationException("Replacing existing NodeCrypto "+crypto+" with "+crypto2);
		crypto = crypto2;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void Started(NodeCrypto crypto2) {
		if(crypto != null) throw new InvalidOperationException("Replacing existing NodeCrypto "+crypto+" with "+crypto2);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void MaybeStarted(NodeCrypto crypto2) {

	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] internal virtual void Stopping(NodeCrypto crypto2) {
		crypto = null;
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetPort() {
		return portNumber;
	}
	
	public partial class NodeBindtoCallback : StringCallback  {
	internal NodeCryptoConfig outer;
	internal NodeBindtoCallback(NodeCryptoConfig outer) { this.outer = outer; }

		
		public override string Get() {
			return outer.bindTo.ToString();
		}
		
		public override void Set(string val) {
			if(val.JEquals(Get())) return;
			// FIXME why not? Can't we use freenet.io.NetworkInterface like everywhere else, just adapt it for UDP?
			throw new InvalidConfigValueException("Cannot be updated on the fly");
		}
		public override bool IsReadOnly() {
			return true;
		}
		public string JGet() => Get();
}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual FreenetInetAddress GetBindTo() {
		return bindTo;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SetPort(int port) {
		portNumber = port;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int GetDropProbability() {
		return dropProbability;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool OneConnectionPerAddress() {
		return oneConnectionPerAddress;
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual bool AlwaysAllowLocalAddresses() {
		return alwaysAllowLocalAddresses;
	}

	public virtual bool AlwaysHandshakeAggressively() {
		return assumeNATed;
	}
	
	public virtual bool IncludeLocalAddressesInNoderefs() {
		return includeLocalAddressesInNoderefs;
	}
	
	public virtual bool PaddDataPackets() {
		return paddDataPackets;
	}

	public partial class IntCallback_Anon1 : IntCallback {
	internal NodeCryptoConfig outer;

		internal IntCallback_Anon1(NodeCryptoConfig outer) : base() { this.outer = outer; }

			public override int Get() {
				lock (typeof(NodeCryptoConfig)) {
					if(outer.crypto != null)
						outer.portNumber = outer.crypto.GetPortNumber();
					return outer.portNumber;
				}
			}
			public override void Set(int val) {
				
				if(outer.portNumber < -1 || outer.portNumber == 0 || outer.portNumber > 65535) {
					throw new InvalidConfigValueException("Invalid port number");
				}
				
				
				lock (typeof(NodeCryptoConfig)) {
					if(outer.portNumber == val) return;
					// FIXME implement on the fly listenPort changing
					// Note that this sort of thing should be the exception rather than the rule!!!!
					if(outer.crypto != null)
						throw new InvalidConfigValueException("Switching listenPort on the fly not yet supported");
					outer.portNumber = val;
				}
			}
			public override bool IsReadOnly() {
				        return true;
			        }		
		
		public int JGet() => Get();
}

	public partial class IntCallback_Anon2 : IntCallback {
	internal NodeCryptoConfig outer;

		internal IntCallback_Anon2(NodeCryptoConfig outer) : base() { this.outer = outer; }


					public override int Get() {
						lock (outer) {
							return outer.dropProbability;
						}
					}

					public override void Set(int val) {
						if(val < 0) throw new InvalidConfigValueException("testingDropPacketsEvery must not be negative");
						lock (outer) {
							if(val == outer.dropProbability) return;
							outer.dropProbability = val;
							if(outer.crypto == null) return;
						}
						outer.crypto.OnSetDropProbability(val);
					}		
			
		
		public int JGet() => Get();
}

	public partial class BooleanCallback_Anon1 : BooleanCallback {
	internal NodeCryptoConfig outer;

		internal BooleanCallback_Anon1(NodeCryptoConfig outer) : base() { this.outer = outer; }


					public override bool Get() {
						lock (outer) {
							return outer.oneConnectionPerAddress;
						}
					}

					public override void Set(bool val) {
						lock (outer) {
							outer.oneConnectionPerAddress = val;
						}
					}
			
		
		public bool JGet() => Get();
}

	public partial class SecurityLevelListener_Anon1 : ISecurityLevelListener<NETWORK_THREAT_LEVEL> {
	internal NodeCryptoConfig outer;

		internal SecurityLevelListener_Anon1(NodeCryptoConfig outer) { this.outer = outer; }


				public virtual void OnChange(NETWORK_THREAT_LEVEL oldLevel, NETWORK_THREAT_LEVEL newLevel) {
					// Might be useful for nodes on the same NAT etc, so turn it off for LOW. Otherwise is sensible.
					// It's always off on darknet, since we can reasonably expect to know our peers, even if we are paranoid
					// about them!
					if(newLevel == NETWORK_THREAT_LEVEL.LOW)
						outer.oneConnectionPerAddress = false;
					if(oldLevel == NETWORK_THREAT_LEVEL.LOW)
						outer.oneConnectionPerAddress = true;
				}
				
			
	}

	public partial class BooleanCallback_Anon2 : BooleanCallback {
	internal NodeCryptoConfig outer;

		internal BooleanCallback_Anon2(NodeCryptoConfig outer) : base() { this.outer = outer; }


					public override bool Get() {
						lock (outer) {
							return outer.alwaysAllowLocalAddresses;
						}
					}

					public override void Set(bool val) {
						lock (outer) {
							outer.alwaysAllowLocalAddresses = val;
						}
					}			
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon3 : BooleanCallback {
	internal NodeCryptoConfig outer;

		internal BooleanCallback_Anon3(NodeCryptoConfig outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.assumeNATed;
			}

			public override void Set(bool val) {
				outer.assumeNATed = val;
			}		
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon4 : BooleanCallback {
	internal NodeCryptoConfig outer;

		internal BooleanCallback_Anon4(NodeCryptoConfig outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.includeLocalAddressesInNoderefs;
			}

			public override void Set(bool val) {
				outer.includeLocalAddressesInNoderefs = val;
			}
		
		public bool JGet() => Get();
}

	public partial class BooleanCallback_Anon5 : BooleanCallback {
	internal NodeCryptoConfig outer;

		internal BooleanCallback_Anon5(NodeCryptoConfig outer) : base() { this.outer = outer; }


			public override bool Get() {
				return outer.paddDataPackets;
			}

			public override void Set(bool val) {
				if (val.JEquals(Get()))
					        return;
				outer.paddDataPackets = val;
			}
		
		public bool JGet() => Get();
}
}
