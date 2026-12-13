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
/**
 * Class representing a single session key.
 * @author Matthew Toseland <toad@amphibian.dyndns.org> (0xE43DA450)
 */
public partial class SessionKey {
	
	/** Parent PeerNode */
	public readonly PeerNode pn;
	/** Cipher to encrypt outgoing packets with */
	public readonly IBlockCipher outgoingCipher;
	/** Key for outgoingCipher, so far for debugging */
	public readonly byte[] outgoingKey;

	/** Cipher to decrypt incoming packets */
	public readonly IBlockCipher incommingCipher;
	/** Key for incommingCipher, so far for debugging */
	public readonly byte[] incommingKey;

	public readonly IBlockCipher ivCipher;
	public readonly byte[] ivNonce;
	public readonly byte[] hmacKey;
	
	internal long trackerID;
	
	public readonly NewPacketFormatKeyContext packetContext;

	internal SessionKey(PeerNode parent, IBlockCipher outgoingCipher, byte[] outgoingKey,
	                IBlockCipher incommingCipher, byte[] incommingKey, IBlockCipher ivCipher,
			byte[] ivNonce, byte[] hmacKey, NewPacketFormatKeyContext context, long trackerID) {
		this.pn = parent;
		this.outgoingCipher = outgoingCipher;
		this.outgoingKey = outgoingKey;
		this.incommingCipher = incommingCipher;
		this.incommingKey = incommingKey;
		this.ivCipher = ivCipher;
		this.ivNonce = ivNonce;
		this.hmacKey = hmacKey;
		this.packetContext = context;
		this.trackerID = trackerID;
	}
	
	public virtual void Disconnected() {
		packetContext.Disconnected();
	}
}
