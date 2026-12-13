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

namespace Freenet.Node;

/**
 * Mapping of files managed by the node to their respective locations.
 */
public partial class NodeFile : JavaEnum<NodeFile> {
	public static readonly NodeFile Seednodes = new NodeFile(0, "Seednodes", InstallDirectory.Node, "seednodes.fref");
	public static readonly NodeFile InstallerWindows = new NodeFile(1, "InstallerWindows", InstallDirectory.Run, "freenet-latest-installer-windows.exe");
	public static readonly NodeFile InstallerNonWindows = new NodeFile(2, "InstallerNonWindows", InstallDirectory.Run, "freenet-latest-installer-nonwindows.jar");
	public static readonly NodeFile IPv4ToCountry = new NodeFile(3, "IPv4ToCountry", InstallDirectory.Run, "IpToCountry.dat");


    private readonly InstallDirectory dir;
    private readonly string filename;

    /**
     * Gets the absolute file path associated with this file for the given node instance.
     */
    public virtual FileInfo GetFile(Freenet.Node.Node node) {
        return dir.GetDir(node).File(filename);
    }

    /**
     * Gets the filename associated with this file.
     */
    public virtual string GetFilename() {
        return filename;
    }

    /**
     * Gets the base directory with this file for the given node instance.
     */
    public virtual ProgramDirectory GetProgramDirectory(Freenet.Node.Node node) {
        return dir.GetDir(node);
    }

    private NodeFile(int __ordinal, string __name, InstallDirectory dir, string filename) : base(__ordinal, __name) {
        this.dir = dir;
        this.filename = filename;
    }

    public abstract partial class InstallDirectory : JavaEnum<InstallDirectory> {
	public static readonly InstallDirectory Node = new InstallDirectory_Anon1();
	public static readonly InstallDirectory Cfg = new InstallDirectory_Anon2();
	public static readonly InstallDirectory User = new InstallDirectory_Anon3();
	public static readonly InstallDirectory Run = new InstallDirectory_Anon4();
	public static readonly InstallDirectory Store = new InstallDirectory_Anon5();
	public static readonly InstallDirectory Plugin = new InstallDirectory_Anon6();

	internal InstallDirectory(int __ordinal, string __name) : base(__ordinal, __name) { }


        internal abstract ProgramDirectory GetDir(Freenet.Node.Node node);
    
	public partial class InstallDirectory_Anon1 : InstallDirectory {
		internal InstallDirectory_Anon1() : base(0, "Node") { }

            internal override ProgramDirectory GetDir(Freenet.Node.Node node) {
                return node.NodeDir();
            }
        
	}

	public partial class InstallDirectory_Anon2 : InstallDirectory {
		internal InstallDirectory_Anon2() : base(1, "Cfg") { }

            internal override ProgramDirectory GetDir(Freenet.Node.Node node) {
                return node.CfgDir();
            }
        
	}

	public partial class InstallDirectory_Anon3 : InstallDirectory {
		internal InstallDirectory_Anon3() : base(2, "User") { }

            internal override ProgramDirectory GetDir(Freenet.Node.Node node) {
                return node.UserDir();
            }
        
	}

	public partial class InstallDirectory_Anon4 : InstallDirectory {
		internal InstallDirectory_Anon4() : base(3, "Run") { }

            internal override ProgramDirectory GetDir(Freenet.Node.Node node) {
                return node.RunDir();
            }
        
	}

	public partial class InstallDirectory_Anon5 : InstallDirectory {
		internal InstallDirectory_Anon5() : base(4, "Store") { }

            internal override ProgramDirectory GetDir(Freenet.Node.Node node) {
                return node.StoreDir();
            }
        
	}

	public partial class InstallDirectory_Anon6 : InstallDirectory {
		internal InstallDirectory_Anon6() : base(5, "Plugin") { }

            internal override ProgramDirectory GetDir(Freenet.Node.Node node) {
                return node.PluginDir();
            }
        
	}
}
}
