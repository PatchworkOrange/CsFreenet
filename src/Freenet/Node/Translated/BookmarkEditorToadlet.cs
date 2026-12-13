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
using static Freenet.Clients.Http.QueueToadlet;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http;

/**
 * BookmarkEditor Toadlet 
 * 
 * Accessible from http://.../bookmarkEditor/
 */
public partial class BookmarkEditorToadlet : Toadlet {
	private const int MAX_ACTION_LENGTH = 20;
	/** Max. bookmark name length */
	private const int MAX_NAME_LENGTH = 500;
	/** Max. bookmark path length (e.g. <code>Freenet related software and documentation/Freenet Message System</code> ) */
	private static readonly int MAX_BOOKMARK_PATH_LENGTH = 10 * MAX_NAME_LENGTH;
	private const int MAX_EXPLANATION_LENGTH = 1024;
	
	private readonly NodeClientCore core;
	private string cutedPath;

        private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(BookmarkEditorToadlet));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	internal BookmarkEditorToadlet(IHighLevelSimpleClient client, NodeClientCore core) : base(client) {
		this.core = core;
		this.cutedPath = null;
	}

	/**
	 * Get all bookmark as a tree of &lt;li&gt;...&lt;/li&gt;s
	 */
	private void AddCategoryToList(BookmarkCategory cat, string path, HTMLNode list, BookmarkManager bookmarkManager) {
		IList<BookmarkItem> items = cat.GetItems();

		string edit = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.edit");
		string delete = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.delete");
		string cut = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.cut");
		string moveUp = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.moveUp");
		string moveDown = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.moveDown");
		string paste = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.paste");
		string addBookmark = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addBookmark");
		string addCategory = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addCategory");

		bool hasFriends = core.GetNode().GetDarknetConnections().Length > 0;

		for(int i = 0; i < items.Size(); i++) {
			BookmarkItem item =  items.JGet(i);
				
			string itemPath = URLEncoder.Encode(path + item.GetName(), false);
			HTMLNode li = new HTMLNode("li", "class", "item", item.GetVisibleName());
            string explain = item.GetShortDescription();
            if(explain != null && !explain.JIsEmpty()) {
            	li.AddChild("#", " (");
            	li.AddChild("#", explain);
            	li.AddChild("#", ")");
            }

			HTMLNode actions = new HTMLNode("span", "class", "actions");
			actions.AddChild("a", "href", "?action=edit&bookmark=" + itemPath).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/edit.png", edit, edit});

			actions.AddChild("a", "href", "?action=del&bookmark=" + itemPath).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/delete.png", delete, delete});

			if(cutedPath == null)
				actions.AddChild("a", "href", "?action=cut&bookmark=" + itemPath).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/cut.png", cut, cut});

			if(i != 0)
				actions.AddChild("a", "href", "?action=up&bookmark=" + itemPath).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/go-up.png", moveUp, moveUp});

			if(i != items.Size() - 1)
				actions.AddChild("a", "href", "?action=down&bookmark=" + itemPath).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/go-down.png", moveDown, moveDown});

			if(hasFriends)
				actions.AddChild("a", "href", "?action=share&bookmark=" + itemPath, NodeL10n.GetBase().GetString("BookmarkEditorToadlet.share"));

			li.AddChild(actions);
			list.AddChild(li);
		}

		IList<BookmarkCategory> cats = cat.GetSubCategories();
		for(int i = 0; i < cats.Size(); i++) {
			string catPath = path + cats.JGet(i).GetName() + '/';
			string catPathEncoded = URLEncoder.Encode(catPath, false);

			HTMLNode subCat = list.AddChild("li", "class", "cat", cats.JGet(i).GetVisibleName());

			HTMLNode actions = new HTMLNode("span", "class", "actions");

			actions.AddChild("a", "href", "?action=edit&bookmark=" + catPathEncoded).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/edit.png", edit, edit});

			actions.AddChild("a", "href", "?action=del&bookmark=" + catPathEncoded).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/delete.png", delete, delete});

			actions.AddChild("a", "href", "?action=addItem&bookmark=" + catPathEncoded).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/bookmark-new.png", addBookmark, addBookmark});

			actions.AddChild("a", "href", "?action=addCat&bookmark=" + catPathEncoded).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/folder-new.png", addCategory, addCategory});

			if(cutedPath == null)
				actions.AddChild("a", "href", "?action=cut&bookmark=" + catPathEncoded).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/cut.png", cut, cut});

			if(i != 0)
				actions.AddChild("a", "href", "?action=up&bookmark=" + catPathEncoded).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/go-up.png", moveUp, moveUp});

			if(i != cats.Size() - 1)
				actions.AddChild("a", "href", "?action=down&bookmark=" + catPathEncoded).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/go-down.png", moveDown, moveDown});

			if(cutedPath != null && !catPathEncoded.JStartsWith(cutedPath) && !catPathEncoded.JEquals(bookmarkManager.ParentPath(cutedPath)))
				actions.AddChild("a", "href", "?action=paste&bookmark=" + catPathEncoded).AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/paste.png", paste, paste});

			subCat.AddChild(actions);
			if(cats.JGet(i).Size() != 0)
				AddCategoryToList(cats.JGet(i), catPath, list.AddChild("li").AddChild("ul"), bookmarkManager);
		}
	}

	private void SendBookmarkFeeds(IHTTPRequest req, BookmarkItem item, string publicDescription) {
		foreach (DarknetPeerNode peer in core.GetNode().GetDarknetConnections())
			if(req.IsPartSet("node_" + peer.GetHashCode()))
				peer.SendBookmarkFeed(item.GetURI(), item.GetName(), publicDescription, item.HasAnActivelink());
	}

	private HTMLNode GetBookmarksList(BookmarkManager bookmarkManager) {
		HTMLNode bookmarks = new HTMLNode("ul", "id", "bookmarks");

		HTMLNode root = bookmarks.AddChild("li", "class", "cat root", "/");
		HTMLNode actions = new HTMLNode("span", "class", "actions");
		string addBookmark = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addBookmark");
		string addCategory = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addCategory");
		string paste = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.paste");
		actions.AddChild("a", "href", "?action=addItem&bookmark=/").AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/bookmark-new.png", addBookmark, addBookmark});
		actions.AddChild("a", "href", "?action=addCat&bookmark=/").AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/folder-new.png", addCategory, addCategory});

		if(cutedPath != null && !"/".JEquals(bookmarkManager.ParentPath(cutedPath)))
			actions.AddChild("a", "href", "?action=paste&bookmark=/").AddChild("img", new string[]{"src", "alt", "title"}, new string[]{"/static/icon/paste.png", paste, paste});

		root.AddChild(actions);
		AddCategoryToList(BookmarkManager.MAIN_CATEGORY, "/", root.AddChild("ul"), bookmarkManager);

		return bookmarks;
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx)
		{
	    if(!ctx.CheckFullAccess(this))
	        return;

		PageMaker pageMaker = ctx.GetPageMaker();
		BookmarkManager bookmarkManager = ctx.GetBookmarkManager();
		string editorTitle = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.title");
		string error = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.error");
		PageNode page = pageMaker.GetPageNode(editorTitle, ctx);
		HTMLNode content = page.GetContentNode();
		string originalBookmark = req.GetParam("bookmark");
		if(!req.GetParam("action").JIsEmpty() && !originalBookmark.JIsEmpty()) {
			string action = req.GetParam("action");
			string bookmarkPath;
			try {
				bookmarkPath = URLDecoder.Decode(originalBookmark, false);
			} catch(URLEncodedFormatException e) {
				pageMaker.GetInfobox("infobox-error", error, content, "bookmark-url-decode-error", false).
					AddChild("#", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.urlDecodeError"));
				WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			}
			Freenet.Clients.Http.Bookmark.Bookmark bookmark;

			if(bookmarkPath.JEndsWith("/"))
				bookmark = bookmarkManager.GetCategoryByPath(bookmarkPath);
			else
				bookmark = bookmarkManager.GetItemByPath(bookmarkPath);

			if(bookmark == null) {
				pageMaker.GetInfobox("infobox-error", error, content, "bookmark-does-not-exist", false).
					AddChild("#", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.bookmarkDoesNotExist", new string[]{"bookmark"}, new string[]{bookmarkPath}));
				this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			} else
				if("del".JEquals(action)) {

					string[] bm = new string[]{"bookmark"};
					string[] path = new string[]{bookmarkPath};
					string queryTitle = NodeL10n.GetBase().GetString("BookmarkEditorToadlet." + ((bookmark is BookmarkItem) ? "deleteBookmark" : "deleteCategory"));
					HTMLNode infoBoxContent = pageMaker.GetInfobox("infobox-query", queryTitle, content, "bookmark-delete", false);

					string query = NodeL10n.GetBase().GetString("BookmarkEditorToadlet." + ((bookmark is BookmarkItem) ? "deleteBookmarkConfirm" : "deleteCategoryConfirm"), bm, path);
					infoBoxContent.AddChild("p").AddChild("#", query);

					HTMLNode confirmForm = ctx.AddFormChild(infoBoxContent, "", "confirmDeleteForm");
					confirmForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"hidden", "bookmark", bookmarkPath});
					confirmForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.cancel")});
					confirmForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "confirmdelete", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.confirmDelete")});

				} else if("cut".JEquals(action))
					cutedPath = bookmarkPath;
				else if("paste".JEquals(action) && cutedPath != null) {

					bookmarkManager.MoveBookmark(cutedPath, bookmarkPath);
					bookmarkManager.StoreBookmarks();
					cutedPath = null;

				} else if("edit".JEquals(action) || "addItem".JEquals(action) || "addCat".JEquals(action) || "share".JEquals(action)) {
					bool isNew = "addItem".JEquals(action) || "addCat".JEquals(action);
					string header;
					switch (action) {
						case "edit":
							header = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.edit" + ((bookmark is BookmarkItem) ? "Bookmark" : "Category") + "Title");
							break;
						case "addItem":
							header = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addNewBookmark");
							break;
						case "share":
							header = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.share");
							break;
						default:
							header = NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addNewCategory");
							break;
					}

					HTMLNode actionBoxContent = pageMaker.GetInfobox("infobox-query", header, content, "bookmark-action", false);

					HTMLNode form = ctx.AddFormChild(actionBoxContent, "", "editBookmarkForm");

					form.AddChild("label", "for", "name", (NodeL10n.GetBase().GetString("BookmarkEditorToadlet.nameLabel") + ' '));
					form.AddChild("input", new string[]{"type", "id", "name", "size", "value"}, new string[]{"text", "name", "name", "20", !isNew ? bookmark.GetVisibleName() : ""});

					form.AddChild("br");
					if(("edit".JEquals(action) && bookmark is BookmarkItem) || "addItem".JEquals(action) || "share".JEquals(action)) {
						BookmarkItem item = isNew ? null : (BookmarkItem) bookmark;
						string key = !isNew ? item.GetKey() : "";
						form.AddChild("label", "for", "key", (NodeL10n.GetBase().GetString("BookmarkEditorToadlet.keyLabel") + ' '));
						form.AddChild("input", new string[] {"type", "id", "name", "size", "value"}, new string[] {"text", "key", "key", "50", key});
						form.AddChild("br");
						if("edit".JEquals(action) || "addItem".JEquals(action)) {
							form.AddChild("label", "for", "descB", (NodeL10n.GetBase().GetString("BookmarkEditorToadlet.descLabel") + ' '));
							form.AddChild("br");
							form.AddChild("textarea", new string[]{"id", "name", "row", "cols"}, new string[]{"descB", "descB", "3", "70"}, (isNew ? "" : item.GetDescription()));
							form.AddChild("br");
							form.AddChild("label", "for", "descB", (NodeL10n.GetBase().GetString("BookmarkEditorToadlet.explainLabel") + ' '));
							form.AddChild("br");
							form.AddChild("textarea", new string[]{"id", "name", "row", "cols"}, new string[]{"explain", "explain", "3", "70"}, (isNew ? "" : item.GetShortDescription()));
							form.AddChild("br");
						}
						form.AddChild("label", "for", "hasAnActivelink", (NodeL10n.GetBase().GetString("BookmarkEditorToadlet.hasAnActivelinkLabel") + ' '));
						if(!isNew && item.HasAnActivelink())
							form.AddChild("input", new string[]{"type", "id", "name", "checked"}, new string[]{"checkbox", "hasAnActivelink", "hasAnActivelink", JavaString.ValueOf(item.HasAnActivelink())});
						else
							form.AddChild("input", new string[]{"type", "id", "name"}, new string[]{"checkbox", "hasAnActivelink", "hasAnActivelink"});
						if(core.GetNode().GetDarknetConnections().Length > 0 && ("addItem".JEquals(action) || "share".JEquals(action))) {
							form.AddChild("br");
							form.AddChild("br");
							if (core.GetNode().IsFProxyJavascriptEnabled()) {
								form.AddChild("script", new string[] {"type", "src"}, new string[] {"text/javascript",  "/static/js/checkall.js"});
							}
							HTMLNode peerTable = form.AddChild("table", "class", "darknet_connections");
							if (core.GetNode().IsFProxyJavascriptEnabled()) {
								HTMLNode headerRow = peerTable.AddChild("tr");
								headerRow.AddChild("th").AddChild("input", new string[] { "type", "onclick" }, new string[] { "checkbox", "checkAll(this, 'darknet_connections')" });
								headerRow.AddChild("th", NodeL10n.GetBase().GetString("QueueToadlet.recommendToFriends"));
							} else {
								peerTable.AddChild("tr").AddChild("th", "colspan", "2", NodeL10n.GetBase().GetString("QueueToadlet.recommendToFriends"));
							}
							foreach (DarknetPeerNode peer in core.GetNode().GetDarknetConnections()) {
								HTMLNode peerRow = peerTable.AddChild("tr", "class", "darknet_connections_normal");
								peerRow.AddChild("td", "class", "peer-marker").AddChild("input", new string[] { "type", "name" }, new string[] { "checkbox", "node_" + peer.GetHashCode() });
								peerRow.AddChild("td", "class", "peer-name").AddChild("#", peer.GetName());
							}
							form.AddChild("label", "for", "descB", (NodeL10n.GetBase().GetString("BookmarkEditorToadlet.publicDescLabel") + ' '));
							form.AddChild("br");
							form.AddChild("textarea", new string[]{"id", "name", "row", "cols"}, new string[]{"descB", "publicDescB", "3", "70"}, (isNew ? "" : item.GetDescription()));
							form.AddChild("br");
						}
					}

					form.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"hidden", "bookmark", bookmarkPath});

					form.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"hidden", "action", req.GetParam("action")});

					form.AddChild("input", new string[]{"type", "value"}, new string[]{"submit", "share".JEquals(action) ? NodeL10n.GetBase().GetString("BookmarkEditorToadlet.share") : NodeL10n.GetBase().GetString("BookmarkEditorToadlet.save")});
				} else if("up".JEquals(action))
					bookmarkManager.MoveBookmarkUp(bookmarkPath, true);
				else if("down".JEquals(action))
					bookmarkManager.MoveBookmarkDown(bookmarkPath, true);
		}

		if(cutedPath != null) {
			HTMLNode infoBoxContent = 
				pageMaker.GetInfobox("infobox-normal", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.pasteTitle"), content, null, false);
			infoBoxContent.AddChild("#", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.pasteOrCancel"));
			HTMLNode cancelForm = ctx.AddFormChild(infoBoxContent, "/bookmarkEditor/", "cancelCutForm");
			cancelForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "cancelCut", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.cancelCut")});
			cancelForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"hidden", "action", "cancelCut"});
		}

		pageMaker.GetInfobox("infobox-normal", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.myBookmarksTitle"), content, "bookmark-title", false).
			AddChild(GetBookmarksList(bookmarkManager));

		HTMLNode addDefaultBookmarksForm = ctx.AddFormChild(content, "", "AddDefaultBookmarks");
		addDefaultBookmarksForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "AddDefaultBookmarks", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addDefaultBookmarks")});

		if(logDEBUG)
			Logger.Debug(this, "Returning:\n"+page.Generate());
		
		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest req, IToadletContext ctx)
		{
		PageMaker pageMaker = ctx.GetPageMaker();
		BookmarkManager bookmarkManager = ctx.GetBookmarkManager();
		PageNode page = pageMaker.GetPageNode(NodeL10n.GetBase().GetString("BookmarkEditorToadlet.title"), ctx);
		HTMLNode content = page.GetContentNode();

		if(req.IsPartSet("AddDefaultBookmarks")) {
			bookmarkManager.ReAddDefaultBookmarks();
			this.WriteTemporaryRedirect(ctx, "Ok", "/");
			return;
		}

		string bookmarkPath = req.GetPartAsStringFailsafe("bookmark", MAX_BOOKMARK_PATH_LENGTH);
		try {

			Freenet.Clients.Http.Bookmark.Bookmark bookmark;
			if(bookmarkPath.JEndsWith("/"))
				bookmark = bookmarkManager.GetCategoryByPath(bookmarkPath);
			else
				bookmark = bookmarkManager.GetItemByPath(bookmarkPath);
			if(bookmark == null && !req.IsPartSet("cancelCut")) {
				pageMaker.GetInfobox("infobox-error", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.error"), content, "bookmark-error", false).
					AddChild("#", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.bookmarkDoesNotExist", new string[]{"bookmark"}, new string[]{bookmarkPath}));
				this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			}


			string action = req.GetPartAsStringFailsafe("action", MAX_ACTION_LENGTH);

			if(req.IsPartSet("confirmdelete")) {
				bookmarkManager.RemoveBookmark(bookmarkPath);
				bookmarkManager.StoreBookmarks();
				pageMaker.GetInfobox("infobox-success", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.deleteSucceededTitle"), content, "bookmark-successful-delete", false).
					AddChild("p", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.deleteSucceeded"));

			} else if(req.IsPartSet("cancelCut"))
				cutedPath = null;
			else if("edit".JEquals(action) || "addItem".JEquals(action) || "addCat".JEquals(action)) {

				string name = "unnamed";
				if(req.IsPartSet("name"))
					name = req.GetPartAsStringFailsafe("name", MAX_NAME_LENGTH);

				Freenet.Clients.Http.Bookmark.Bookmark targetBookmark = bookmarkManager.GetBookmarkByPath(bookmarkManager.ParentPath(bookmarkPath) + name);
				if (!IsValidName(name) || (targetBookmark != null && targetBookmark != bookmark)) {
					AddNameError(pageMaker, content);
				} else if ("edit".JEquals(action)) {
					bookmarkManager.RenameBookmark(bookmarkPath, name);
					bool hasAnActivelink = req.IsPartSet("hasAnActivelink");
					if(bookmark is BookmarkItem) {
						BookmarkItem item = (BookmarkItem) bookmark;
						item.Update(new FreenetURI(req.GetPartAsStringFailsafe("key", MAX_KEY_LENGTH)), hasAnActivelink, req.GetPartAsStringFailsafe("descB", MAX_KEY_LENGTH), req.GetPartAsStringFailsafe("explain", MAX_EXPLANATION_LENGTH));
						SendBookmarkFeeds(req, item, req.GetPartAsStringFailsafe("publicDescB", MAX_KEY_LENGTH));
					}
					bookmarkManager.StoreBookmarks();

					pageMaker.GetInfobox("infobox-success", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.changesSavedTitle"), content, "bookmark-error", false).
						AddChild("p", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.changesSaved"));

				} else if("addItem".JEquals(action) || "addCat".JEquals(action)) {

					Freenet.Clients.Http.Bookmark.Bookmark newBookmark;
					if("addItem".JEquals(action)) {
						FreenetURI key = new FreenetURI(req.GetPartAsStringFailsafe("key", MAX_KEY_LENGTH));
						/* TODO:
						 * <nextgens> I suggest you implement a HTTPRequest.getBoolean(String name) using Fields.stringtobool
						 * <nextgens> HTTPRequest.getBoolean(String name, boolean default) even
						 * 
						 * - values as "on", "true", "yes" should be accepted.
						 */
						bool hasAnActivelink = req.IsPartSet("hasAnActivelink");
						newBookmark = new BookmarkItem(key, name,
								req.GetPartAsStringFailsafe("descB", MAX_KEY_LENGTH),
								req.GetPartAsStringFailsafe("explain", MAX_EXPLANATION_LENGTH),
								hasAnActivelink, bookmarkManager, ctx.GetAlertManager());
					} else {
						newBookmark = new BookmarkCategory(name);
					}

					bookmarkManager.AddBookmark(bookmarkPath, newBookmark);
					bookmarkManager.StoreBookmarks();
					if(newBookmark is BookmarkItem)
						SendBookmarkFeeds(req, (BookmarkItem) newBookmark, req.GetPartAsStringFailsafe("publicDescB", MAX_KEY_LENGTH));

					pageMaker.GetInfobox("infobox-success", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addedNewBookmarkTitle"), content, "bookmark-add-new", false).
						AddChild("p", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addedNewBookmark"));
				}
			}
			else if("share".JEquals(action))
				SendBookmarkFeeds(req, (BookmarkItem) bookmark, req.GetPartAsStringFailsafe("publicDescB", MAX_KEY_LENGTH));
		} catch(MalformedURLException mue) {
			pageMaker.GetInfobox("infobox-error", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.invalidKeyTitle"), content, "bookmark-error", false).
				AddChild("#", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.invalidKey"));
		}
		pageMaker.GetInfobox("infobox-normal", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.myBookmarksTitle"), content, "bookmarks", false).
			AddChild(GetBookmarksList(bookmarkManager));
		
		HTMLNode addDefaultBookmarksForm = ctx.AddFormChild(content, "", "AddDefaultBookmarks");
		addDefaultBookmarksForm.AddChild("input", new string[]{"type", "name", "value"}, new string[]{"submit", "AddDefaultBookmarks", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.addDefaultBookmarks")});

		this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	public override string Path() {
		return "/bookmarkEditor/";
	}

  private bool IsValidName(string name) {
    return !name.JIsEmpty() && !name.JContains("/");
  }

  private void AddNameError(PageMaker pageMaker, HTMLNode parent) {
    HTMLNode errorBox = pageMaker.GetInfobox(
            "infobox-error", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.invalidNameTitle"),
            parent, "bookmark-error", false);
    errorBox.AddChild("#", NodeL10n.GetBase().GetString("BookmarkEditorToadlet.invalidName"));
  }

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
