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
using FRIEND_TRUST = Freenet.Node.DarknetPeerNode.FRIEND_TRUST;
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
 * We have 3 basic security settings. The user chooses these in the first-time 
 * wizard, and can reconfigure them at any time. Each impacts on many other
 * config settings, changing their defaults and changing their values when the
 * security level changes, but the user can change those options independantly if
 * they do not change the security level. These options are important, and there
 * are explanations of every option for each setting. They have their own 
 * sub-page on the config toadlet. And the security levels are displayed on the
 * homepage as a useralert (instead of the opennet warning).
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 */
public partial class SecurityLevels {
	
	private readonly Freenet.Node.Node node;
	
	public partial class NETWORK_THREAT_LEVEL : JavaEnum<NETWORK_THREAT_LEVEL> {
	public static readonly NETWORK_THREAT_LEVEL LOW = new NETWORK_THREAT_LEVEL(0, "LOW");
	public static readonly NETWORK_THREAT_LEVEL NORMAL = new NETWORK_THREAT_LEVEL(1, "NORMAL");
	public static readonly NETWORK_THREAT_LEVEL HIGH = new NETWORK_THREAT_LEVEL(2, "HIGH");
	public static readonly NETWORK_THREAT_LEVEL MAXIMUM = new NETWORK_THREAT_LEVEL(3, "MAXIMUM");

	internal NETWORK_THREAT_LEVEL(int __ordinal, string __name) : base(__ordinal, __name) { }
 // paranoid - darknet only, turn off FOAF etc etc
		
		public static NETWORK_THREAT_LEVEL[] GetOpennetValues() {
			return new NETWORK_THREAT_LEVEL[] { LOW, NORMAL };
		}
		public static NETWORK_THREAT_LEVEL[] GetDarknetValues() {
			return new NETWORK_THREAT_LEVEL[] { HIGH, MAXIMUM };
		}
	}
	
	public partial class FRIENDS_THREAT_LEVEL : JavaEnum<FRIENDS_THREAT_LEVEL> {
	public static readonly FRIENDS_THREAT_LEVEL LOW = new FRIENDS_THREAT_LEVEL(0, "LOW");
	public static readonly FRIENDS_THREAT_LEVEL NORMAL = new FRIENDS_THREAT_LEVEL(1, "NORMAL");
	public static readonly FRIENDS_THREAT_LEVEL HIGH = new FRIENDS_THREAT_LEVEL(2, "HIGH");

