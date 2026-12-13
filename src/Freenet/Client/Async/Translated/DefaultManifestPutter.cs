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
using ContainerSize = Freenet.Support.ContainerSizeEstimator.ContainerSize;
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
 * <P>The default manifest putter. It should be choosen if no alternative putter
 * is given. Its also the replacment for SimpleManifestPutter, thats not longer
 * simple!
 *
 * <P>default doc:
 * defaultName is just the name, without any '/'!<BR>
 * each item <defaultdocname> is the default doc in the corresponding dir
 
 * <P>pack limits:
 * <UL>
 * <LI>max container size: 2MB (a CHK manifest with 62 CHK redirects)
 * <LI>max container item size: 1MB. Items &gt;1MB are inserted as externals.
 *                            exception: see rule 1)
 * <LI>container size spare: 15KB. No crystal ball is perfect, so we have space
 *                         for 'unexpected' metadata.
 * </UL>
 * <P>pack rules:
 * <OL>
 * <LI>If all items fits into a container, they goes into container.
 *   Sample: A 1,6MB file and ten 3KB files goes into the same container
 * <LI>RTFS :P
 * </OL>
 * pack hints for clients:<BR>
 * 
 *   If the files in the site root directory fits into a container, they are in
 *   the root container (the first fetched container)</BR>
 *   Save formula: (accumulated file size) + (512 Bytes * &lt;subdircount&gt;) &lt; 1,8MB
 * 
 * @author saces
 */

