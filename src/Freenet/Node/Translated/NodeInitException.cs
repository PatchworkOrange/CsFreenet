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
 * 
 */
public partial class NodeInitException : Exception {
	// One of the exit codes from above
	public readonly int exitCode;
	public const int EXIT_BAD_BWLIMIT = 26;
	public const int EXIT_TEST_ERROR = 25;
	public const int EXIT_RESTART_FAILED = 24;
	public const int EXIT_THROTTLE_FILE_ERROR = 23;
	public const int EXIT_COULD_NOT_START_UPDATER = 21;
	public const int EXIT_DATABASE_REQUIRES_RESTART = 20;
	public const int EXIT_CRAPPY_JVM = 255;
	public const int EXIT_COULD_NOT_START_TMCI = 19;
	public const int EXIT_COULD_NOT_START_FPROXY = 18;
	public const int EXIT_COULD_NOT_START_FCP = 17;
	public const int EXIT_BAD_DIR = 15;
	public const int EXIT_INVALID_STORE_SIZE = 13;
	public const int EXIT_TESTNET_DISABLED_NOT_SUPPORTED = 12;
	public const int EXIT_NO_AVAILABLE_UDP_PORTS = 11;
	public const int EXIT_IMPOSSIBLE_USM_PORT = 10;
	public const int EXIT_COULD_NOT_BIND_USM = 9;
	public const int EXIT_MAIN_LOOP_LOST = 8;
	public const int EXIT_TESTNET_FAILED = 7;
	public const int EXIT_TEMP_INIT_ERROR = 6;
	public const int EXIT_YARROW_INIT_FAILED = 5;
	public const int EXIT_USM_DIED = 4;
	public const int EXIT_STORE_RECONSTRUCT = 27;
	public const int EXIT_STORE_OTHER = 3;
	public const int EXIT_STORE_IOEXCEPTION = 2;
	public const int EXIT_STORE_FILE_NOT_FOUND = 1;
	public const int EXIT_NODE_UPPER_LIMIT = 1024;
	public const int EXIT_BROKE_WRAPPER_CONF = 28;
	public const int EXIT_OUT_OF_MEMORY_PROTECTING_DATABASE = 29;
	public const int EXIT_CANT_WRITE_MASTER_KEYS = 30;
	public const int EXIT_BAD_CONFIG = 30;
	public const int EXIT_EXCEPTION_TO_DEBUG = 1023;
	
	
	private const long serialVersionUID = -1;
	
	public NodeInitException(int exitCode, string msg) : base(msg+" ("+exitCode+ ')') {
		this.exitCode = exitCode;
	}
}
