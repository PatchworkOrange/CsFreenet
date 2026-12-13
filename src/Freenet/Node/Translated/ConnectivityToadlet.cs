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
using Gap = Freenet.IO.AddressTrackerItem.Gap;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/* Copyright 2007 Freenet Project Inc.
 * This program is free software; you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation; either version 2 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA 02111-1307, USA.
 */
/**
 * Toadlet displaying information on the node's connectivity status.
 * Eventually this will include all information gathered by the node on its
 * connectivity from plugins, local IP detection, packet monitoring etc.
 * For the moment it's just a dump of the AddressTracker.
 * @author toad
 */
public partial class ConnectivityToadlet : Toadlet {
	
	private readonly Freenet.Node.Node node;

	protected internal ConnectivityToadlet(IHighLevelSimpleClient client, Freenet.Node.Node node) : base(client) {
		this.node = node;
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
		PageMaker pageMaker = ctx.GetPageMaker();
		
		PageNode page = pageMaker.GetPageNode(NodeL10n.GetBase().GetString("ConnectivityToadlet.title"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		/* add alert summary box */
		if(ctx.IsAllowedFullAccess())
			contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

		// our ports
		HTMLNode portInfobox = contentNode.AddChild("div", "class", "infobox infobox-normal");
		portInfobox.AddChild("div", "class", "infobox-header", L10nConn("nodePortsTitle"));
		HTMLNode portInfoboxContent = portInfobox.AddChild("div", "class", "infobox-content");
		HTMLNode portInfoList = portInfoboxContent.AddChild("ul");
		SimpleFieldSet fproxyConfig = node.GetConfig().JGet("fproxy").ExportFieldSet(true);
		SimpleFieldSet fcpConfig = node.GetConfig().JGet("fcp").ExportFieldSet(true);
		SimpleFieldSet tmciConfig = node.GetConfig().JGet("console").ExportFieldSet(true);
		portInfoList.AddChild("li", NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.darknetFnpPort", new string[] { "port" }, new string[] { JavaString.ValueOf(node.GetFNPPort()) }));
		int opennetPort = node.GetOpennetFNPPort();
		if(opennetPort > 0)
			portInfoList.AddChild("li", NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.opennetFnpPort", new string[] { "port" }, new string[] { JavaString.ValueOf(opennetPort) }));
		try {
			if(fproxyConfig.GetBoolean("enabled", false)) {
				portInfoList.AddChild("li", NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.fproxyPort", new string[] { "port" }, new string[] { JavaString.ValueOf(fproxyConfig.GetInt("port")) }));
			} else {
				portInfoList.AddChild("li", L10nConn("fproxyDisabled"));
			}
			if(fcpConfig.GetBoolean("enabled", false)) {
				portInfoList.AddChild("li", NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.fcpPort", new string[] { "port" }, new string[] { JavaString.ValueOf(fcpConfig.GetInt("port")) }));
			} else {
				portInfoList.AddChild("li", L10nConn("fcpDisabled"));
			}
			if(tmciConfig.GetBoolean("enabled", false)) {
				portInfoList.AddChild("li", NodeL10n.GetBase().GetString("DarknetConnectionsToadlet.tmciPort", new string[] { "port" }, new string[] { JavaString.ValueOf(tmciConfig.GetInt("port")) }));
			} else {
				portInfoList.AddChild("li", L10nConn("tmciDisabled"));
			}
		} catch (FSParseException e) {
			// ignore
		}
		
		// Add connection type box.
		
		node.GetIpDetector().AddConnectionTypeBox(contentNode);
		
		UdpSocketHandler[] handlers = node.GetPacketSocketHandlers();
		
		HTMLNode summaryContent = pageMaker.GetInfobox("#", NodeL10n.GetBase().GetString("ConnectivityToadlet.summaryTitle"), contentNode, "connectivity-summary", true);
		
		HTMLNode table = summaryContent.AddChild("table", "border", "0");
		
		foreach (UdpSocketHandler handler in handlers) {
			AddressTracker tracker = handler.GetAddressTracker();
			HTMLNode row = table.AddChild("tr");
			row.AddChild("td", handler.GetTitle());
			row.AddChild("td", AddressTracker.StatusString(tracker.GetPortForwardStatus()));
		}
		
		if(ctx.IsAdvancedModeEnabled()) {
		
		// One box per port
		
		string noreply = L10n("noreply");
		string local = L10n("local");
		string remote = L10n("remote");
		long now = Java.CurrentTimeMillis();
		
		foreach (UdpSocketHandler handler in handlers) {
			// Peers
			AddressTracker tracker = handler.GetAddressTracker();
			HTMLNode portsContent = pageMaker.GetInfobox("#", NodeL10n.GetBase().GetString("ConnectivityToadlet.byPortTitle", new string[] { "port", "status", "tunnelLength" }, new string[] { handler.GetTitle(), AddressTracker.StatusString(tracker.GetPortForwardStatus()), TimeUtil.FormatTime(tracker.GetLongestSendReceiveGap()) }), contentNode, "connectivity-port", false);
			PeerAddressTrackerItem[] items = tracker.GetPeerAddressTrackerItems();
			table = portsContent.AddChild("table");
			HTMLNode row = table.AddChild("tr");
			row.AddChild("th", L10n("addressTitle"));
			row.AddChild("th", L10n("sentReceivedTitle"));
			row.AddChild("th", L10n("localRemoteTitle"));
			row.AddChild("th", L10n("firstSendLeadTime"));
			row.AddChild("th", L10n("firstReceiveLeadTime"));
			for(int j=0;j<AddressTrackerItem.TRACK_GAPS;j++) {
				row.AddChild("th", " "); // FIXME is <th/> valid??
			}
			foreach (PeerAddressTrackerItem item in items) {
				row = table.AddChild("tr");
				// Address
				row.AddChild("td", item.peer.ToString());
				// Sent/received packets
				row.AddChild("td", item.PacketsSent() + "/ " + item.PacketsReceived());
				// Initiator: local/remote FIXME something more graphical e.g. colored cells
				row.AddChild("td", item.PacketsReceived() == 0 ? noreply :
						(item.WeSentFirst() ? local : remote));
				// Lead in time to first packet sent
				row.AddChild("td", TimeUtil.FormatTime(item.TimeFromStartupToFirstSentPacket()));
				// Lead in time to first packet received
				row.AddChild("td", TimeUtil.FormatTime(item.TimeFromStartupToFirstReceivedPacket()));
				Gap[] gaps = item.GetGaps();
				for(int k=0;k<AddressTrackerItem.TRACK_GAPS;k++) {
					row.AddChild("td", gaps[k].receivedPacketAt == 0 ? "" : 
						(TimeUtil.FormatTime(gaps[k].gapLength)+" @ "+TimeUtil.FormatTime(now - gaps[k].receivedPacketAt)+" ago" /* fixme l10n */));
				}
			}

			// IPs
			portsContent = pageMaker.GetInfobox("#", NodeL10n.GetBase().GetString("ConnectivityToadlet.byIPTitle", new string[] { "ip", "status", "tunnelLength" }, new string[] { handler.GetTitle(), AddressTracker.StatusString(tracker.GetPortForwardStatus()), TimeUtil.FormatTime(tracker.GetLongestSendReceiveGap()) }), contentNode, "connectivity-ip", false);
			InetAddressAddressTrackerItem[] ipItems = tracker.GetInetAddressTrackerItems();
			table = portsContent.AddChild("table");
			row = table.AddChild("tr");
			row.AddChild("th", L10n("addressTitle"));
			row.AddChild("th", L10n("sentReceivedTitle"));
			row.AddChild("th", L10n("localRemoteTitle"));
			row.AddChild("th", L10n("firstSendLeadTime"));
			row.AddChild("th", L10n("firstReceiveLeadTime"));
			for(int j=0;j<AddressTrackerItem.TRACK_GAPS;j++) {
				row.AddChild("th", " "); // FIXME is <th/> valid??
			}
			foreach (InetAddressAddressTrackerItem item in ipItems) {
				row = table.AddChild("tr");
				// Address
				row.AddChild("td", item.addr.ToString());
				// Sent/received packets
				row.AddChild("td", item.PacketsSent() + "/ " + item.PacketsReceived());
				// Initiator: local/remote FIXME something more graphical e.g. colored cells
				row.AddChild("td", item.PacketsReceived() == 0 ? noreply :
						(item.WeSentFirst() ? local : remote));
				// Lead in time to first packet sent
				row.AddChild("td", TimeUtil.FormatTime(item.TimeFromStartupToFirstSentPacket()));
				// Lead in time to first packet received
				row.AddChild("td", TimeUtil.FormatTime(item.TimeFromStartupToFirstReceivedPacket()));
				Gap[] gaps = item.GetGaps();
				for(int k=0;k<AddressTrackerItem.TRACK_GAPS;k++) {
					row.AddChild("td", gaps[k].receivedPacketAt == 0 ? "" : 
						(TimeUtil.FormatTime(gaps[k].gapLength)+" @ "+TimeUtil.FormatTime(now - gaps[k].receivedPacketAt)+" ago" /* fixme l10n */));
				}
			}

		}
		
		}
		
		WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}
	
	private string L10nConn(string @string) {
		return NodeL10n.GetBase().GetString("DarknetConnectionsToadlet."+@string);
	}

	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("ConnectivityToadlet."+key);
	}

	public const string PATH = "/connectivity/";
	
	public override string Path() {
		return PATH;
	}
}
