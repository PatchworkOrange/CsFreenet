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

public partial class RssSniffer {

	/**
	 * Look for any of the following strings as top-level XML tags: &lt;rss &lt;feed &lt;rdf:RDF
	 *
	 * If they start at the beginning of the file, or are preceded by one or more &lt;! or &lt;?
	 * tags, then firefox will read it as RSS. In which case we must force it to be downloaded to
	 * disk.
	 */
	public static bool IsSniffedAsFeed(byte[] prefix) {
		int tlt = IndexOfTopLevelTag(prefix);
		if (tlt == -1) {
			return false;
		}
		return StartsWithString(prefix, "<rss", tlt) ||
				       StartsWithString(prefix, "<feed", tlt) ||
				       StartsWithString(prefix, "<rdf:RDF", tlt);
	}

	/**
	 * Finds the smallest index of a top-level XML tag in the data. A tag is any sequence that
	 * starts with '<'. A top-level tag is any subsequence that is not a comment, processing
	 * instruction or doctype (e.g. "<?" or "<!") and is not embedded in such a tag. Returns -1 if
	 * no such tag exists in the data.
	 */
	private static int IndexOfTopLevelTag(byte[] data) {
		int i = 0;
		// Scan over all tags in the data.
		while ((i = IndexOf(data, (byte) '<', i)) != -1) {
			i++;
			if (i >= data.Length) {
				return -1;
			}
			if (data[i] != (byte) '?' && data[i] != (byte) '!') {
				// Found a top-level tag.
				return i - 1;
			}
			// Found a comment, processing instruction or doctype; proceed to the end of the tag.
			i = IndexOf(data, (byte) '>', i);
			if (i == -1) {
				// No end of tag in buffer: we won't find a top-level tag.
				return -1;
			}
		}
		return -1;
	}

	/**
	 * Checks whether the given data starts with the characters in the key value, when starting at
	 * fromIndex in the data array.
	 */
	private static bool StartsWithString(byte[] data, string key, int fromIndex) {
		if (data.Length - fromIndex < key.Length) {
			return false;
		}
		for (int i = 0; i < key.Length; i++) {
			if (data[i + fromIndex] != key.JCharAt(i)) {
				return false;
			}
		}
		return true;
	}

	/**
	 * Returns the smallest index of the key in the data array not smaller than fromIndex, or -1 if
	 * no such index exists.
	 */
	private static int IndexOf(byte[] data, byte key, int fromIndex) {
		for (int i = fromIndex; i < data.Length; i++) {
			if (data[i] == key) {
				return i;
			}
		}
		return -1;
	}

}