public class DefaultManifestPutter : BaseManifestPutter {
    private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(DefaultManifestPutter));


	// the 'physical' limit for container size
	public static readonly long DEFAULT_MAX_CONTAINERSIZE = 2048*1024;  
	public static readonly long DEFAULT_MAX_CONTAINERITEMSIZE = 1024*1024;
	// a container > (MAX_CONTAINERSIZE-CONTAINERSIZE_SPARE) is treated as 'full'
	// this should prevent to big containers
	public static readonly long DEFAULT_CONTAINERSIZE_SPARE = 196*1024;

	public DefaultManifestPutter(IClientPutCallback clientCallback, IDictionary<string, object> manifestElements, short prioClass, FreenetURI target, string defaultName, InsertContext ctx, 
			bool persistent, byte[] forceCryptoKey, ClientContext context) : base(clientCallback, manifestElements, prioClass, target, defaultName, ctx, ClientPutter.RandomiseSplitfileKeys(target, ctx, persistent), forceCryptoKey, context) {
	}
	
	/**
	 * Implements the pack logic.
	 * @throws TooManyFilesInsertException 
	 * @see freenet.client.async.BaseManifestPutter#makePutHandlers(java.util.HashMap, String)
	 */
	protected internal override void MakePutHandlers(IDictionary<string,object> manifestElements, string defaultName) {
		VerifyManifest(manifestElements);
		MakePutHandlers(GetRootContainer(), manifestElements, defaultName, "", DEFAULT_MAX_CONTAINERSIZE, null);
	}
	
	/**
	 * Ensure the tree contains only elements we understand, so we do not
	 * need further checking in the pack algorithm
	 */
	private void VerifyManifest(IDictionary<string, object> metadata) {
		foreach (KeyValuePair<string, object> entry in metadata) {
			object o = entry.GetValue();
			if (o is IDictionary<string, object>) {
				IDictionary<string, object> hm = (IDictionary<string, object>) o;
				VerifyManifest(hm);
				continue;
			}
			if (o is Freenet.Support.Api.ManifestElement) {
				continue;
			}
			throw new ArgumentException("FATAL: unknown manifest element: "+o);
		}
	}

	/**
	 * @param containerBuilder
	 * @param manifestElements
	 * @param prefix
	 * @param maxSize
	 * @param parentName
	 * @return the size of items in container
	 * @throws TooManyFilesInsertException If there are a ridiculous number of files in a single directory
	 * so we cannot complete the insert.
	 */
	private long MakePutHandlers(ContainerBuilder containerBuilder, IDictionary<string,object> manifestElements, string defaultName, string prefix, long maxSize, string parentName) {
	//(HashMap<String, Object> md, PluginReplySender replysender, String identifier, long maxSize, boolean doInsert, String parentName) throws InsertException {
		if(logMINOR)
			Logger.Minor(this, "STAT: handling "+((parentName==null)?"<root>?": parentName));
		//if (doInsert && (parentName == null)) throw new IllegalStateException("Parent name cant be null for insert!");
		//if (doInsert) containercounter += 1;
		if (maxSize == DEFAULT_MAX_CONTAINERSIZE)
			maxSize = DEFAULT_MAX_CONTAINERSIZE - DEFAULT_CONTAINERSIZE_SPARE;

		// first get the size (the whole one)
		ContainerSize wholeSize = ContainerSizeEstimator.GetSubTreeSize(manifestElements, DEFAULT_MAX_CONTAINERITEMSIZE, maxSize, int.MaxValue);

		// step one
		// have a look at all
		if (wholeSize.GetSizeTotalNoLimit() <= maxSize) {
			// that was easy. the whole tree fits into current container (without externals!)
			if(logMINOR)
				Logger.Minor(this, "PackStat2: the whole tree (unlimited) fits into container (no externals)");
			MakeEveryThingUnlimitedPutHandlers(containerBuilder, manifestElements, defaultName, prefix);
			return wholeSize.GetSizeTotalNoLimit();
		}

		if (wholeSize.GetSizeTotal() <= maxSize) {
			// that was easy. the whole tree fits into current container (with externals)
			if(logMINOR)
				Logger.Minor(this, "PackStat2: the whole tree fits into container (with externals)");
			MakeEveryThingPutHandlers(containerBuilder, manifestElements, defaultName, prefix);
			return wholeSize.GetSizeTotal();
		}

		long tmpSize = 0;
		// step two
		//  here to ensure to have specific files
		//  in the root container (@see pack hints for clients)
		// 
		// the files in dir fits into container?
		if ((wholeSize.GetSizeFiles() < maxSize) || (wholeSize.GetSizeFilesNoLimit() < maxSize)) {
			// the files in dir fits into container
			if(logMINOR)
				Logger.Minor(this, "PackStat2: the files in dir fits into container with spare, so it need to grab stuff from sub's to fill container up");
			if (wholeSize.GetSizeFilesNoLimit() < maxSize) {
				foreach (KeyValuePair<string, object> entry in manifestElements) {
					string name = entry.GetKey();
					object o = entry.GetValue();
					if (o is Freenet.Support.Api.ManifestElement) {
						Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement)o;
						containerBuilder.AddItem(name, prefix+name, me, name.JEquals(defaultName));
					} else {
						tmpSize += 512;
					}
				}
				tmpSize += wholeSize.GetSizeFilesNoLimit();
			} else {
				foreach (KeyValuePair<string, object> entry in manifestElements) {
					string name = entry.GetKey();
					object o = entry.GetValue();
					if (o is Freenet.Support.Api.ManifestElement) {
						Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement)o;
						if (me.GetSize() > DEFAULT_MAX_CONTAINERITEMSIZE)
							containerBuilder.AddExternal(name, me.GetData(), me.GetMimeTypeOverride(), name.JEquals(defaultName));
						else
							containerBuilder.AddItem(name, prefix+name, me, name.JEquals(defaultName));
					} else {
						tmpSize += 512;
					}
				}
				tmpSize += wholeSize.GetSizeFiles();
			}
			// now fill up with stuff from sub's
			foreach (KeyValuePair<string, object> entry in manifestElements) {
				string name = entry.GetKey();
				object o = entry.GetValue();
				// 512 bytes for the dir entry already included in tmpSize.
				if (o is IDictionary<string, object>) {
					IDictionary<string, object> hm = (IDictionary<string, object>)o;
					// It will be possible to make it fit provided there is at least space for every subdir and file to be a redirect/external.
					if (tmpSize < maxSize - (512 * hm.Size())) {
						// FIXME do we need 512 bytes for the dir entry here?
						containerBuilder.PushCurrentDir();
						containerBuilder.MakeSubDirCD(name);
						tmpSize += MakePutHandlers(containerBuilder, hm, defaultName, "", maxSize-tmpSize, name);
						containerBuilder.PopCurrentDir();
					} else {
						// We definitely need the 512 bytes for the dir entry here.
						ContainerBuilder subC = containerBuilder.MakeSubContainer(name);
						MakePutHandlers(subC, hm, defaultName, "", DEFAULT_MAX_CONTAINERSIZE, name);
					}
				}
			}
			return tmpSize;
		}

		IDictionary<string, object> itemsLeft = new JavaHashMap<string, object>();

		// Space used by regular files if they are all put in as redirects.
		int minUsageForFiles = 0;
		
		// Redirects have to go first since we can't move them. 
		{
			IRemovableIterator<KeyValuePair<string, object>> iter = manifestElements.Iterator();
			while(iter.HasNext()) {
				KeyValuePair<string, object> entry = iter.Next();
				string name = entry.GetKey();
				object o = entry.GetValue();
				if(o is Freenet.Support.Api.ManifestElement) {
					Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement) o;
					if(me.GetTargetURI() != null) {
						tmpSize += 512;
						containerBuilder.AddItem(name, prefix+name, me, name.JEquals(defaultName));
						iter.Remove();
					} else {
						minUsageForFiles += 512;
					}
				}
			}
		}
		
		// (last) step three
		// all subdirs fit into current container?
		if ((wholeSize.GetSizeSubTrees() + tmpSize + minUsageForFiles < maxSize) || (wholeSize.GetSizeSubTreesNoLimit() + tmpSize + minUsageForFiles < maxSize)) {
			//all subdirs fit into current container, do it
			// and add files up to limit
			if(logMINOR)
				Logger.Minor(this, "PackStat2: the sub dirs fit into container with spare, so it need to grab files to fill container up");
			if (wholeSize.GetSizeSubTreesNoLimit() + tmpSize + minUsageForFiles < maxSize) {
				if(logMINOR) Logger.Minor(this, " (unlimited)");
				foreach (KeyValuePair<string, object> entry in manifestElements) {
					string name = entry.GetKey();
					object o = entry.GetValue();
					if (o is IDictionary<string, object>) {
						IDictionary<string, object> hm = (IDictionary<string, object>)o;
						containerBuilder.PushCurrentDir();
						containerBuilder.MakeSubDirCD(name);
						MakeEveryThingUnlimitedPutHandlers(containerBuilder, hm, defaultName, prefix);
						containerBuilder.PopCurrentDir();
					}
				}
				tmpSize = wholeSize.GetSizeSubTreesNoLimit();
			} else {
				if(logMINOR) Logger.Minor(this, " (limited)");
				foreach (KeyValuePair<string, object> entry in manifestElements) {
					string name = entry.GetKey();
					object o = entry.GetValue();
					if (o is IDictionary<string, object>) {
						IDictionary<string, object> hm = (IDictionary<string, object>)o;
						containerBuilder.PushCurrentDir();
						containerBuilder.MakeSubDirCD(name);
						MakeEveryThingPutHandlers(containerBuilder, hm, defaultName, prefix);
						containerBuilder.PopCurrentDir();
					}
				}
				tmpSize = wholeSize.GetSizeSubTrees();
			}
		} else {
			// sub dirs does not fit into container, make each its own
			if(logMINOR)
				Logger.Minor(this, "PackStat2: sub dirs does not fit into container, make each its own");
			foreach (KeyValuePair<string, object> entry in manifestElements) {
				string name = entry.GetKey();
				object o = entry.GetValue();
				if (o is IDictionary<string, object>) {
					IDictionary<string, object> hm = (IDictionary<string, object>)o;
					ContainerBuilder subC = containerBuilder.MakeSubContainer(name);
					MakePutHandlers(subC, hm, defaultName, "", DEFAULT_MAX_CONTAINERSIZE, name);
					tmpSize += 512;
				}
			}
		}
		// fill up container with files
		foreach (KeyValuePair<string, object> entry in manifestElements) {
			string name = entry.GetKey();
			object o = entry.GetValue();
			if (o is Freenet.Support.Api.ManifestElement) {
				Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement)o;
				long size = ContainerSizeEstimator.TarItemSize(me.GetSize());
				if ((me.GetSize() <= DEFAULT_MAX_CONTAINERITEMSIZE) && 
						(size < (maxSize-(tmpSize+minUsageForFiles-512 /* this one */)))) {
					containerBuilder.AddItem(name, prefix+name, me, name.JEquals(defaultName));
					tmpSize += size;
					minUsageForFiles -= 512;
				} else {
					tmpSize += 512;
					minUsageForFiles -= 512;
					itemsLeft.JPut(name, me);
				}
			}
		}
		// Assert(minUsageForFiles == 0);
		
		if(tmpSize > maxSize)
			throw new TooManyFilesInsertException();

		// group files left into external archives ('CHK@.../name' redirects)
		while (!itemsLeft.JIsEmpty()) {
			if(logMINOR)
				Logger.Minor(this, "ItemsLeft checker: "+itemsLeft.Size());

			if (itemsLeft.Size() == 1) {
				// one item left, make it external
				foreach (KeyValuePair<string, object> entry in itemsLeft) {
					string lname = entry.GetKey();
					Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement)entry.GetValue();
					// It could still be a redirect, use addElement().
					containerBuilder.AddElement(lname, me, lname.JEquals(defaultName));
				}
				itemsLeft.Clear();
				continue;
			}

			long leftLimit = DEFAULT_MAX_CONTAINERSIZE - DEFAULT_CONTAINERSIZE_SPARE;
			ContainerSize leftSize = ContainerSizeEstimator.GetSubTreeSize(itemsLeft, DEFAULT_MAX_CONTAINERITEMSIZE, leftLimit, 0);

			if ((leftSize.GetSizeFiles() > 0) && (leftSize.GetSizeFilesNoLimit() <= leftLimit)) {
				// possible container items are left, and everything fits into single archive
				// do it.
				ContainerBuilder archive = MakeArchive();
				foreach (KeyValuePair<string, object> entry in itemsLeft) {
					string lname = entry.GetKey();
					Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement)entry.GetValue();
					containerBuilder.AddArchiveItem(archive, lname, me, lname.JEquals(defaultName));
				}
				itemsLeft.Clear();
				continue;
			}

			// getSizeFiles() includes 512 bytes for each file over the size limit
			if (((leftSize.GetSizeFiles() - (512*itemsLeft.Size())) == 0) && (leftSize.GetSizeFilesNoLimit() > 0)) {
				// all items left are to big (or redirect), make all external
				foreach (KeyValuePair<string, object> entry in itemsLeft) {
					string lname = entry.GetKey();
					Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement)entry.GetValue();
					containerBuilder.AddElement(lname, me, lname.JEquals(defaultName));
				}
				itemsLeft.Clear();
				continue;
			}

			// fill up a archive
			long archiveLimit = DEFAULT_CONTAINERSIZE_SPARE;
			ContainerBuilder archive_1 = MakeArchive();
			
			IRemovableIterator<KeyValuePair<string, object> > iter = itemsLeft.Iterator();
			while (iter.HasNext()) {
				KeyValuePair<string, object> entry = iter.Next();
				string lname = entry.GetKey();
				Freenet.Support.Api.ManifestElement me = (Freenet.Support.Api.ManifestElement)entry.GetValue();
				if ((me.GetSize() > -1) && (me.GetSize() <= DEFAULT_MAX_CONTAINERITEMSIZE) && (me.GetSize() < (DEFAULT_MAX_CONTAINERSIZE-archiveLimit))) {
					containerBuilder.AddArchiveItem(archive_1, lname, me, lname.JEquals(defaultName));
					tmpSize += 512;
					archiveLimit += ContainerSizeEstimator.TarItemSize(me.GetSize());
					iter.Remove();
				}
			}
		}
		return tmpSize;
	}

	/** Pack everything into a single container. */
	private void MakeEveryThingUnlimitedPutHandlers(ContainerBuilder containerBuilder, IDictionary<string,object> manifestElements, string defaultName, string prefix) {
		foreach (KeyValuePair<string, object> entry in manifestElements) {
			string name = entry.GetKey();
			object o = entry.GetValue();
			if(o is Freenet.Support.Api.ManifestElement) {
				Freenet.Support.Api.ManifestElement element = (Freenet.Support.Api.ManifestElement) o;
				containerBuilder.AddItem(name, prefix+name, element, name.JEquals(defaultName));
			} else {
				IDictionary<string,object> hm = (IDictionary<string,object>)o;
				containerBuilder.PushCurrentDir();
				containerBuilder.MakeSubDirCD(name);
				MakeEveryThingUnlimitedPutHandlers(containerBuilder, hm, defaultName, "");
				containerBuilder.PopCurrentDir();
			}
		}
	}

	private void MakeEveryThingPutHandlers(ContainerBuilder containerBuilder, IDictionary<string,object> manifestElements, string defaultName, string prefix) {
		foreach (KeyValuePair<string, object> entry in manifestElements) {
			string name = entry.GetKey();
			object o = entry.GetValue();
			if(o is Freenet.Support.Api.ManifestElement) {
				Freenet.Support.Api.ManifestElement element = (Freenet.Support.Api.ManifestElement) o;
				if (element.GetSize() > DEFAULT_MAX_CONTAINERITEMSIZE)
					containerBuilder.AddExternal(name, element.GetData(), element.GetMimeTypeOverride(), name.JEquals(defaultName));
				else
					containerBuilder.AddItem(name, prefix+name, element, name.JEquals(defaultName));
				continue;
			} else {
				IDictionary<string,object> hm = (IDictionary<string,object>)o;
				containerBuilder.PushCurrentDir();
				containerBuilder.MakeSubDirCD(name);
				MakeEveryThingPutHandlers(containerBuilder, hm, defaultName, "");
				containerBuilder.PopCurrentDir();
			}
		}	
	}

    protected override void InnerOnResume(ClientContext context) {
        base.InnerOnResume(context);
        NotifyClients(context);
    }
}
