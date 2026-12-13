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

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * @author David 'Bombe' Roden &lt;bombe@freenetproject.org&gt;
 * @version $Id$
 */
public abstract partial class LocalFileBrowserToadlet : Toadlet {	
	protected internal readonly NodeClientCore core;
	private static readonly int MAX_POST_SIZE = 1024*1024;

	public LocalFileBrowserToadlet (NodeClientCore core, IHighLevelSimpleClient highLevelSimpleClient) : base(highLevelSimpleClient) {
		this.core = core;
	}
	
	public abstract override string Path();
	
	protected internal abstract string PostTo();
	
	/**
	 * Last directory from which an action was performed. If accessible, this is used instead of the fallback
	 * default directory.
	 */
	private FileInfo lastSuccessful;

	/**
	 * Part set when a directory is selected.
	 */
	public const string selectDir = "select-dir";

	/**
	 * Part set when a file is selected.
	 */
	public const string selectFile = "select-file";

	/**
	 * Part set when a directory is changed.
	 */
	public const string changeDir = "change-dir";

	/**
	 * @return Part which contains selected directory or file.
	 */
	protected internal virtual string FilenameField() {
		return "filename";
	}

	/**
	 * Whether the directory is allowed for the purposes of the specific browser. For example, do the node settings
	 * allow downloading to the given directory?
	 * @param path The path to check permissions for.
	 * @return Whether browsing that directory is allowed. If it is not, the LocalFileBrowserToadlet will not render
	 * a selection button or directory-changing button for it.
	 */
	protected internal abstract bool AllowedDir(FileInfo path);
	
	/**
	 * Performs sanity checks and generates parameter persistence fields.
	 * @param set page parts/parameters
	 * @return fieldPairs correct fields to persist for this browser type
	 */
	protected internal abstract Dictionary<string, string> PersistenceFields (Dictionary<string, string> set);

	/**
	 * Determines the appropriate directory to start out in for the given browser. If a path is not already
	 * specified, the browser will attempt to display this directory.
	 * @return path to directory
	 */
	protected internal abstract string StartingDir();

	/**
	 * Determines the appropriate directory to start out in if browsing for something to upload.
	 * @return If all directories or no directories are allowed, returns the user's home directory.
	 * Otherwise, returns the first allowed directory.
	 */
	protected internal virtual string DefaultUploadDir() {
		if ((core.GetAllowedUploadDirs().Length == 1 && core.GetAllowedUploadDirs()[0].ToString().JEquals("all"))
		        || core.GetAllowedUploadDirs().Length == 0) {
			/* If all directories are allowed, or none are, go for the home directory.
			 * If none are allowed, any directory will result in an error anyway.
			 */
			return JavaSystem.GetProperty("user.home");
		}
		//If locations are explicitly specified take the first one.
		return core.GetAllowedUploadDirs()[0].GetAbsolutePath();
	}

	/**
	 * Determines the appropriate directory to start out in if browsing for something to download.
	 * @return If all directories or no directories are allowed, the default downloads directory is returned.
	 * Otherwise, returns the first allowed directory.
	 */
	protected internal virtual string DefaultDownloadDir() {
		if ((core.GetAllowedDownloadDirs().Length == 1 && core.GetAllowedDownloadDirs()[0].ToString().JEquals("all"))
		        || core.GetAllowedDownloadDirs().Length == 0) {
			/* If all directories are allowed, or none are, go for the default download directory.
			 * If none are allowed, any directory will result in an error anyway.
			 */
			return core.GetDownloadsDir().GetAbsolutePath();
		}
		//If locations are explicitly specified take the first one.
		return core.GetAllowedDownloadDirs()[0].GetAbsolutePath();
	}

	/**
	 * Renders directory selection button with selectDir and filenameField() set.
	 * @param node Node to add the button to.
	 * @param absolutePath Path to set the filenameField() field to.
	 * @param persistence Additional persistence fields to include.
	 */
	protected internal virtual void CreateSelectDirectoryButton (HTMLNode node, string absolutePath, HTMLNode persistence) {
		node.AddChild("input",
		        new string[]{"type", "name", "value"},
		        new string[]{"submit", selectDir, L10n("insert")});
		node.AddChild("input",
		        new string[]{"type", "name", "value"},
		        new string[]{"hidden", FilenameField(), absolutePath});
		node.AddChild(persistence);
	}

