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
 * Local file browser for the content filter toadlet.
 */
public partial class LocalFileFilterToadlet : LocalFileBrowserToadlet {
    public const string PATH = "/filter-browse/";
    public const string POST_TO = "/filterfile/";
    
    public LocalFileFilterToadlet(NodeClientCore core, IHighLevelSimpleClient highLevelSimpleClient) : base(core, highLevelSimpleClient) {
    }
    
    public override string Path() {
        return PATH;
    }
    
    protected internal override string PostTo() {
        return POST_TO;
    }
    
    protected internal override bool AllowedDir(FileInfo path) {
        return core.AllowUploadFrom(path);
    }
    
    protected internal override void CreateSelectFileButton(HTMLNode node, string absolutePath, HTMLNode persistence) {
        node.AddChild("input",
                new string[] { "type", "name", "value" }, 
                new string[] { "submit", selectFile, ContentFilterToadlet.L10n("selectFile") });
        node.AddChild("input",
                new string[] { "type", "name", "value" }, 
                new string[] { "hidden", FilenameField(), absolutePath });
        node.AddChild(persistence);
    }
    
    protected internal override void CreateSelectDirectoryButton(HTMLNode node, string absolutePath, HTMLNode persistence) {
    }
    
    protected internal override Dictionary<string, string> PersistenceFields(Dictionary<string, string> set) {
        Dictionary<string, string> fieldPairs = new Dictionary<string, string>();
        string element = set.JGet("filter-operation");
        if (element != null) {
            fieldPairs.JPut("filter-operation", element);
        }
        element = set.JGet("result-handling");
        if (element != null) {
            fieldPairs.JPut("result-handling", element);
        }
        element = set.JGet("mime-type");
        if (element != null) {
            fieldPairs.JPut("mime-type", element);
        }
        return fieldPairs;
    }
    
    protected internal override string StartingDir() {
        return DefaultUploadDir();
    }
}
