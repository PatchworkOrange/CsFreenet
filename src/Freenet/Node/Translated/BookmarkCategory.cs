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

namespace Freenet.Clients.Http.Bookmark;

public partial class BookmarkCategory : Bookmark {
    public const string NAME = "BookmarkCategory";

    private readonly IList<Bookmark> bookmarks = new List<Bookmark>();

    public BookmarkCategory(string name) {
        SetName(name);
    }

    public BookmarkCategory(SimpleFieldSet sfs) {
	string aName = sfs.JGet("Name");
	if(aName == null) throw new FSParseException("No Name!");
	SetName(aName);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual Bookmark AddBookmark(Bookmark b) {
        if (b == null) {
            return null;
        }
	// Overwrite any existing bookmark
        int x = bookmarks.JIndexOf(b);
        if (x >= 0) {
            return bookmarks.JGet(x);
        }
        bookmarks.JAdd(b);
        return b;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual void RemoveBookmark(Bookmark b) {
        bookmarks.JRemove(b);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual Bookmark Get(int i) {
        return bookmarks.JGet(i);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual void MoveBookmarkUp(Bookmark b) {
        int index = bookmarks.JIndexOf(b);
        if (index == -1) {
            return;
        }

        Bookmark bk = bookmarks.JRemove(index);
        bookmarks.JAdd((--index < 0) ? 0 : index, bk);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] protected internal virtual void MoveBookmarkDown(Bookmark b) {
        int index = bookmarks.JIndexOf(b);
        if (index == -1) {
            return;
        }

        Bookmark bk = bookmarks.JRemove(index);
        bookmarks.JAdd((++index > Size()) ? Size() : index, bk);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual int Size() {
        return bookmarks.Size();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual IList<BookmarkItem> GetItems() {
        IList<BookmarkItem> items = new List<BookmarkItem>();
        foreach (Bookmark b in bookmarks) {
            if (b is BookmarkItem) {
                items.JAdd((BookmarkItem)b);
            }
        }
        return items;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual IList<BookmarkItem> GetAllItems() {
        IList<BookmarkItem> items = GetItems();
        foreach (BookmarkCategory cat in GetSubCategories()) {
            items.JAddAll(cat.GetAllItems());
        }
        return items;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual IList<BookmarkCategory> GetSubCategories() {
        IList<BookmarkCategory> categories = new List<BookmarkCategory>();
        foreach (Bookmark b in bookmarks) {
            if (b is BookmarkCategory) {
                categories.JAdd((BookmarkCategory)b);
            }
        }
        return categories;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual IList<BookmarkCategory> GetAllSubCategories() {
    	IList<BookmarkCategory> categories = GetSubCategories();
        foreach (BookmarkCategory cat in GetSubCategories()) {
            categories.JAddAll(cat.GetAllSubCategories());
        }
        return categories;
    }

    public virtual string[] ToStrings() {
        return ToStrings("").JToArray<string>();
    }

    // Internal use only

    private IList<string> ToStrings(string prefix) {
        IList<string> strings = new List<string>();
        IList<BookmarkItem> items = GetItems();
        IList<BookmarkCategory> subCategories = GetSubCategories();
        prefix += this.name + "/";

        for (int i = 0; i < items.Size(); i++) {
            strings.JAdd(prefix + items.JGet(i).ToString());
        }

        for (int i = 0; i < subCategories.Size(); i++) {
            strings.JAddAll(subCategories.JGet(i).ToStrings(prefix));
        }

        return strings;

    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public override SimpleFieldSet GetSimpleFieldSet() {
        SimpleFieldSet sfs = new SimpleFieldSet(true);
	sfs.PutSingle("Name", name);
	sfs.JPut("Content", BookmarkManager.ToSimpleFieldSet(this));
        return sfs;
    }
    // Don't override equals(), two categories are equal if they have the same name and description.

	public Bookmark JGet(int i) => Get(i);
}
