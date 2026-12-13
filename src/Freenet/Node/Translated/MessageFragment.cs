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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class MessageFragment {
	internal bool shortMessage;
	internal bool isFragmented;
	internal bool firstFragment;
	internal int messageID;
	internal int fragmentLength;
	internal int messageLength;
	internal int fragmentOffset;
	internal byte[] fragmentData;
	internal MessageWrapper wrapper;

	public MessageFragment(bool shortMessage, bool isFragmented, bool firstFragment, int messageID,
	                int fragmentLength, int messageLength, int fragmentOffset, byte[] fragmentData,
	                MessageWrapper wrapper) {
		this.shortMessage = shortMessage;
		this.isFragmented = isFragmented;
		this.firstFragment = firstFragment;
		this.messageID = messageID;
		this.fragmentLength = fragmentLength;
		this.messageLength = messageLength;
		this.fragmentOffset = fragmentOffset;
		this.fragmentData = fragmentData;
		this.wrapper = wrapper;
	}

	public virtual int Length() {
		return 2 //Message id + flags
		                + (shortMessage ? 1 : 2) //Fragment length
		                + (isFragmented ? (shortMessage ? 1 : 2) : 0) //Fragment offset or message length
		                + fragmentData.Length;

        }

	public override string ToString() {
		return "Fragment from message " + messageID + ": offset " + fragmentOffset + ", data length " + fragmentData.Length;
	}
}
