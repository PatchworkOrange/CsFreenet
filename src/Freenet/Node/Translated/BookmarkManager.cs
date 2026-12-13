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
using static Freenet.Compat.TimeUnit;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http.Bookmark;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class BookmarkManager : IRequestClient {

	public static SimpleFieldSet DEFAULT_BOOKMARKS;
	private readonly NodeClientCore node;
	private readonly USKUpdatedCallback uskCB;
	public static readonly BookmarkCategory MAIN_CATEGORY = new BookmarkCategory("/");
	public static readonly BookmarkCategory DEFAULT_CATEGORY = new BookmarkCategory("\\");
	private readonly IDictionary<string, Bookmark> bookmarks = new JavaHashMap<string, Bookmark>();
	private readonly FileInfo bookmarksFile;
	private readonly FileInfo backupBookmarksFile;
	private bool isSavingBookmarks;
	private bool isSavingBookmarksLazy;
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		string name = "freenet/clients/http/staticfiles/defaultbookmarks.dat";
		SimpleFieldSet defaultBookmarks = null;
		try {
			ClassLoader loader = typeof(BookmarkManager).GetClassLoader();
			using (Stream @in = loader.GetResourceAsStream(name)) {
				// loader returns null on lookup failures:
				if (@in != null)
					defaultBookmarks = SimpleFieldSet.ReadFrom(@in, false, false);
			}
		} catch(Exception e) {
			Logger.Error(typeof(BookmarkManager), "Error while loading the default bookmark file from " + name + " :" + e.Message, e);
		} finally {
			DEFAULT_BOOKMARKS = defaultBookmarks;
		}
		return true;
	}

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(BookmarkManager));
	private static readonly bool __staticInit2 = StaticInit2();
	private static bool StaticInit2() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	public BookmarkManager(NodeClientCore n, bool publicGateway) { this.uskCB = new USKUpdatedCallback(this); this.isSavingBookmarks = false; this.isSavingBookmarksLazy = false;
		PutPaths("/", MAIN_CATEGORY);
		this.node = n;
		this.bookmarksFile = n.GetNode().UserDir().File("bookmarks.dat");
		this.backupBookmarksFile = n.GetNode().UserDir().File("bookmarks.dat.bak");

		try {
			// Read the backup file if necessary
			if(!bookmarksFile.JExists() || bookmarksFile.Length == 0)
				throw new IOException();
			Logger.Normal(this, "Attempting to read the bookmark file from " + bookmarksFile.ToString());
			SimpleFieldSet sfs = SimpleFieldSet.ReadFrom(bookmarksFile, false, true);
			ReadBookmarks(MAIN_CATEGORY, sfs);
		} catch(MalformedURLException mue) {
		} catch(IOException ioe) {
			Logger.Error(this, "Error reading the bookmark file (" + bookmarksFile.ToString() + "):" + ioe.Message, ioe);

			try {
				if(backupBookmarksFile.JExists() && backupBookmarksFile.CanRead() && backupBookmarksFile.Length > 0) {
					Logger.Normal(this, "Attempting to read the backup bookmark file from " + backupBookmarksFile.ToString());
					SimpleFieldSet sfs = SimpleFieldSet.ReadFrom(backupBookmarksFile, false, true);
					ReadBookmarks(MAIN_CATEGORY, sfs);
				} else {
					Logger.Normal(this, "We couldn't find the backup either! - " + FileUtil.GetCanonicalFile(backupBookmarksFile));
					// restore the default bookmark set
					ReadBookmarks(MAIN_CATEGORY, DEFAULT_BOOKMARKS);
				}
			} catch(IOException e) {
				Logger.Error(this, "Error reading the backup bookmark file !" + e.Message, e);
			}
		}
		//populate defaults for hosts without full access permissions if we're in gateway mode.
		if (publicGateway) {
			PutPaths("\\", DEFAULT_CATEGORY);
			ReadBookmarks(DEFAULT_CATEGORY, DEFAULT_BOOKMARKS);
		}

		SemiOrderedShutdownHook.Get().AddEarlyJob(new Thread_Anon1(this));
	}

	public virtual void ReAddDefaultBookmarks() {
		BookmarkCategory bc = new BookmarkCategory(L10n("defaultBookmarks") + " - " + new JavaDate());
		AddBookmark("/", bc);
		_innerReadBookmarks("/", bc, DEFAULT_BOOKMARKS);
	}

	public partial class USKUpdatedCallback : IUSKCallback {
	internal BookmarkManager outer;
	internal USKUpdatedCallback(BookmarkManager outer) { this.outer = outer; }


		public virtual void OnFoundEdition(long edition, USK key, ClientContext context, bool wasMetadata, short codec, byte[] data, bool newKnownGood, bool newSlotToo) {
			if(!newKnownGood) {
				FreenetURI uri = key.Copy(edition).GetURI();
				outer.node.MakeClient(PRIORITY_PROGRESS, false, false).Prefetch(uri, ((long)(60) * 60000), FProxyToadlet.MAX_LENGTH_WITH_PROGRESS, null, PRIORITY_PROGRESS);
				return;
			}
			IList<BookmarkItem> items = MAIN_CATEGORY.GetAllItems();
			bool matched = false;
			bool updated = false;
			for(int i = 0; i < items.Size(); i++) {
				if(!"USK".JEquals(items.JGet(i).GetKeyType()))
					continue;

				try {
					FreenetURI furi = new FreenetURI(items.JGet(i).GetKey());
					USK usk = USK.Create(furi);

					if(usk.Equals(key, false)) {
						if(logMINOR) Logger.Minor(this, "Updating bookmark for "+furi+" to edition "+edition);
						matched = true;
						BookmarkItem item = items.JGet(i);
						updated |= item.SetEdition(edition, outer.node);
						// We may have bookmarked the same site twice, so continue the search.
					}
				} catch(MalformedURLException mue) {
				}
			}
			if(updated) {
				outer.StoreBookmarksLazy();
			} else if(!matched) {
				Logger.Error(this, "No match for bookmark "+key+" edition "+edition);
			}
		}

		public virtual short GetPollingPriorityNormal() {
			return PRIORITY;
		}

		public virtual short GetPollingPriorityProgress() {
			return PRIORITY_PROGRESS;
		}
	}

	public virtual string L10n(string key) {
		return NodeL10n.GetBase().GetString("BookmarkManager." + key);
	}

	public virtual string ParentPath(string path) {
		if(path.JEquals("/"))
			return "/";

		return path.JSubstring(0, path.JSubstring(0, path.Length - 1).JLastIndexOf('/')) + "/";
	}

	public virtual Bookmark GetBookmarkByPath(string path) {
		lock (bookmarks) {
			return bookmarks.JGet(path);
		}
	}

	public virtual BookmarkCategory GetCategoryByPath(string path) {
		Bookmark cat = GetBookmarkByPath(path);
		if(cat is BookmarkCategory)
			return (BookmarkCategory) cat;

		return null;
	}

	public virtual BookmarkItem GetItemByPath(string path) {
		if(GetBookmarkByPath(path) is BookmarkItem)
			return (BookmarkItem) GetBookmarkByPath(path);

		return null;
	}

	public virtual void AddBookmark(string parentPath, Bookmark bookmark) {
		if(logMINOR)
			Logger.Minor(this, "Adding bookmark " + bookmark + " to " + parentPath);
		BookmarkCategory parent = GetCategoryByPath(parentPath);
		parent.AddBookmark(bookmark);
		PutPaths(parentPath + bookmark.GetName() + ((bookmark is BookmarkCategory) ? "/" : ""),
			bookmark);

		if(bookmark is BookmarkItem)
			SubscribeToUSK((BookmarkItem)bookmark);
	}

	public virtual void RenameBookmark(string path, string newName) {
		Bookmark bookmark = GetBookmarkByPath(path);
		string oldName = bookmark.GetName();
		string oldPath = '/' + oldName;
		string newPath = path.JSubstring(0, path.JIndexOf(oldPath)) + '/' + newName + (bookmark is BookmarkCategory ? "/" : "");

		bookmark.SetName(newName);
		lock (bookmarks) {
			IRemovableIterator<string> it = bookmarks.KeysIterator();
			while(it.HasNext()) {
				string s = it.Next();
				if(s.JStartsWith(path)) {
					it.Remove();
				}
			}
			PutPaths(newPath, bookmark);
		}
		StoreBookmarks();
	}

	public virtual void MoveBookmark(string bookmarkPath, string newParentPath) {
		Bookmark b = GetBookmarkByPath(bookmarkPath);
		AddBookmark(newParentPath, b);

		GetCategoryByPath(ParentPath(bookmarkPath)).RemoveBookmark(b);
		RemovePaths(bookmarkPath);
	}

	public virtual void RemoveBookmark(string path) {
		Bookmark bookmark = GetBookmarkByPath(path);
		if(bookmark == null)
			return;

		if(bookmark is BookmarkCategory) {
			BookmarkCategory cat = (BookmarkCategory) bookmark;
			for(int i = 0; i < cat.Size(); i++)
				RemoveBookmark(path + cat.JGet(i).GetName() + ((cat.JGet(i) is BookmarkCategory) ? "/"
					: ""));
		} else {
			if(((BookmarkItem) bookmark).GetKeyType().JEquals("USK")) {
				try {
					USK u = ((BookmarkItem) bookmark).GetUSK();
					if(!WantUSK(u, (BookmarkItem)bookmark)) {
						this.node.GetUskManager().Unsubscribe(u, this.uskCB);
					}
				} catch(MalformedURLException mue) {
				}
			}
		}

		GetCategoryByPath(ParentPath(path)).RemoveBookmark(bookmark);
		lock (bookmarks) {
			bookmarks.JRemove(path);
		}
	}

	private bool WantUSK(USK u, BookmarkItem ignore) {
		IList<BookmarkItem> items = MAIN_CATEGORY.GetAllItems();
		foreach (BookmarkItem item in items) {
			if(item == ignore)
				continue;
			if(!"USK".JEquals(item.GetKeyType()))
				continue;

			try {
				FreenetURI furi = new FreenetURI(item.GetKey());
				USK usk = USK.Create(furi);

				if(usk.Equals(u, false)) return true;
			} catch(MalformedURLException mue) {
			}
		}
		return false;
	}

	public virtual void MoveBookmarkUp(string path, bool store) {
		BookmarkCategory parent = GetCategoryByPath(ParentPath(path));
		parent.MoveBookmarkUp(GetBookmarkByPath(path));

		if(store)
			StoreBookmarks();
	}

	public virtual void MoveBookmarkDown(string path, bool store) {
		BookmarkCategory parent = GetCategoryByPath(ParentPath(path));
		parent.MoveBookmarkDown(GetBookmarkByPath(path));

		if(store)
			StoreBookmarks();
	}

	private void PutPaths(string path, Bookmark b) {
		lock (bookmarks) {
			bookmarks.JPut(path, b);
		}
		if(b is BookmarkCategory)
			for(int i = 0; i < ((BookmarkCategory) b).Size(); i++) {
				Bookmark child = ((BookmarkCategory) b).JGet(i);
				PutPaths(path + child.GetName() + (child is BookmarkItem ? "" : "/"), child);
			}

	}

	private void RemovePaths(string path) {
		if(GetBookmarkByPath(path) is BookmarkCategory) {
			BookmarkCategory cat = GetCategoryByPath(path);
			for(int i = 0; i < cat.Size(); i++)
				RemovePaths(path + cat.JGet(i).GetName() + (cat.JGet(i) is BookmarkCategory ? "/" : ""));
		}
		bookmarks.JRemove(path);
	}

	public virtual FreenetURI[] GetBookmarkURIs() {
		IList<BookmarkItem> items = MAIN_CATEGORY.GetAllItems();
		FreenetURI[] uris = new FreenetURI[items.Size()];
		for(int i = 0; i < items.Size(); i++)
			uris[i] = items.JGet(i).GetURI();

		return uris;
	}

	public virtual void StoreBookmarksLazy() {
		lock (bookmarks) {
			if(isSavingBookmarksLazy) return;
			isSavingBookmarksLazy = true;
			node.GetNode().GetTicker().QueueTimedJob(new Runnable(() => {
					try {
						StoreBookmarks();
					} finally {
						isSavingBookmarksLazy = false;
					}
				}), ((long)(5) * 60000));
		}
	}

	public virtual void StoreBookmarks() {
		Logger.Normal(this, "Attempting to save bookmarks to " + bookmarksFile.ToString());
		SimpleFieldSet sfs = null;
		lock (bookmarks) {
			if(isSavingBookmarks)
				return;
			isSavingBookmarks = true;

			sfs = ToSimpleFieldSet();
		}
		Stream fos = null;
		try {
			fos = JavaIO.OpenWrite(backupBookmarksFile);
			sfs.WriteToBigBuffer(fos);
			fos.Close();
			fos = null;
			if(!FileUtil.MoveTo(backupBookmarksFile, bookmarksFile))
				Logger.Error(this, "Unable to rename " + backupBookmarksFile.ToString() + " to " + bookmarksFile.ToString());
		} catch(IOException ioe) {
			Logger.Error(this, "An error has occured saving the bookmark file :" + ioe.Message, ioe);
		} finally {
			Closer.Close(fos);
			lock (bookmarks) {
				isSavingBookmarks = false;
			}
		}
	}

	private void ReadBookmarks(BookmarkCategory category, SimpleFieldSet sfs) {
		_innerReadBookmarks("", category, sfs);
	}

	internal static readonly short PRIORITY = RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS;
	internal static readonly short PRIORITY_PROGRESS = RequestStarter.UPDATE_PRIORITY_CLASS;

	private void SubscribeToUSK(BookmarkItem item) {
		if("USK".JEquals(item.GetKeyType()))
			try {
				USK u = item.GetUSK();
				this.node.GetUskManager().Subscribe(u, this.uskCB, true, this);
			} catch(MalformedURLException mue) {}
	}

	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private void _innerReadBookmarks(string prefix, BookmarkCategory category, SimpleFieldSet sfs) {
		bool hasBeenParsedWithoutAnyProblem = true;
		bool isRoot = ("".JEquals(prefix) && MAIN_CATEGORY.JEquals(category));
		lock (bookmarks) {
			if(!isRoot)
				PutPaths(prefix + category.name + '/', category);

			if (sfs == null) {
				hasBeenParsedWithoutAnyProblem = false;
			} else {
				try {
					int nbBookmarks = sfs.GetInt(BookmarkItem.NAME);
					int nbCategories = sfs.GetInt(BookmarkCategory.NAME);

					for (int i = 0; i < nbBookmarks; i++) {
						SimpleFieldSet subset = sfs.GetSubset(BookmarkItem.NAME + i);
						try {
							BookmarkItem item = new BookmarkItem(subset, this, node.GetAlerts());
							string name = (isRoot ? "" : prefix + category.name) + '/' + item.name;
							PutPaths(name, item);
							category.AddBookmark(item);
							item.RegisterUserAlert();
							SubscribeToUSK(item);
						} catch (MalformedURLException e) {
							throw new FSParseException(e);
						}
					}

					for (int i = 0; i < nbCategories; i++) {
						SimpleFieldSet subset = sfs.GetSubset(BookmarkCategory.NAME + i);
						BookmarkCategory currentCategory = new BookmarkCategory(subset);
						category.AddBookmark(currentCategory);
						string name = (isRoot ? "/" : (prefix + category.name + '/'));
						_innerReadBookmarks(name, currentCategory, subset.GetSubset("Content"));
					}

				} catch (FSParseException e) {
					Logger.Error(this, "Error parsing the bookmarks file!", e);
					hasBeenParsedWithoutAnyProblem = false;
				}
			}

		}
		if(hasBeenParsedWithoutAnyProblem)
			StoreBookmarks();
	}


	public virtual SimpleFieldSet ToSimpleFieldSet() {
		SimpleFieldSet sfs = new SimpleFieldSet(true);

		sfs.JPut("Version", 1);
		lock (bookmarks) {
			sfs.PutAllOverwrite(BookmarkManager.ToSimpleFieldSet(MAIN_CATEGORY));
		}

		return sfs;
	}

	public static SimpleFieldSet ToSimpleFieldSet(BookmarkCategory cat) {
		SimpleFieldSet sfs = new SimpleFieldSet(true);
		IList<BookmarkCategory> bc = cat.GetSubCategories();

		for(int i = 0; i < bc.Size(); i++) {
			BookmarkCategory currentCat = bc.JGet(i);
			sfs.JPut(BookmarkCategory.NAME + i, currentCat.GetSimpleFieldSet());
		}
		sfs.JPut(BookmarkCategory.NAME, bc.Size());


		IList<BookmarkItem> bi = cat.GetItems();
		for(int i = 0; i < bi.Size(); i++)
			sfs.JPut(BookmarkItem.NAME + i, bi.JGet(i).GetSimpleFieldSet());
		sfs.JPut(BookmarkItem.NAME, bi.Size());

		return sfs;
	}

	public virtual bool Persistent() {
		return false;
	}

	public virtual bool RealTimeFlag() {
		return false;
	}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class Thread_Anon1 : JavaThread {
	internal BookmarkManager outer;

		internal Thread_Anon1(BookmarkManager outer) : base() { this.bm = outer; this.outer = outer; }

			internal BookmarkManager bm;

			public override void Run() {
				bm.StoreBookmarks();
				bm = null;
			}
		
	}
}