	/**
	 * Renders file selection button with selectFile and filenameField() set.
	 * @param node Node to add the button to.
	 * @param absolutePath Path to set the filenameField() field to.
	 * @param persistence Additional persistence fields to include.
	 */
	protected internal virtual void CreateSelectFileButton (HTMLNode node, string absolutePath, HTMLNode persistence) {
		node.AddChild("input",
		        new string[]{"type", "name", "value"},
		        new string[]{"submit", selectFile, L10n("insert")});
		node.AddChild("input",
		        new string[]{"type", "name", "value"},
		        new string[]{"hidden", FilenameField(), absolutePath});
		node.AddChild(persistence);
	}

	/**
	 * Renders directory changing button with changeDir and filenameField() set.
	 * @param node Node to add the button to.
	 * @param path Path to set the "path" field to.
	 * @param persistence Additional persistence fields to include.
	 */
	private void CreateChangeDirButton (HTMLNode node, string buttonText, string path, HTMLNode persistence) {
		node.AddChild("input",
		        new string[]{"type", "name", "value"},
		        new string[]{"submit", changeDir, buttonText});
		node.AddChild("input",
		        new string[]{"type", "name", "value"},
		        new string[]{"hidden", "path", path});
		node.AddChild(persistence);
	}
	
	/**
	 * Returns a Hashtable of all URL parameters.
	 * @param request contains URL parameters
	 * @return Hashtable of all GET params.
	 */
	private Dictionary<string, string> ReadGET (IHTTPRequest request) {
		Dictionary<string, string> set = new Dictionary<string, string>();
		foreach (string key in request.GetParameterNames()) {
			set.JPut(key, request.GetParam(key));
		}
		return set;
	}
	
	/**
	 * Returns a Hashtable of all POST parts up to a length of 1024*1024 characters.
	 * @param request contains POST parts
	 * @return set a Hashtable of all POST parts.
	 */
	private Dictionary<string, string> ReadPOST (IHTTPRequest request) {
		Dictionary<string, string> set = new Dictionary<string, string>();
		foreach (string key in request.GetParts()) {
			set.JPut(key, request.GetPartAsStringFailsafe(key, MAX_POST_SIZE));
		}
		return set;
	}
	
	/**
	 * Renders hidden fields.
	 * @param fieldPairs Pairs of values to be rendered
	 * @return result HTMLNode containing hidden persistence fields
	 */
	private HTMLNode RenderPersistenceFields (Dictionary<string, string> fieldPairs) {
		HTMLNode result = new HTMLNode("div", "id", "persistenceFields");
		foreach (KeyValuePair<string,string> entry in fieldPairs) {
			result.AddChild("input", 
			        new string[] { "type", "name", "value" },
			        new string[] { "hidden", entry.GetKey(), entry.GetValue() });
		}
		return result;
	}

	private string SelectedValue(IHTTPRequest request) {
		if (request.IsParameterSet(FilenameField()) &&
		    (request.IsParameterSet(selectDir) || request.IsParameterSet(selectFile))) {
			//Request is a GET.
			return request.GetParam(FilenameField());
		} else if (request.IsPartSet(FilenameField()) &&
		           (request.IsPartSet(selectDir) || request.IsPartSet(selectFile))) {
			//Request is a POST.
			return request.GetPartAsStringFailsafe(FilenameField(), MAX_POST_SIZE);
		}
		return null;
	}

	/**
	 * @param uri is unused,
	 * @param request contains parameters.
	 * @param ctx allows page rendering and permissions checks.
	 * @exception ToadletContextClosedException Access is denied: uploading might be disabled overall.
	 *                                                            The user might be denied access to this directory,
	 *                                                            which could be their home directory.
	 * @exception IOException Something file-related went wrong.
	 * @see <a href="freenet/clients/http/Toadlet#findSupportedMethods()">findSupportedMethods</a>
	 * @see "java.net.URI"
	 * @see "<a href="freenet/clients/http/ToadletContext.html">ToadletContext</a>
	 */
	public override void HandleMethodGET (JavaURI uri, IHTTPRequest request, IToadletContext ctx)
	        {
		RenderPage(PersistenceFields(ReadGET(request)), request.GetParam("path"), ctx, SelectedValue(request));
	}

	public virtual void HandleMethodPOST (JavaURI uri, IHTTPRequest request, IToadletContext ctx)
	        {
		RenderPage(PersistenceFields(ReadPOST(request)), request.GetPartAsStringFailsafe("path", MAX_POST_SIZE),
		           ctx, SelectedValue(request));
	}

