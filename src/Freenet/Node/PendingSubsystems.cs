// Subsystems that Node and NodeClientCore create but which are not converted yet: FCP, the web
// interface (FProxy and its toadlets, bookmarks, the wizard), plugins, the auto-updater, the text
// mode client interface and the client-layer persister. Each type here has only the members the
// node code calls, with inert behaviour (nothing is started, nothing is served); they are replaced
// by the real classes when those packages are converted.


namespace Freenet.Node.Updater
{
    /// <summary>
    /// The parts of the updater the web interface uses. The updater itself (fetching and
    /// deploying new builds) is not ported; this always uses the default update key.
    /// </summary>
    public partial class NodeUpdateManager
    {
        public static readonly string UPDATE_URI = "USK@rW3wdla3fvFIBcMyl1xyd8umjiQQaZaQ-UqaZQCDOMQ,FfihUHiGuHNgNchv5paweQV5oHD0k4~MdlS-eNXcDF0,AQACAAE/jar/" + Freenet.Node.Version.BuildNumber();

        private Freenet.Node.Node? node;
        private Freenet.Keys.FreenetURI? updateURI;

        public static NodeUpdateManager MaybeCreate(Freenet.Node.Node node, Freenet.Config.Config config)
        {
            var m = new NodeUpdateManager { node = node };
            m.updateURI = new Freenet.Keys.FreenetURI(UPDATE_URI).SetSuggestedEdition(Freenet.Node.Version.BuildNumber());
            return m;
        }

        private FileInfo? Existing(NodeFile f)
        {
            if (node == null) return null;
            FileInfo fi = f.GetFile(node);
            fi.Refresh();
            return fi.Exists && fi.Length > 0 ? fi : null;
        }

        public FileInfo? GetInstallerWindows() => Existing(NodeFile.InstallerWindows);

        public FileInfo? GetInstallerNonWindows() => Existing(NodeFile.InstallerNonWindows);

        public Freenet.Keys.FreenetURI GetSeednodesURI() => updateURI!.SskForUSK().SetDocName("seednodes-" + Freenet.Node.Version.BuildNumber());

        public Freenet.Keys.FreenetURI GetInstallerNonWindowsURI() => updateURI!.SskForUSK().SetDocName("installer-" + Freenet.Node.Version.BuildNumber());

        public Freenet.Keys.FreenetURI GetInstallerWindowsURI() => updateURI!.SskForUSK().SetDocName("wininstaller-" + Freenet.Node.Version.BuildNumber());

        public Freenet.Keys.FreenetURI GetIPv4ToCountryURI() => updateURI!.SskForUSK().SetDocName("iptocountryv4-" + Freenet.Node.Version.BuildNumber());
    }
}

namespace Freenet.Pluginmanager
{
    public partial class PluginManager { }
    public partial class OfficialPlugins
    {
        /// <summary>
        /// Description of an official plugin (OfficialPlugins.OfficialPluginDescription). Official
        /// plugins are Java jars, which this node cannot run, so the list of them is empty.
        /// </summary>
        public partial class OfficialPluginDescription
        {
            public readonly string name;
            public readonly string group;
            public readonly bool essential;
            public readonly long minimumVersion;
            public readonly long recommendedVersion;
            public readonly bool alwaysFetchLatestVersion;
            public readonly bool usesXML;
            public readonly Freenet.Keys.FreenetURI? uri;
            public readonly bool deprecated;
            public readonly bool experimental;
            public readonly bool advanced;
            public readonly bool unsupported;

            internal OfficialPluginDescription(string name, string group, bool essential, long minVer, long recVer,
                bool alwaysFetchLatestVersion, bool usesXML, Freenet.Keys.FreenetURI? uri,
                bool deprecated, bool experimental, bool advanced, bool unsupported)
            {
                this.name = name;
                this.group = group;
                this.essential = essential;
                minimumVersion = minVer;
                recommendedVersion = recVer;
                this.alwaysFetchLatestVersion = alwaysFetchLatestVersion;
                this.usesXML = usesXML;
                this.deprecated = deprecated;
                this.experimental = experimental;
                this.advanced = advanced;
                this.unsupported = unsupported;
                if (alwaysFetchLatestVersion && uri != null)
                {
                    long edition = uri.GetSuggestedEdition();
                    if (edition >= 0) edition = Math.Min(-1, -edition);
                    uri = uri.SetSuggestedEdition(edition);
                }
                this.uri = uri;
            }

            public string GetLocalisedPluginName() => Freenet.L10n.NodeL10n.GetBase().GetString("PluginManager.pluginName." + name);

            public string GetLocalisedPluginDescription() => Freenet.L10n.NodeL10n.GetBase().GetString("PluginManager.pluginDesc." + name);
        }
    }
    public interface IFredPluginTalker { }
    public partial class PluginStores { }
    public partial class PluginRespirator { }
}

namespace Freenet.Node
{
    public partial class TextModeClientInterface { }
    public partial class TextModeClientInterfaceServer { }
}

namespace Freenet.Client.Async
{
    public partial class ClientLayerPersister
    {
        /// <summary>Persistence is not ported: like fred with persistence disabled, refuse the job.</summary>
        public void Queue(IPersistentJob job, int threadPriority) => throw new PersistenceDisabledException();
    }
}

namespace Freenet.Pluginmanager
{
    using Freenet.Support;
    using Freenet.L10n;

    public partial class PluginManager
    {
        /// <summary>
        /// Progress of a plugin being downloaded or started (PluginManager.PluginProgress). The plugin
        /// manager is not ported yet, so nothing creates these; PproxyToadlet lists them.
        /// </summary>
        public class PluginProgress
        {
            internal enum ProgressState { DOWNLOADING, STARTING }

            private readonly long startingTime = Compat.Java.CurrentTimeMillis();
            private ProgressState pluginProgress = ProgressState.DOWNLOADING;
            private readonly string name;

            internal PluginProgress(string name) { this.name = name; }

            public void Kill() { }

            public long GetTime() => Compat.Java.CurrentTimeMillis() - startingTime;

            public string GetName() => name;

            internal ProgressState GetProgress() => pluginProgress;

            public override string ToString() => "PluginProgress[name=" + name + ",startingTime=" + startingTime + ",progress=" + pluginProgress + "]";

            public HTMLNode ToLocalisedHTML() => pluginProgress switch
            {
                ProgressState.DOWNLOADING => new HTMLNode("td", NodeL10n.GetBase().GetString("PproxyToadlet.startingPluginStatus.downloading")),
                ProgressState.STARTING => new HTMLNode("td", NodeL10n.GetBase().GetString("PproxyToadlet.startingPluginStatus.starting")),
                _ => new HTMLNode("td", ToString()),
            };

            public bool IsOfficialPlugin() => false;

            public string GetLocalisedPluginName() => GetName();
        }
    }
}
