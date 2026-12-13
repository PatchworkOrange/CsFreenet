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

namespace Freenet.Node.UserAlerts;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class UpdatedVersionAvailableUserAlert : AbstractUserAlert {
	private readonly NodeUpdateManager updater;

	public UpdatedVersionAvailableUserAlert(NodeUpdateManager updater) : base(false, null, null, null, null, (short) 0, false, NodeL10n.GetBase().GetString("UserAlert.hide"), false, null) {
		this.updater = updater;
	}
	
	public override string GetTitle() {
		return L10n("title");
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("UpdatedVersionAvailableUserAlert."+key);
	}

	private string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("UpdatedVersionAvailableUserAlert."+key, pattern, value);
	}

	private string L10n(string key, string[] patterns, string[] values) {
		return NodeL10n.GetBase().GetString("UpdatedVersionAvailableUserAlert."+key, patterns, values);
	}

	public override string GetText() {
		
		UpdateThingy ut = CreateUpdateThingy();

		StringBuilder sb = new StringBuilder();
		
		sb.Append(ut.firstBit);
		
		if(ut.formText != null) {
			sb.Append(" <form action=\"/\" method=\"post\"><input type=\"submit\" name=\"update\" value=\"");
			sb.Append(ut.formText);
			sb.Append("\" /></form>");
		}
		
		return sb.ToString();
	}
	
	public override string GetShortText() {
		if(!updater.IsArmed()) {
			if(updater.CanUpdateNow()) {
				return L10n("shortReadyNotArmed");
			} else {
				return L10n("shortNotReadyNotArmed");
			}
		} else {
			return L10n("shortArmed");
		}
	}

	public partial class UpdateThingy {
		public UpdateThingy(string first, string form) {
			this.firstBit = first;
			this.formText = form;
		}
		internal string firstBit;
		internal string formText;
	}
	
	public override HTMLNode GetHTMLText() {
		
		UpdateThingy ut = CreateUpdateThingy();
		
		HTMLNode alertNode = new HTMLNode("div");
		
		alertNode.AddChild("#", ut.firstBit);
		
		if(ut.formText != null) {
			alertNode.AddChild("form", new string[] { "action", "method" }, new string[] { "/", "post" }).AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "update", ut.formText });
			alertNode.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "hidden", "formPassword", updater.GetNode().GetClientCore().GetFormPassword() });
		}

		int version;
		if (updater.HasNewMainJar()) {
			version = updater.NewMainJarVersion();
		} else if (updater.FetchingNewMainJar()) {
			version = updater.FetchingNewMainJarVersion();
		} else {
			Logger.Minor(this, "Showing version available notification but not fetching or fetched.");
			// Fallback
			version = updater.GetMainVersion();
		}
		updater.AddChangelogLinks(version, alertNode);
		
		updater.RenderProgress(alertNode);
		
		return alertNode;
	}
	
	private UpdateThingy CreateUpdateThingy() {
		StringBuilder sb = new StringBuilder();
		sb.Append(L10n("notLatest"));
		sb.Append(' ');
		
		if(updater.IsArmed() && updater.InFinalCheck()) {
			sb.Append(L10n("finalCheck", new string[] { "count", "max", "time" }, 
					new string[] { JavaString.ValueOf(updater.GetRevocationDNFCounter()), 
						JavaString.ValueOf(RevocationChecker.REVOCATION_DNF_MIN), TimeUtil.FormatTime(updater.TimeRemainingOnCheck()) }));
			sb.Append(' ');
		} else if(updater.IsArmed()) {
			sb.Append(L10n("armed"));
		} else {
			string formText;
			if(updater.CanUpdateNow()) {
				if(updater.HasNewMainJar()) {
					sb.Append(L10n("downloadedNewJar", "version", JavaString.ValueOf(updater.NewMainJarVersion())));
					sb.Append(' ');
				}
				if(updater.CanUpdateImmediately()) {
					sb.Append(L10n("clickToUpdateNow"));
					formText = L10n("updateNowButton");
				} else {
					sb.Append(L10n("clickToUpdateASAP"));
					formText = L10n("updateASAPButton");
				}
			} else {
				if(updater.FetchingFromUOM())
					sb.Append(L10n("fetchingUOM", "updateScript", GetUpdateScriptName()));
				else {
					bool fetchingNew = updater.FetchingNewMainJar();
					if(fetchingNew) {
						sb.Append(L10n("fetchingNewNode", "nodeVersion", JavaString.ValueOf(updater.FetchingNewMainJarVersion())));
					}
				}
				sb.Append(" ");
				sb.Append(L10n("updateASAPQuestion"));
				formText = L10n("updateASAPButton");
			}
			
			if(updater.GetNode().UpdateIsUrgent()) {
				sb.Append(" ");
				sb.Append(L10n("updateIsUrgent"));
			}
			
			if(updater.BrokenDependencies()) {
				sb.Append(" ");
				sb.Append(L10n("brokenDependencies", "version", JavaString.ValueOf(updater.NewMainJarVersion())));
			}
			
			return new UpdateThingy(sb.ToString(), formText);
		}
		
		return new UpdateThingy(sb.ToString(), null);
	}

	private string GetUpdateScriptName() {
		string name;
		if(JavaFile.separatorChar == '\\') {
			name = "update.cmd";
		} else {
			name = "update.sh";
		}
		FileInfo f = JavaIO.NewFile(updater.GetNode().GetNodeDir(), name);
		if(f.JExists()) return f.ToString();
		f = JavaIO.NewFile(JavaIO.NewFile(updater.GetNode().GetNodeDir(), "bin"), name);
		if(f.JExists()) return f.ToString();
		return name;
	}

	public override short GetPriorityClass() {
		Freenet.Node.Node node = updater.GetNode();
		if(node.UpdateIsUrgent())
			return IUserAlert.CRITICAL_ERROR;
		if(updater.InFinalCheck() || updater.CanUpdateNow() || !updater.IsArmed())
			return IUserAlert.ERROR;
		else
			return IUserAlert.MINOR;
	}
	
	public override bool IsValid() {
		return updater.IsEnabled() && (!updater.IsBlown()) && 
			(updater.FetchingNewMainJar() || updater.HasNewMainJar() || updater.FetchingFromUOM());
	}
	
	public override void IsValid(bool b){
		// Ignore
	}
	
}
