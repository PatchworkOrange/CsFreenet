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

namespace Freenet.Clients.Http;

public partial class DarknetAddRefToadlet : Toadlet {

	private readonly Freenet.Node.Node node;
	private readonly DarknetConnectionsToadlet friendsToadlet;
	
	protected internal DarknetAddRefToadlet(Freenet.Node.Node n, IHighLevelSimpleClient client, DarknetConnectionsToadlet friendsToadlet) : base(client) {
		this.node = n;
		this.friendsToadlet = friendsToadlet;
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
        if(!ctx.CheckFullAccess(this))
            return;
		
		string path = uri.GetPath();
		if(path.JEndsWith(NodeFile.InstallerWindows.GetFilename())) {
			FileInfo installer = node.GetNodeUpdater().GetInstallerWindows();
			if(installer != null) {
				FileBucket bucket = new FileBucket(installer, true, false, false, false);
				this.WriteReply(ctx, 200, "application/x-msdownload", "OK", bucket);
				return;
			}
		}
		
		if(path.JEndsWith(NodeFile.InstallerNonWindows.GetFilename())) {
			FileInfo installer = node.GetNodeUpdater().GetInstallerNonWindows();
			if(installer != null) {
				FileBucket bucket = new FileBucket(installer, true, false, false, false);
				this.WriteReply(ctx, 200, "application/x-java-archive", "OK", bucket);
				return;
			}
		}
		
		PageMaker pageMaker = ctx.GetPageMaker();
		
		PageNode page = pageMaker.GetPageNode(L10n("title"), ctx);
		HTMLNode contentNode = page.GetContentNode();
		
		contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
		
		HTMLNode boxContent = pageMaker.GetInfobox("infobox-information", L10n("explainBoxTitle"), contentNode, "darknet-explanations", true);
		boxContent.AddChild("p", L10n("explainBox1"));
		boxContent.AddChild("p", L10n("explainBox2"));
				
		FileInfo installer_1 = node.GetNodeUpdater().GetInstallerWindows();
		string shortFilename = NodeFile.InstallerWindows.GetFilename();
		
		HTMLNode p = boxContent.AddChild("p");
		
		if(installer_1 != null)
			NodeL10n.GetBase().AddL10nSubstitution(p, "DarknetAddRefToadlet.explainInstallerWindows", new string[] { "filename", "get-windows" },
					new HTMLNode[] { HTMLNode.Text(installer_1.GetCanonicalPath()), HTMLNode.Link(Path()+shortFilename) });
		else
			NodeL10n.GetBase().AddL10nSubstitution(p, "DarknetAddRefToadlet.explainInstallerWindowsNotYet", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link("/"+node.GetNodeUpdater().GetInstallerWindowsURI().ToString()) });
		
		installer_1 = node.GetNodeUpdater().GetInstallerNonWindows();
		shortFilename = NodeFile.InstallerNonWindows.GetFilename();
		
		boxContent.AddChild("#", " ");
		
		p = boxContent.AddChild("p");
		
		if(installer_1 != null)
			NodeL10n.GetBase().AddL10nSubstitution(p, "DarknetAddRefToadlet.explainInstallerNonWindows", new string[] { "filename", "get-nonwindows", "shortfilename" },
					new HTMLNode[] { HTMLNode.Text(installer_1.GetCanonicalPath()), HTMLNode.Link(Path()+shortFilename), HTMLNode.Text(shortFilename) });
		else
			NodeL10n.GetBase().AddL10nSubstitution(p, "DarknetAddRefToadlet.explainInstallerNonWindowsNotYet", new string[] { "link", "shortfilename" }, new HTMLNode[] { HTMLNode.Link("/"+node.GetNodeUpdater().GetInstallerNonWindowsURI().ToString()), HTMLNode.Text(shortFilename) });
			
		
		ConnectionsToadlet.DrawAddPeerBox(contentNode, ctx, false, friendsToadlet.Path());
		
		friendsToadlet.DrawNoderefBox(contentNode, GetNoderef());
		
		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	protected internal virtual SimpleFieldSet GetNoderef() {
		return node.ExportDarknetPublicFieldSet();
	}
	
	private static string L10n(string @string) {
		return NodeL10n.GetBase().GetString("DarknetAddRefToadlet."+@string);
	}

	internal const string PATH = "/addfriend/";

	public override string Path() {
		return PATH;
	}
}
