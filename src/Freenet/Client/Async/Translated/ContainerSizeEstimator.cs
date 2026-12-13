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
using ARCHIVE_TYPE = Freenet.Client.ArchiveManager.ARCHIVE_TYPE;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Support;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Helper class to estaminate the container size,
 * @author saces
 *
 */
public class ContainerSizeEstimator {

	public static readonly ARCHIVE_TYPE DEFAULT_ARCHIVE_TYPE = ARCHIVE_TYPE.TAR;

	public class ContainerSize {

		internal long _sizeFiles;
		internal long _sizeFilesNoLimit;
		internal long _sizeSubTrees;
		internal long _sizeSubTreesNoLimit;

		internal ContainerSize() {
			_sizeFiles = 0;
			_sizeFilesNoLimit = 0;
			_sizeSubTrees = 0;
			_sizeSubTreesNoLimit = 0;
		}

		public virtual long GetSizeTotal() {
			return _sizeFiles+_sizeSubTrees;
		}

		public virtual long GetSizeTotalNoLimit() {
			return _sizeFilesNoLimit+_sizeSubTreesNoLimit;
		}

		public virtual long GetSizeFiles() {
			return _sizeFiles;
		}

		public virtual long GetSizeFilesNoLimit() {
			return _sizeFilesNoLimit;
		}

		public virtual long GetSizeSubTrees() {
			return _sizeSubTrees;
		}

		public virtual long GetSizeSubTreesNoLimit() {
			return _sizeSubTreesNoLimit;
		}
	}

	private ContainerSizeEstimator() {}

	public static ContainerSize GetSubTreeSize(IDictionary<string, object> metadata, long maxItemSize, long maxContainerSize, int maxDeep) {
		ContainerSize result = new ContainerSize();
		GetSubTreeSize(metadata, result, maxItemSize, maxContainerSize, maxDeep);
		return result;
	}

	private static void GetSubTreeSize(IDictionary<string, object> metadata, ContainerSize result, long maxItemSize, long maxContainerSize,int maxDeep) {
		// files
		foreach (KeyValuePair<string,object> entry in metadata) {
			object o = entry.GetValue();
			if (o is Freenet.Support.Api.ManifestElement) {
				Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement)o;
				long itemsize = me.GetSize();
				if (itemsize > -1) {
					result._sizeFilesNoLimit += GetContainerItemSize(me.GetSize());
					// Add some bytes for .metadata element.
					// FIXME 128 picked out of the air! Look up the format.
					result._sizeFilesNoLimit += 128 + me.GetName().Length;
					if (itemsize > maxItemSize)
						result._sizeFiles += 512;  // spare for redirect
					else {
						result._sizeFiles += GetContainerItemSize(me.GetSize());
						// Add some bytes for .metadata element.
						// FIXME 128 picked out of the air! Look up the format.
						result._sizeFilesNoLimit += 128 + me.GetName().Length;
						// FIXME The tar file will need the full name????
					}
					if (result._sizeFiles > maxContainerSize) break;
				} else {
					// Redirect.
					result._sizeFiles += 512;
					result._sizeFilesNoLimit += 512;
				}
			}
		}
		// sub dirs
		if (maxDeep > 0) {
			foreach (KeyValuePair<string,object> entry in metadata) {
				object o = entry.GetValue();
				if (o is IDictionary<string, object>) {
					result._sizeSubTrees += 512;
					IDictionary<string, object> hm = (IDictionary<string, object>) o;
					ContainerSize tempResult = new ContainerSize();
					GetSubTreeSize(hm, tempResult, maxItemSize, (maxContainerSize-result._sizeSubTrees), maxDeep-1);
					result._sizeSubTrees += tempResult.GetSizeTotal();
					result._sizeSubTreesNoLimit += tempResult.GetSizeTotalNoLimit();
					if (result._sizeSubTrees > maxContainerSize) break;
				}
			}
		}
	}

	public static long GetContainerItemSize(long size) {
		return GetContainerItemSize(DEFAULT_ARCHIVE_TYPE, size);
	}

	private static long GetContainerItemSize(ARCHIVE_TYPE archiveType, long size) {
		if (archiveType == ARCHIVE_TYPE.TAR)
			return TarItemSize(size);
		throw new NotSupportedException("TODO, only TAR supportet atm.");
	}

	public static long TarItemSize(long size) {
		return 512 + (((size + 511) / 512) * 512);
	}
}