	internal FRIENDS_THREAT_LEVEL(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	
	public partial class PHYSICAL_THREAT_LEVEL : JavaEnum<PHYSICAL_THREAT_LEVEL> {
	public static readonly PHYSICAL_THREAT_LEVEL LOW = new PHYSICAL_THREAT_LEVEL(0, "LOW");
	public static readonly PHYSICAL_THREAT_LEVEL NORMAL = new PHYSICAL_THREAT_LEVEL(1, "NORMAL");
	public static readonly PHYSICAL_THREAT_LEVEL HIGH = new PHYSICAL_THREAT_LEVEL(2, "HIGH");
	public static readonly PHYSICAL_THREAT_LEVEL MAXIMUM = new PHYSICAL_THREAT_LEVEL(3, "MAXIMUM");

	internal PHYSICAL_THREAT_LEVEL(int __ordinal, string __name) : base(__ordinal, __name) { }
}
	
	internal NETWORK_THREAT_LEVEL networkThreatLevel;
	internal FRIENDS_THREAT_LEVEL friendsThreatLevel;
	internal PHYSICAL_THREAT_LEVEL physicalThreatLevel;
	
	private MyCallback<NETWORK_THREAT_LEVEL> networkThreatLevelCallback;
	private MyCallback<PHYSICAL_THREAT_LEVEL> physicalThreatLevelCallback;
	
	public SecurityLevels(Freenet.Node.Node node, PersistentConfig config) {
		this.node = node;
		SubConfig myConfig = config.CreateSubConfig("security-levels");
		int sortOrder = 0;
		networkThreatLevelCallback = new MyCallback_Anon1(this);
		myConfig.Register("networkThreatLevel", "HIGH", sortOrder++, false, true, "SecurityLevels.networkThreatLevelShort", "SecurityLevels.networkThreatLevel", networkThreatLevelCallback);
		NETWORK_THREAT_LEVEL netLevel = NETWORK_THREAT_LEVEL.ValueOf(myConfig.GetString("networkThreatLevel"));
		if(myConfig.GetRawOption("networkThreatLevel") != null) {
			networkThreatLevel = netLevel;
		} else {
			// Call all the callbacks so that the config is consistent with the threat level.
			SetThreatLevel(netLevel);
		}
		// FIXME remove back compat
		string s = myConfig.GetRawOption("friendsThreatLevel");
		if(s != null) {
			friendsThreatLevel = ParseFriendsThreatLevel(s);
		} else {
			friendsThreatLevel = null;
		}
		physicalThreatLevelCallback = new MyCallback_Anon2(this);
		myConfig.Register("physicalThreatLevel", "NORMAL", sortOrder++, false, true, "SecurityLevels.physicalThreatLevelShort", "SecurityLevels.physicalThreatLevel", physicalThreatLevelCallback);
		PHYSICAL_THREAT_LEVEL physLevel = PHYSICAL_THREAT_LEVEL.ValueOf(myConfig.GetString("physicalThreatLevel"));
		if(myConfig.GetRawOption("physicalThreatLevel") != null) {
			physicalThreatLevel = physLevel;
		} else {
			// Call all the callbacks so that the config is consistent with the threat level.
			SetThreatLevel(physLevel);
		}
		
		myConfig.FinishedInitialization();
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddNetworkThreatLevelListener(ISecurityLevelListener<NETWORK_THREAT_LEVEL> listener) {
		networkThreatLevelCallback.AddListener(listener);
	}
	
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void AddPhysicalThreatLevelListener(ISecurityLevelListener<PHYSICAL_THREAT_LEVEL> listener) {
		physicalThreatLevelCallback.AddListener(listener);
	}
	
	public abstract partial class MyCallback<T> : StringCallback, IEnumerableOptionCallback {
	public abstract string[] GetPossibleValues();
	internal SecurityLevels outer;


		internal readonly List<ISecurityLevelListener<T>> listeners;
		
		internal MyCallback(SecurityLevels outer) { this.outer = outer;
			listeners = new List<ISecurityLevelListener<T>>();
		}
		
		public virtual void AddListener(ISecurityLevelListener<T> listener) {
			if(listeners.JContains(listener)) {
				Logger.Error(this, "Already have listener "+listener+" in "+this);
				return;
			}
			listeners.JAdd(listener);
		}
		
		public override void Set(string val) {
			T oldLevel = GetValue();
			SetValue(val);
			T newLevel = GetValue();
			OnSet(oldLevel, newLevel);
		}

		internal virtual void OnSet(T oldLevel, T newLevel) {
			foreach (ISecurityLevelListener<T> listener in listeners) {
				listener.OnChange(oldLevel, newLevel);
			}
		}

		protected internal abstract void SetValue(string val) ;

		protected internal abstract T GetValue();
		
	}

	public virtual NETWORK_THREAT_LEVEL GetNetworkThreatLevel() {
		return networkThreatLevel;
	}
	
	public virtual PHYSICAL_THREAT_LEVEL GetPhysicalThreatLevel() {
		return physicalThreatLevel;
	}
	
	public static NETWORK_THREAT_LEVEL ParseNetworkThreatLevel(string arg) {
		try {
			return NETWORK_THREAT_LEVEL.ValueOf(arg);
		} catch (ArgumentException e) {
			return null;
		}
	}
	
	private static FRIENDS_THREAT_LEVEL ParseFriendsThreatLevel(string arg) {
		try {
			return FRIENDS_THREAT_LEVEL.ValueOf(arg);
		} catch (ArgumentException e) {
			return null;
		}
	}
	
	public static PHYSICAL_THREAT_LEVEL ParsePhysicalThreatLevel(string arg) {
		try {
			return PHYSICAL_THREAT_LEVEL.ValueOf(arg);
		} catch (ArgumentException e) {
			return null;
		}
	}

	/**
	 * If changing to the new threat level is a potential problem, warn the user,
	 * and include a checkbox for confirmation.
	 * @param newThreatLevel
	 * @return
	 */
	public virtual HTMLNode GetConfirmWarning(NETWORK_THREAT_LEVEL newThreatLevel, string checkboxName) {
		if(newThreatLevel == networkThreatLevel)
			return null; // Not going to be changed.
		HTMLNode parent = new HTMLNode("div");
		if((newThreatLevel == NETWORK_THREAT_LEVEL.HIGH && networkThreatLevel != NETWORK_THREAT_LEVEL.MAXIMUM) || 
				newThreatLevel == NETWORK_THREAT_LEVEL.MAXIMUM) {
			if(node.GetPeers().GetDarknetPeers().Length == 0) {
				parent.AddChild("p", L10n("noFriendsWarning"));
				if(newThreatLevel == NETWORK_THREAT_LEVEL.MAXIMUM) {
					HTMLNode p = parent.AddChild("p");
					NodeL10n.GetBase().AddL10nSubstitution(p, "SecurityLevels.maximumNetworkThreatLevelWarning", new string[] { "bold" },
							new HTMLNode[] { HTMLNode.STRONG });
				}
				parent.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "checkbox", checkboxName, "off" }, L10n("noFriendsCheckbox"));
				return parent;
			} else if(node.GetPeers().CountConnectedDarknetPeers() == 0) {
				parent.AddChild("p", L10n("noConnectedFriendsWarning", "added", JavaString.ValueOf(node.GetPeers().GetDarknetPeers().Length)));
				if(newThreatLevel == NETWORK_THREAT_LEVEL.MAXIMUM) {
					HTMLNode p = parent.AddChild("p");
					NodeL10n.GetBase().AddL10nSubstitution(p, "SecurityLevels.maximumNetworkThreatLevelWarning", new string[] { "bold" },
							new HTMLNode[] { HTMLNode.STRONG });
				}
				parent.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "checkbox", checkboxName, "off" }, L10n("noConnectedFriendsCheckbox"));
				return parent;
			} else if(node.GetPeers().CountConnectedDarknetPeers() < 10) {
				parent.AddChild("p", L10n("fewConnectedFriendsWarning", new string[] { "connected", "added" }, new string[] { JavaString.ValueOf(node.GetPeers().CountConnectedDarknetPeers()), JavaString.ValueOf(node.GetPeers().GetDarknetPeers().Length)}));
				if(newThreatLevel == NETWORK_THREAT_LEVEL.MAXIMUM) {
					HTMLNode p = parent.AddChild("p");
					NodeL10n.GetBase().AddL10nSubstitution(p, "SecurityLevels.maximumNetworkThreatLevelWarning", new string[] { "bold" },
							new HTMLNode[] { HTMLNode.STRONG });
				}
				parent.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "checkbox", checkboxName, "off" }, L10n("fewConnectedFriendsCheckbox"));
				return parent;
			}
		} else if(newThreatLevel == NETWORK_THREAT_LEVEL.LOW) {
			parent.AddChild("p", L10n("networkThreatLevelLowWarning"));
			parent.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "checkbox", checkboxName, "off" }, L10n("networkThreatLevelLowCheckbox"));
			return parent;
		} // Don't warn on switching to NORMAL.
		if(newThreatLevel == NETWORK_THREAT_LEVEL.MAXIMUM) {
			HTMLNode p = parent.AddChild("p");
			NodeL10n.GetBase().AddL10nSubstitution(p, "SecurityLevels.maximumNetworkThreatLevelWarning", new string[] { "bold" },
					new HTMLNode[] { HTMLNode.STRONG });
			p.AddChild("#", " ");
			NodeL10n.GetBase().AddL10nSubstitution(p, "SecurityLevels.maxSecurityYouNeedFriends", new string[] { "bold" },
					new HTMLNode[] { HTMLNode.STRONG });
			parent.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "checkbox", checkboxName, "off" }, L10n("maximumNetworkThreatLevelCheckbox"));
			return parent;
		}
		return null;
	}
	
	private string L10n(string @string) {
		return NodeL10n.GetBase().GetString("SecurityLevels."+@string);
	}

	private string L10n(string @string, string pattern, string value) {
		return NodeL10n.GetBase().GetString("SecurityLevels."+@string, pattern, value);
	}

	private string L10n(string @string, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("SecurityLevels."+@string, patterns, values);
	}

	public virtual void SetThreatLevel(NETWORK_THREAT_LEVEL newThreatLevel) {
		if(newThreatLevel == null) throw new NullReferenceException();
		NETWORK_THREAT_LEVEL oldLevel;
		lock (this) {
            if(networkThreatLevel == newThreatLevel) return;
			oldLevel = networkThreatLevel;
			networkThreatLevel = newThreatLevel;
		}
		networkThreatLevelCallback.OnSet(oldLevel, newThreatLevel);
	}

	public virtual void SetThreatLevel(PHYSICAL_THREAT_LEVEL newThreatLevel) {
		if(newThreatLevel == null) throw new NullReferenceException();
		PHYSICAL_THREAT_LEVEL oldLevel;
		lock (this) {
		    if(physicalThreatLevel == newThreatLevel) return;
			oldLevel = physicalThreatLevel;
			physicalThreatLevel = newThreatLevel;
		}
		physicalThreatLevelCallback.OnSet(oldLevel, newThreatLevel);
	}
	
	public virtual void ResetPhysicalThreatLevel(PHYSICAL_THREAT_LEVEL level) {
		physicalThreatLevel = level;
	}

	public static string LocalisedName(NETWORK_THREAT_LEVEL newThreatLevel) {
		return NodeL10n.GetBase().GetString("SecurityLevels.networkThreatLevel.name."+newThreatLevel.Name());
	}
	
	public static string LocalisedName(PHYSICAL_THREAT_LEVEL newPhysicalLevel) {
		return NodeL10n.GetBase().GetString("SecurityLevels.physicalThreatLevel.name."+newPhysicalLevel.Name());
	}

	public virtual FRIEND_TRUST GetDefaultFriendTrust() {
		lock (this) {
			if(friendsThreatLevel == null) {
				Logger.Error(this, "Asking for default friend trust yet we have no friend security level!");
				return FRIEND_TRUST.NORMAL;
			}
			if(friendsThreatLevel == FRIENDS_THREAT_LEVEL.HIGH)
				return FRIEND_TRUST.LOW;
			if(friendsThreatLevel == FRIENDS_THREAT_LEVEL.NORMAL)
				return FRIEND_TRUST.NORMAL;
			else // friendsThreatLevel == FRIENDS_THREAT_LEVEL.LOW
				return FRIEND_TRUST.HIGH;
		}
	}

	public partial class MyCallback_Anon1 : MyCallback<NETWORK_THREAT_LEVEL> {
		internal MyCallback_Anon1(SecurityLevels outer) : base(outer) { }


			public override string Get() {
				lock (outer) {
					return outer.networkThreatLevel.Name();
				}
			}

			public override string[] GetPossibleValues() {
				NETWORK_THREAT_LEVEL[] values = NETWORK_THREAT_LEVEL.Values();
				string[] names = new string[values.Length];
				for(int i=0;i<names.Length;i++)
					names[i] = values[i].Name();
				return names;
			}

			protected internal override NETWORK_THREAT_LEVEL GetValue() {
				return outer.networkThreatLevel;
			}

			protected internal override void SetValue(string val) {
				NETWORK_THREAT_LEVEL newValue = ParseNetworkThreatLevel(val);
				if(newValue == null)
					throw new InvalidConfigValueException("Invalid value for network threat level: "+val);
				lock (outer) {
					outer.networkThreatLevel = newValue;
				}
			}

		
		public string JGet() => Get();
}

	public partial class MyCallback_Anon2 : MyCallback<PHYSICAL_THREAT_LEVEL> {
		internal MyCallback_Anon2(SecurityLevels outer) : base(outer) { }


			public override string Get() {
				lock (outer) {
					return outer.physicalThreatLevel.Name();
				}
			}

			public override string[] GetPossibleValues() {
				PHYSICAL_THREAT_LEVEL[] values = PHYSICAL_THREAT_LEVEL.Values();
				string[] names = new string[values.Length];
				for(int i=0;i<names.Length;i++)
					names[i] = values[i].Name();
				return names;
			}

			protected internal override PHYSICAL_THREAT_LEVEL GetValue() {
				return outer.physicalThreatLevel;
			}

			protected internal override void SetValue(string val) {
				PHYSICAL_THREAT_LEVEL newValue = PHYSICAL_THREAT_LEVEL.ValueOf(val);
				if(newValue != null)
					throw new InvalidConfigValueException("Invalid value for physical threat level: "+val);
				lock (outer) {
					outer.physicalThreatLevel = newValue;
				}
			}

		
		public string JGet() => Get();
}
}
