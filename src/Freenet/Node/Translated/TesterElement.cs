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

namespace Freenet.Clients.Http.Updateableelements;

/** A pushed element that counts up every second. Only for testing purposes. */
public partial class TesterElement : BaseUpdateableElement {

	private int		status	= 0;

	private int		maxStatus;

	internal IToadletContext	ctx;

	internal JavaTimer			t;

	internal string	id;

	public TesterElement(IToadletContext ctx, string id, int max) : base("div","style","float:left;", ctx) {
		this.id = id;
		this.ctx = ctx;
		this.maxStatus = max;
		Init(true);
		t = new JavaTimer(true);
		t.ScheduleAtFixedRate(new TimerTask_Anon1(this), 0, 1000);
	}

	public virtual void Update() {
		status++;
		if (status >= maxStatus) {
			t.Cancel();
		}
		((SimpleToadletServer) ctx.GetContainer()).GetPushDataManager().UpdateElement(GetUpdaterId(ctx.GetUniqueId()));
	}

	public override void Dispose() {
		t.Cancel();
	}

	public override string GetUpdaterId(string requestId) {
		return GetId(requestId,id);
	}
	
	public static string GetId(string requestId,string id){
		return Base64.EncodeStandardUTF8(("test:" + requestId + "id:" + id+"gndfjkghghdfukggherugbdfkutg54ibngjkdfgyisdhiterbyjhuyfghdightw7i4tfgsdgo;dfnghsdbfuiyfgfoinfsdbufvwte4785tu4kgjdfnzukfbyfhe48e54gjfdjgbdruserigbfdnvbxdio;fherigtuseofjuodsvbyfhsd8ofghfio;"));
	}

	public override string GetUpdaterType() {
		return UpdaterConstants.REPLACER_UPDATER;
	}

	public override void UpdateState(bool initial) {
		children.Clear();
		AddChild(new HTMLNode("img", "src","/imagecreator/?text="+status+"&width="+Math.Min(status+30,300)+"&height="+Math.Min(status+30,300)));
	}


	public partial class TimerTask_Anon1 : TimerTask {
	internal TesterElement outer;

		internal TimerTask_Anon1(TesterElement outer) : base() { this.outer = outer; }


			public override void Run() {
				outer.Update();
			}
		
	}
}
