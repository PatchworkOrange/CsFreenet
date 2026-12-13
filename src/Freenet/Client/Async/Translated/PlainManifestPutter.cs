using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Client.Filter;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Client.Async;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * <P>plain/dumb manifest putter: every file item is a redirect (no containers at all)
 * 
 * <P>default doc:<BR>
 * defaultName is just the name, without any '/'!<BR>
 * each item &lt;defaultName&gt; is the default doc in the corresponding dir.
 */

public class PlainManifestPutter : BaseManifestPutter {
    private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(PlainManifestPutter));


	public PlainManifestPutter(IClientPutCallback clientCallback, IDictionary<string, object> manifestElements, short prioClass, FreenetURI target, string defaultName, InsertContext ctx, bool getCHKOnly,
			bool earlyEncode, bool persistent, byte [] forceCryptoKey, ClientContext context) : base(clientCallback, manifestElements, prioClass, target, defaultName, ctx, ClientPutter.RandomiseSplitfileKeys(target, ctx, persistent), forceCryptoKey, context) {
	}

	protected internal override void MakePutHandlers(IDictionary<string,object> manifestElements, string defaultName) {
		if(logDEBUG) Logger.Debug(this, "Root map : "+manifestElements.Size()+" elements");
		MakePutHandlers(GetRootBuilder(), manifestElements, defaultName);
	}
	
	private void MakePutHandlers(FreeFormBuilder builder, IDictionary<string, object> manifestElements, object defaultName) {
		foreach (KeyValuePair<string, object> entry in manifestElements) {
			string name = entry.GetKey();
			object o = entry.GetValue();
			if(o is IDictionary<string, object>) {
				IDictionary<string,object> subMap = (IDictionary<string,object>)o;
				builder.PushCurrentDir();
				builder.MakeSubDirCD(name);
				MakePutHandlers(builder, subMap, defaultName);
				builder.PopCurrentDir();
				if(logDEBUG) Logger.Debug(this, "Sub map for "+name+" : "+subMap.Size()+" elements");
			} else {
				Freenet.Support.Api.ManifestElement element = (Freenet.Support.Api.ManifestElement) o;
				builder.AddElement(name, element, name.JEquals(defaultName));
			}
		}
	}

    protected override void InnerOnResume(ClientContext context) {
        base.InnerOnResume(context);
        NotifyClients(context);
    }
}

