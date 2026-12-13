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

/**
 * Static Toadlet.
 * Serve up static files
 */
public partial class StaticToadlet : Toadlet {
	internal StaticToadlet() : base(null) {
	}
	
	public const string ROOT_URL = "/static/";
	public const string ROOT_PATH = "staticfiles/";
	public const string OVERRIDE = "override/";
	public static readonly string OVERRIDE_URL = ROOT_URL + OVERRIDE;
	
	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {
		string path = uri.GetPath();
		
		if (!path.JStartsWith(ROOT_URL)) {
			// we should never get any other path anyway
			return;
		}
		try {
			path = path.JSubstring(ROOT_URL.Length);
		} catch (ArgumentOutOfRangeException ioobe) {
			this.SendErrorPage(ctx, 404, L10n("pathNotFoundTitle"), L10n("pathNotFound"));
			return;
		}
		
		// be very strict about what characters we allow in the path, since
		if (!path.JMatches("^[A-Za-z0-9\\._\\/\\-]*$") || path.JContains("..")) {
			this.SendErrorPage(ctx, 404, L10n("pathNotFoundTitle"), L10n("pathInvalidChars"));
			return;
		}
		
		if(path.JStartsWith(OVERRIDE)) {
			FileInfo f = this.container.GetOverrideFile();
			if(f == null || (!f.JExists()) || (f.IsDirectory()) || (!f.IsFile())) {
				this.SendErrorPage(ctx, 404, L10n("pathNotFoundTitle"), L10n("pathInvalidChars"));
				return;
			}
			f = f.GetAbsoluteFile();
			if(f == null || (!f.JExists()) || (f.IsDirectory()) || (!f.IsFile())) {
				this.SendErrorPage(ctx, 404, L10n("pathNotFoundTitle"), L10n("pathInvalidChars"));
				return;
			}
			FileInfo parent = f.GetParentFile();
			// Basic sanity check.
			// Prevents user from specifying root dir.
			// They can still shoot themselves in the foot, but only when developing themes/using custom themes.
			// Because of the .. check above, any malicious thing cannot break out of the dir anyway.
			if(parent.GetParentFile() == null) {
				this.SendErrorPage(ctx, 404, L10n("pathNotFoundTitle"), L10n("pathInvalidChars"));
				return;
			}
			FileInfo from = JavaIO.NewFile(parent, path.JSubstring(OVERRIDE.Length));
			if((!from.JExists()) && (!from.IsFile())) {
				this.SendErrorPage(ctx, 404, L10n("pathNotFoundTitle"), L10n("pathInvalidChars"));
				return;
			}
			try {
				FileBucket fb = new FileBucket(from, true, false, false, false);
				ctx.SendReplyHeadersStatic(200, "OK", null, DefaultMIMETypes.GuessMIMEType(path, false), fb.Size(), new JavaDate(Java.CurrentTimeMillis() - 1000)); // Already expired, we want it to reload it.
				ctx.WriteData(fb);
				return;
			} catch (IOException e) {
				// Not strictly accurate but close enough
				this.SendErrorPage(ctx, 404, L10n("pathNotFoundTitle"), L10n("pathNotFound"));
				return;
			}
		}
		
		Stream strm = GetType().GetResourceAsStream(ROOT_PATH+path);
		if (strm == null) {
			this.SendErrorPage(ctx, 404, L10n("pathNotFoundTitle"), L10n("pathNotFound"));
			return;
		}
		IBucket data = ctx.GetBucketFactory().MakeBucket(strm.Available());
		Stream os = data.GetOutputStream();
		try {
		byte[] cbuf = new byte[4096];
		while(true) {
			int r = strm.JRead(cbuf);
			if(r == -1) break;
			os.Write(cbuf, 0, r);
		}
		} finally {
			strm.Close();
			os.Close();
		}
		
		URL url = GetType().GetResource(ROOT_PATH+path);
		JavaDate mTime = GetUrlMTime(url);
		
		ctx.SendReplyHeadersStatic(200, "OK", null, DefaultMIMETypes.GuessMIMEType(path, false), data.Size(), mTime);

		ctx.WriteData(data);
	}
	
	/**
	 * Try to find the modification time for a URL, or return null if not possible
	 * We usually load our resources from the JAR, or possibly from a file in some setups, so we check the modification time of
	 * the JAR for resources in a jar and the mtime for files.
	 */
	private JavaDate GetUrlMTime(URL url) {
		if (url.GetProtocol().JEquals("resource")) {
			return new JavaDate(JavaResources.ResourcesMTimeMillis());
		} else if (url.GetProtocol().JEquals("jar")) {
			FileInfo f = new FileInfo(url.GetPath().JSubstring(0, url.GetPath().JIndexOf('!')));
			return new JavaDate(f.LastModified());
		} else if (url.GetProtocol().JEquals("file")) {
			FileInfo f = new FileInfo(url.GetPath());
			return new JavaDate(f.LastModified());
		} else {
			return null;
		}
	}
	
	private string L10n(string key) {
		return NodeL10n.GetBase().GetString("StaticToadlet."+key);
	}

	public override string Path() {
		return ROOT_URL;
	}

	/** Do we have a specific static file? Note that override files are not 
	 * supported here as it is a static method.
	 * @param The path to the file, relative to the staticfiles directory.
	 */
	public static bool HaveFile(string path) {
		URL url = typeof(StaticToadlet).GetResource(ROOT_PATH+path);
		return url != null;
	}

}