	/**
	 * Presents a file selection screen, or a something has been selected notes its directory and redirects to the
	 * POST target.
	 * @param fieldPairs fields which are to be persisted between views
	 * @param path current path to display
	 * @param ctx context used for rendering
	 * @param filename a filename if a file or directory is selected, NULL if not.
	 * @throws ToadletContextClosedException
	 * @throws IOException
	 * @throws RedirectException
	 */
	private void RenderPage (Dictionary<string, string> fieldPairs, string path, IToadletContext ctx, string filename)
	        {
		HTMLNode persistenceFields = RenderPersistenceFields(fieldPairs);

		if (filename != null) {
			FileInfo file = new FileInfo(filename);
			if (file.IsDirectory()) lastSuccessful = file.GetAbsoluteFile();
			else lastSuccessful = file.GetParentFile().GetAbsoluteFile();

			try {
				throw new RedirectException(PostTo());
			} catch (URISyntaxException e) {
				SendErrorPage(ctx, 500, NodeL10n.GetBase().GetString("Toadlet.internalErrorPleaseReport"),
				              e.Message);
			}
		}

		if (path.JIsEmpty()) {
			if (lastSuccessful != null && lastSuccessful.IsDirectory() && AllowedDir(lastSuccessful)) {
				path = lastSuccessful.GetAbsolutePath();
			} else {
				path = StartingDir();
			}
		}

		FileInfo currentPath = new FileInfo(path).GetCanonicalFile();
		//For use in error messages.
		string attemptedPath = currentPath == null ? "null" : currentPath.GetAbsolutePath();

		PageMaker pageMaker = ctx.GetPageMaker();

		if (currentPath != null && !AllowedDir(currentPath)) {
			PageNode page = pageMaker.GetPageNode(L10n("listingTitle", "path", attemptedPath), ctx);
			pageMaker.GetInfobox("infobox-error",  "Forbidden", page.GetContentNode(), "access-denied", true).
			        AddChild("#", L10n("dirAccessDenied"));

			SendErrorPage(ctx, 403, "Forbidden", L10n("dirAccessDenied"));
			return;
		}

		PageNode page_1;

		if (currentPath != null && currentPath.JExists() && currentPath.IsDirectory() && currentPath.CanRead()) {
			page_1 = pageMaker.GetPageNode(L10n("listingTitle", "path",
			        currentPath.GetAbsolutePath()), ctx);
			HTMLNode contentNode = page_1.GetContentNode();
			if (ctx.IsAllowedFullAccess()) contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
			
			HTMLNode infoboxDiv = contentNode.AddChild("div", "class", "infobox");
			infoboxDiv.AddChild("div", "class", "infobox-header", L10n("listing", "path",
			        currentPath.GetAbsolutePath()));
			HTMLNode listingDiv = infoboxDiv.AddChild("div", "class", "infobox-content");
			
			FileInfo[] files = currentPath.ListFiles();
			
			if (files == null) {
				SendErrorPage(ctx, 403, "Forbidden", L10n("dirAccessDenied"));
				return;
			}
			
			JavaArrays.Sort(files, new Comparator_Anon1(this));
			HTMLNode listingTable = listingDiv.AddChild("table", "class", "directory-listing");
			HTMLNode headerRow = listingTable.AddChild("tr");
			headerRow.AddChild("th");
			headerRow.AddChild("th", L10n("fileHeader"));
			headerRow.AddChild("th", L10n("sizeHeader"));
			/* add filesystem roots (fsck windows) */
			foreach (FileInfo currentRoot in JavaFile.ListRoots()) {
				if (AllowedDir(currentRoot)) {
				HTMLNode rootRow = listingTable.AddChild("tr");
				rootRow.AddChild("td");
				HTMLNode rootLinkCellNode = rootRow.AddChild("td");
				HTMLNode rootLinkFormNode = ctx.AddFormChild(rootLinkCellNode, Path(),
				        "insertLocalFileForm");
					CreateChangeDirButton(rootLinkFormNode, currentRoot.GetCanonicalPath(),
					        currentRoot.GetAbsolutePath(), persistenceFields);
				rootRow.AddChild("td");
				}
			}
			/* add back link */
			if (currentPath.GetParent() != null) {
				if (AllowedDir(currentPath.GetParentFile())) {
				HTMLNode backlinkRow = listingTable.AddChild("tr");
				backlinkRow.AddChild("td");
				HTMLNode backLinkCellNode = backlinkRow.AddChild("td");
				HTMLNode backLinkFormNode = ctx.AddFormChild(backLinkCellNode, Path(),
				        "insertLocalFileForm");
					CreateChangeDirButton(backLinkFormNode, "..", currentPath.GetParent(), persistenceFields);
				backlinkRow.AddChild("td");
				}
			}
			foreach (FileInfo currentFile in files) {
				if(currentFile.IsHidden()) {
					// It won't be inserted if we insert the whole folder.
					// So lets just ignore it, less confusing.
					// FIXME in advanced mode, show them, and have a different style, and a toggle for whether to include them in a folder insert.
					continue;
				}
				HTMLNode fileRow = listingTable.AddChild("tr");
				if (currentFile.IsDirectory()) {
					if (currentFile.CanRead()) {
						// Select directory
						if (AllowedDir(currentFile)) {
						HTMLNode cellNode = fileRow.AddChild("td");
						HTMLNode formNode = ctx.AddFormChild(cellNode, Path(),
						        "insertLocalFileForm");

							CreateSelectDirectoryButton(formNode, currentFile.GetAbsolutePath(),
							        persistenceFields);

						// Change directory
						HTMLNode directoryCellNode = fileRow.AddChild("td");
						HTMLNode directoryFormNode = ctx.AddFormChild(directoryCellNode, Path(),
						        "insertLocalFileForm");
							CreateChangeDirButton(directoryFormNode, currentFile.GetName(),
							        currentFile.GetAbsolutePath(), persistenceFields);
						}
					} else {
						fileRow.AddChild("td");
						fileRow.AddChild("td", "class", "unreadable-file",
						        currentFile.GetName());
					}
					fileRow.AddChild("td");
				} else {
					if (currentFile.CanRead()) {
						//Select file
						HTMLNode cellNode = fileRow.AddChild("td");
						HTMLNode formNode = ctx.AddFormChild(cellNode, Path(),
						        "insertLocalFileForm");
						CreateSelectFileButton(formNode, currentFile.GetAbsolutePath(),
						        persistenceFields);
						
						fileRow.AddChild("td", currentFile.GetName());
						fileRow.AddChild("td", "class", "right-align",
						        SizeUtil.FormatSize(currentFile.Length, true));
					} else {
						fileRow.AddChild("td");
						fileRow.AddChild("td", "class", "unreadable-file",
						        currentFile.GetName());
						fileRow.AddChild("td", "class", "right-align",
						        SizeUtil.FormatSize(currentFile.Length, true));
					}
				}
			}
		} else {
			page_1 = pageMaker.GetPageNode(L10n("listingTitle", "path", attemptedPath), ctx);
			HTMLNode contentNode = page_1.GetContentNode();
			if (ctx.IsAllowedFullAccess()) contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
			
			HTMLNode infoboxDiv = contentNode.AddChild("div", "class", "infobox");
			infoboxDiv.AddChild("div", "class", "infobox-header", L10n("listing", "path", attemptedPath));
			HTMLNode listingDiv = infoboxDiv.AddChild("div", "class", "infobox-content");

			listingDiv.AddChild("#", L10n("dirCannotBeRead", "path", attemptedPath));
			HTMLNode ulNode = listingDiv.AddChild("ul");
			ulNode.AddChild("li", L10n("checkPathExist"));
			ulNode.AddChild("li", L10n("checkPathIsDir"));
			ulNode.AddChild("li", L10n("checkPathReadable"));
		}
		WriteHTMLReply(ctx, 200, "OK", page_1.Generate());
	}

	private string L10n (string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("LocalFileInsertToadlet."+key,
		        new string[] { pattern },
		        new string[] { value });
	}

	private string L10n(string msg) {
		return NodeL10n.GetBase().GetString("LocalFileInsertToadlet."+msg);
	}

	public partial class Comparator_Anon1 : IComparer<FileInfo> {
	internal LocalFileBrowserToadlet outer;

		internal Comparator_Anon1(LocalFileBrowserToadlet outer) : base() { this.outer = outer; }

				public virtual int Compare(FileInfo firstFile, FileInfo secondFile) {
					/* Put directories above files, sorting each alphabetically and
					 * case-insensitively.
					 */
					if (firstFile.IsDirectory() && !secondFile.IsDirectory()) {
						return -1;
					}
					if (!firstFile.IsDirectory() && secondFile.IsDirectory()) {
						return 1;
					}
					return firstFile.GetName().CompareToIgnoreCase(secondFile.GetName());
				}
			
	}
}
