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
using FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode;
using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;
using COMPRESS_STATE = Freenet.Clients.Fcp.ClientPut.COMPRESS_STATE;
using UploadFrom = Freenet.Clients.Fcp.ClientPutBase.UploadFrom;
using Persistence = Freenet.Clients.Fcp.ClientRequest.Persistence;
using PHYSICAL_THREAT_LEVEL = Freenet.Node.SecurityLevels.PHYSICAL_THREAT_LEVEL;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;
using Type = Freenet.Node.UserAlerts.IUserEvent.Type;

namespace Freenet.Clients.Http;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class QueueToadlet : Toadlet, IRequestCompletionCallback, ILinkEnabledCallback {

	public partial class QueueColumn : JavaEnum<QueueColumn> {
	public static readonly QueueColumn IDENTIFIER = new QueueColumn(0, "IDENTIFIER");
	public static readonly QueueColumn SIZE = new QueueColumn(1, "SIZE");
	public static readonly QueueColumn MIME_TYPE = new QueueColumn(2, "MIME_TYPE");
	public static readonly QueueColumn PERSISTENCE = new QueueColumn(3, "PERSISTENCE");
	public static readonly QueueColumn KEY = new QueueColumn(4, "KEY");
	public static readonly QueueColumn FILENAME = new QueueColumn(5, "FILENAME");
	public static readonly QueueColumn PRIORITY = new QueueColumn(6, "PRIORITY");
	public static readonly QueueColumn FILES = new QueueColumn(7, "FILES");
	public static readonly QueueColumn TOTAL_SIZE = new QueueColumn(8, "TOTAL_SIZE");
	public static readonly QueueColumn PROGRESS = new QueueColumn(9, "PROGRESS");
	public static readonly QueueColumn REASON = new QueueColumn(10, "REASON");
	public static readonly QueueColumn LAST_ACTIVITY = new QueueColumn(11, "LAST_ACTIVITY");
	public static readonly QueueColumn LAST_FAILURE = new QueueColumn(12, "LAST_FAILURE");
	public static readonly QueueColumn COMPAT_MODE = new QueueColumn(13, "COMPAT_MODE");

	internal QueueColumn(int __ordinal, string __name) : base(__ordinal, __name) { }
}

	public partial class QueueType : JavaEnum<QueueType> {
	public static readonly QueueType CompletedDownloadToTemp = new QueueType(0, "CompletedDownloadToTemp", true, false, false);
	public static readonly QueueType CompletedDownloadToDisk = new QueueType(1, "CompletedDownloadToDisk", true, false, false);
	public static readonly QueueType CompletedUpload = new QueueType(2, "CompletedUpload", true, false, true);
	public static readonly QueueType CompletedDirUpload = new QueueType(3, "CompletedDirUpload", true, false, true);
	public static readonly QueueType FailedDownload = new QueueType(4, "FailedDownload", false, true, false);
	public static readonly QueueType FailedUpload = new QueueType(5, "FailedUpload", false, true, true);
	public static readonly QueueType FailedDirUpload = new QueueType(6, "FailedDirUpload", false, true, true);
	public static readonly QueueType FailedBadMIMEType = new QueueType(7, "FailedBadMIMEType", false, true, false);
	public static readonly QueueType FailedUnknownMIMEType = new QueueType(8, "FailedUnknownMIMEType", false, true, false);
	public static readonly QueueType UncompletedDownload = new QueueType(9, "UncompletedDownload", false, false, false);
	public static readonly QueueType UncompletedUpload = new QueueType(10, "UncompletedUpload", false, false, true);
	public static readonly QueueType UncompletedDirUpload = new QueueType(11, "UncompletedDirUpload", false, false, true);


		internal bool isCompleted;
		internal bool isFailed;
		internal bool isUpload;

		internal QueueType(int __ordinal, string __name, bool isCompleted, bool isFailed, bool isUpload) : base(__ordinal, __name) {
			this.isCompleted = isCompleted;
			this.isFailed = isFailed;
			this.isUpload = isUpload;
		}
	}

	private static readonly int MAX_IDENTIFIER_LENGTH = 1024*1024;
	internal static readonly int MAX_FILENAME_LENGTH = 1024*1024;
	private const int MAX_TYPE_LENGTH = 1024;
	internal static readonly int MAX_KEY_LENGTH = 1024*1024;

	private NodeClientCore core;
	internal FCPServer fcp;
	private FileInsertWizardToadlet fiw;

	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(QueueToadlet));
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;
	}

	internal virtual void SetFIW(FileInsertWizardToadlet fiw) {
		this.fiw = fiw;
	}

	private bool isReversed;
	private readonly bool uploads;

    private const string KEY_LIST_LOCATION = "listKeys.txt";

	public QueueToadlet(NodeClientCore core, FCPServer fcp, IHighLevelSimpleClient client, bool uploads) : base(client) { this.isReversed = false;
		this.core = core;
		this.fcp = fcp;
		this.uploads = uploads;
		if(fcp == null) throw new NullReferenceException();
		fcp.SetCompletionCallback(this);
		try {
			LoadCompletedIdentifiers();
		} catch (PersistenceDisabledException e) {
			// The user will know soon enoughUpdate Toadlet.java
		}
	}
	
	public virtual void HandleMethodPOST(JavaURI uri, IHTTPRequest request, IToadletContext ctx) {

		if(container.PublicGatewayMode() && !ctx.IsAllowedFullAccess()) {
		    SendUnauthorizedPage(ctx);
			return;
		}

		try {
			// Browse... button on upload page
			if (request.IsPartSet("insert-local")) {
				
				FreenetURI insertURI;
				string keyType = request.GetPartAsStringFailsafe("keytype", 10);
				if ("CHK".JEquals(keyType)) {
					insertURI = new FreenetURI("CHK@");
					if(fiw != null)
						fiw.ReportCanonicalInsert();
				} else if("SSK".JEquals(keyType)) {
					insertURI = new FreenetURI("SSK@");
					if(fiw != null)
						fiw.ReportRandomInsert();
				} else if("specify".JEquals(keyType)) {
					try {
						string u = request.GetPartAsStringFailsafe("key", MAX_KEY_LENGTH);
						insertURI = new FreenetURI(u);
						if(logMINOR)
							Logger.Minor(this, "Inserting key: "+insertURI+" ("+u+")");
					} catch (MalformedURLException mue1) {
						WriteError(L10n("errorInvalidURI"),
							   L10n("errorInvalidURIToU"), ctx, false, true);
						return;
					}
				} else {
					WriteError(L10n("errorMustSpecifyKeyTypeTitle"),
						   L10n("errorMustSpecifyKeyType"), ctx, false, true);
					return;
				}
				MultiValueTable<string, string> responseHeaders = MultiValueTable.From(
					"Location",
					LocalFileInsertToadlet.PATH
						+ "?key=" + insertURI.ToASCIIString()
						+ "&compress=" + (!(request.GetPartAsStringFailsafe("compress", 128).JIsEmpty()))
						+ "&compatibilityMode=" + request.GetPartAsStringFailsafe("compatibilityMode", 100)
						+ "&overrideSplitfileKey=" + request.GetPartAsStringFailsafe("overrideSplitfileKey", 65)
				);
				ctx.SendReplyHeaders(302, "Found", responseHeaders, null, 0);
				return;
			} else if (request.IsPartSet("select-location")) {
				try {
					throw new RedirectException(LocalDirectoryConfigToadlet.BasePath()+"/downloads/");
				} catch (URISyntaxException e) {
					//Shouldn't happen, path is defined as such.
				}
			}

			if(request.IsPartSet("delete_request") && !request.GetPartAsStringFailsafe("delete_request", 128).JIsEmpty()) {
				// Confirm box
				PageNode page = ctx.GetPageMaker().GetPageNode(L10n("confirmDeleteTitle"), ctx);
				HTMLNode inner = page.GetContentNode();
				HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-warning", L10n("confirmDeleteTitle"), inner, "confirm-delete-title", true);
				
				HTMLNode deleteNode = new HTMLNode("p");
				HTMLNode deleteForm = ctx.AddFormChild(deleteNode, Path(), "queueDeleteForm");
				HTMLNode infoList = deleteForm.AddChild("ul");
				
				foreach (string part__ in request.GetParts()) { string part = part__;
					if(!part.JStartsWith("identifier-")) continue;
					part = part.JSubstring("identifier-".Length);
					if(part.Length > 50) continue; // It's just a number 
					
					string identifier = request.GetPartAsStringFailsafe("identifier-"+part, MAX_IDENTIFIER_LENGTH);
					if(identifier == null) continue;
					string filename = request.GetPartAsStringFailsafe("filename-"+part, MAX_FILENAME_LENGTH);
					string keyString = request.GetPartAsStringFailsafe("key-"+part, MAX_KEY_LENGTH);
					string type = request.GetPartAsStringFailsafe("type-"+part, MAX_TYPE_LENGTH);
					string size = request.GetPartAsStringFailsafe("size-"+part, 50);
					if(filename != null) {
						HTMLNode line = infoList.AddChild("li");
						line.AddChild("#", NodeL10n.GetBase().GetString("FProxyToadlet.filenameLabel")+" ");
						if(keyString != null) {
							line.AddChild("a", "href", "/"+keyString, filename);
						} else {
							line.AddChild("#", filename);
						}
					}
					if(type != null && !type.JIsEmpty()) {
						HTMLNode line = infoList.AddChild("li");
						bool finalized = request.IsPartSet("finalizedType");
						line.AddChild("#", NodeL10n.GetBase().GetString("FProxyToadlet."+(finalized ? "mimeType" : "expectedMimeType"), new string[] { "mime" }, new string[] { type }));
					}
					if(size != null) {
						HTMLNode line = infoList.AddChild("li");
						line.AddChild("#", NodeL10n.GetBase().GetString("FProxyToadlet.sizeLabel") + " " + size);
					}
					infoList.AddChild("#", L10n("deleteFileFromTemp"));
					infoList.AddChild("input", new string[] { "type", "name", "value", "checked" },
						new string[] { "checkbox", "identifier-"+part, identifier, "checked" });
				}
				
				content.AddChild("p", L10n("confirmDelete"));
				content.AddChild(deleteNode);

				deleteForm.AddChild("input",
					new string[] { "type", "name", "value" },
					new string[] { "submit", "remove_request", NodeL10n.GetBase().GetString("Toadlet.yes") });
				deleteForm.AddChild("input",
					new string[] { "type", "name", "value" },
					new string[] { "submit", "cancel", NodeL10n.GetBase().GetString("Toadlet.no") });

				this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			} else if(request.IsPartSet("remove_request") && !request.GetPartAsStringFailsafe("remove_request", 128).JIsEmpty()) {
				// Remove all requested (i.e. selected) requests from the queue, regardless of
				// their status
				// FIXME optimise into a single database job.
				
				string identifier = "";
				try {
					foreach (string part in request.GetParts()) {
						if(!part.JStartsWith("identifier-")) continue;
						identifier = part.JSubstring("identifier-".Length);
						if(identifier.Length > 50) continue;
						identifier = request.GetPartAsStringFailsafe(part, MAX_IDENTIFIER_LENGTH);
						if(logMINOR) Logger.Minor(this, "Removing "+identifier);
						fcp.RemoveGlobalRequestBlocking(identifier);
					}
				} catch (MessageInvalidException e) {
					this.SendErrorPage(ctx, 200,
							L10n("failedToRemoveRequest"),
							L10n("failedToRemove",
								new string[]{ "id", "message" },
								new string[]{ identifier, e.Message}
							));
					return;
				} catch (PersistenceDisabledException e) {
					SendPersistenceDisabledError(ctx);
					return;
				}
				WritePermanentRedirect(ctx, "Done", Path());
				return;
			} else if(request.IsPartSet("remove_finished_uploads_request") && !request.GetPartAsStringFailsafe("remove_finished_uploads_request", 128).JIsEmpty()) {
				// Remove all finished single-file uploads
				string identifier = "";
				try {
					RequestStatus[] reqs = fcp.GetGlobalRequests();
					foreach (RequestStatus r in reqs) {
						if (r is UploadFileRequestStatus) {
							UploadFileRequestStatus upload = (UploadFileRequestStatus) r;
							if (upload.HasSucceeded()) {
								identifier = upload.GetIdentifier();
								fcp.RemoveGlobalRequestBlocking(identifier);
							}
						}
					}
				} catch (MessageInvalidException e) {
					this.SendErrorPage(ctx, 200,
							L10n("failedToRemoveRequest"),
							L10n("failedToRemove",
								new string[]{ "id", "message" },
								new string[]{ identifier, e.Message}
							));
					return;
				} catch (PersistenceDisabledException e) {
					SendPersistenceDisabledError(ctx);
					return;
				}
				WritePermanentRedirect(ctx, "Done", Path());
				return;
				
			} else if(request.IsPartSet("remove_finished_downloads_request") && !request.GetPartAsStringFailsafe("remove_finished_downloads_request", 128).JIsEmpty()) {
				// Remove all finished downloads
				string identifier = "";
				try {
					RequestStatus[] reqs = fcp.GetGlobalRequests();
					foreach (RequestStatus r in reqs) {
						if (r is DownloadRequestStatus) {
							DownloadRequestStatus download = (DownloadRequestStatus) r;
							if (download.IsPersistent() && download.HasSucceeded() && download.IsTotalFinalized() && !download.ToTempSpace()) {
								identifier = download.GetIdentifier();
								fcp.RemoveGlobalRequestBlocking(identifier);
							}
						}
					}
				} catch (MessageInvalidException e) {
					this.SendErrorPage(ctx, 200,
							L10n("failedToRemoveRequest"),
							L10n("failedToRemove",
								new string[]{ "id", "message" },
								new string[]{ identifier, e.Message}
							));
					return;
				} catch (PersistenceDisabledException e) {
					SendPersistenceDisabledError(ctx);
					return;
				}
				WritePermanentRedirect(ctx, "Done", Path());
				return;
			}
			else if(request.IsPartSet("restart_request") && !request.GetPartAsStringFailsafe("restart_request", 128).JIsEmpty()) {
				bool disableFilterData = request.IsPartSet("disableFilterData");
				
				
				string identifier = "";
				foreach (string part in request.GetParts()) {
					if(!part.JStartsWith("identifier-")) continue;
					identifier = part.JSubstring("identifier-".Length);
					if(identifier.Length > 50) continue;
					identifier = request.GetPartAsStringFailsafe(part, MAX_IDENTIFIER_LENGTH);
					if(logMINOR) Logger.Minor(this, "Restarting "+identifier);
					try {
						fcp.RestartBlocking(identifier, disableFilterData);
					} catch (PersistenceDisabledException e) {
						SendPersistenceDisabledError(ctx);
						return;
					}
				}
				WritePermanentRedirect(ctx, "Done", Path());
				return;
			} else if(request.IsPartSet("panic") && !request.GetPartAsStringFailsafe("panic", 128).JIsEmpty()) {
				if(SimpleToadletServer.noConfirmPanic) {
					core.GetNode().KillMasterKeysFile();
					core.GetNode().Panic();
					SendPanicingPage(ctx);
					core.GetNode().FinishPanic();
					return;
				} else {
					SendConfirmPanicPage(ctx);
					return;
				}
			} else if(request.IsPartSet("confirmpanic") && !request.GetPartAsStringFailsafe("confirmpanic", 128).JIsEmpty()) {
				core.GetNode().KillMasterKeysFile();
				core.GetNode().Panic();
				SendPanicingPage(ctx);
				core.GetNode().FinishPanic();
				return;
			} else if(request.IsPartSet("download")) {
				// Queue a download
				if(!request.IsPartSet("key")) {
					WriteError(L10n("errorNoKey"), L10n("errorNoKeyToD"), ctx);
					return;
				}
				string expectedMIMEType = null;
				if(request.IsPartSet("type")) {
					expectedMIMEType = request.GetPartAsStringFailsafe("type", MAX_TYPE_LENGTH);
				}
				FreenetURI fetchURI;
				try {
					fetchURI = new FreenetURI(request.GetPartAsStringFailsafe("key", MAX_KEY_LENGTH));
				} catch (MalformedURLException e) {
					WriteError(L10n("errorInvalidURI"), L10n("errorInvalidURIToD"), ctx);
					return;
				}
				string persistence = request.GetPartAsStringFailsafe("persistence", 32);
				string returnType = request.GetPartAsStringFailsafe("return-type", 32);
				bool filterData = request.IsPartSet("filterData");
				string downloadPath;
				FileInfo downloadsDir = null;
				//Download to disk disabled and initialized.
				if (request.IsPartSet("path") && !FProxyToadlet.IsDownloadDisabledOrUnsafe(ctx, core)) {
					downloadPath = request.GetPartAsStringFailsafe("path", MAX_FILENAME_LENGTH);
					try {
						downloadsDir = GetDownloadsDir(downloadPath);
					} catch (NotAllowedException e) {
						DownloadDisallowedPage(e, downloadPath, ctx);
						return;
					}
				//Downloading to disk not initialized and/or disabled.
				} else returnType = "direct";
				try {
					fcp.MakePersistentGlobalRequestBlocking(fetchURI, filterData, expectedMIMEType, persistence, returnType, false, downloadsDir);
				} catch (NotAllowedException e) {
					this.WriteError(L10n("errorDToDisk"), L10n("errorDToDiskConfig"), ctx);
					return;
				} catch (PersistenceDisabledException e) {
					SendPersistenceDisabledError(ctx);
					return;
				}
				WritePermanentRedirect(ctx, "Done", Path());
				return;
			} else if(request.IsPartSet("bulkDownloads")) {
				string bulkDownloadsAsString = request.GetPartAsStringFailsafe("bulkDownloads", 262144);
				string[] keys = bulkDownloadsAsString.JSplit("\n");
				if(bulkDownloadsAsString.JIsEmpty() || (keys.Length < 1)) {
					WritePermanentRedirect(ctx, "Done", Path());
					return;
				}
				JavaLinkedList<string> success = new JavaLinkedList<string>(), failure = new JavaLinkedList<string>();
				bool filterData = request.IsPartSet("filterData");
				string target = request.GetPartAsStringFailsafe("target", 128);
				if(target == null) target = "direct";
				string downloadPath;
				FileInfo downloadsDir = null;
				if (request.IsPartSet("path") && !FProxyToadlet.IsDownloadDisabledOrUnsafe(ctx, core)) {
					downloadPath = request.GetPartAsStringFailsafe("path", MAX_FILENAME_LENGTH);
					try {
						downloadsDir = GetDownloadsDir(downloadPath);
					} catch (NotAllowedException e) {
						DownloadDisallowedPage(e, downloadPath, ctx);
						return;
					}
				} else target = "direct";

				for(int i=0; i<keys.Length; i++) {
					string currentKey = keys[i];

					// trim leading/trailing space
					currentKey = currentKey.JTrim();
					if (currentKey.JIsEmpty())
						continue;

					try {
						FreenetURI fetchURI = new FreenetURI(currentKey);
						fcp.MakePersistentGlobalRequestBlocking(fetchURI, filterData, null,
							"forever", target, false, downloadsDir);
						success.JAdd(fetchURI.ToString(true, false));
					} catch (Exception e) {
						failure.JAdd(currentKey);
						Logger.Error(this,
							"An error occured while attempting to download key("+i+") : "+
							currentKey+ " : "+e.Message);
					}
				}

				bool displayFailureBox = !failure.JIsEmpty();
				bool displaySuccessBox = !success.JIsEmpty();

				PageNode page = ctx.GetPageMaker().GetPageNode(L10n("downloadFiles"), ctx);
				HTMLNode contentNode = page.GetContentNode();

				HTMLNode alertContent = ctx.GetPageMaker().GetInfobox(
					(displayFailureBox ? "infobox-warning" : "infobox-info"),
					L10n("downloadFiles"), contentNode, "grouped-downloads", true);
				if(displaySuccessBox) {
					HTMLNode successDiv = alertContent.AddChild("ul");
					successDiv.AddChild("#", L10n("enqueuedSuccessfully", "number",
						JavaString.ValueOf(success.Size())));
					foreach (string s in success) {
						HTMLNode line = successDiv.AddChild("li");
						line.AddChild("#", s);
					}
					successDiv.AddChild("br");
				}
				if(displayFailureBox) {
					HTMLNode failureDiv = alertContent.AddChild("ul");
					if(displayFailureBox) {
						failureDiv.AddChild("#", L10n("enqueuedFailure", "number",
							JavaString.ValueOf(failure.Size())));
						foreach (string f in failure) {
							HTMLNode line = failureDiv.AddChild("li");
							line.AddChild("#", f);
						}
					}
					failureDiv.AddChild("br");
				}
				alertContent.AddChild("a", "href", Path(),
					NodeL10n.GetBase().GetString("Toadlet.returnToQueuepage"));
				WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			} else if (request.IsPartSet("change_priority_top")) {
				HandleChangePriority(request, ctx, "_top");
				return;
			} else if (request.IsPartSet("change_priority_bottom")) {
				HandleChangePriority(request, ctx, "_bottom");
				return;
				// FIXME factor out the next 3 items, they are very messy!
			} else if (!request.GetPartAsStringFailsafe("insert", 128).JIsEmpty()) {
				FreenetURI insertURI;
				string keyType = request.GetPartAsStringFailsafe("keytype", 10);
				if ("CHK".JEquals(keyType)) {
					insertURI = new FreenetURI("CHK@");
					if(fiw != null)
						fiw.ReportCanonicalInsert();
				} else if("SSK".JEquals(keyType)) {
					insertURI = new FreenetURI("SSK@");
					if(fiw != null)
						fiw.ReportRandomInsert();
				} else if("specify".JEquals(keyType)) {
					try {
						string u = request.GetPartAsStringFailsafe("key", MAX_KEY_LENGTH);
						insertURI = new FreenetURI(u);
						if(logMINOR)
							Logger.Minor(this, "Inserting key: "+insertURI+" ("+u+")");
					} catch (MalformedURLException mue1) {
						WriteError(L10n("errorInvalidURI"), L10n("errorInvalidURIToU"), ctx, false, true);
						return;
					}
				} else {
					WriteError(L10n("errorMustSpecifyKeyTypeTitle"),
						   L10n("errorMustSpecifyKeyType"), ctx, false, true);
					return;
				}
				IHTTPUploadedFile file = request.GetUploadedFile("filename");
				if (file == null || file.GetFilename().JTrim().JIsEmpty()) {
					WriteError(L10n("errorNoFileSelected"), L10n("errorNoFileSelectedU"), ctx, false, true);
					return;
				}
				bool compress = !request.GetPartAsStringFailsafe("compress", 128).JIsEmpty();
				string identifier = file.GetFilename() + "-fred-" + Java.CurrentTimeMillis();
				string compatibilityMode = request.GetPartAsStringFailsafe("compatibilityMode", 100);
				CompatibilityMode cmode;
				if(compatibilityMode.JIsEmpty())
					cmode = CompatibilityMode.COMPAT_DEFAULT.Intern();
				else
					cmode = CompatibilityMode.ValueOf(compatibilityMode).Intern();
				string s = request.GetPartAsStringFailsafe("overrideSplitfileKey", 65);
				byte[] overrideSplitfileKey;
				if(s != null && !s.JIsEmpty())
					overrideSplitfileKey = HexUtil.HexToBytes(s);
				else
					overrideSplitfileKey = null;
				string fnam;
				if(insertURI.GetKeyType().JEquals("CHK") || keyType.JEquals("SSK"))
					fnam = file.GetFilename();
				else
					fnam = null;
				/* copy bucket data */
				IRandomAccessBucket copiedBucket = core.GetPersistentTempBucketFactory().MakeBucket(file.GetData().Size());
				BucketTools.Copy(file.GetData(), copiedBucket);
				CountDownLatch done = new CountDownLatch(1);
				try {
					core.GetClientLayerPersister().Queue(new PersistentJob_Anon1(this, cmode, compress, copiedBucket, ctx, done, file, fnam, identifier, insertURI, overrideSplitfileKey), NativeThread.HIGH_PRIORITY+1);
				} catch (PersistenceDisabledException e1) {
					SendPersistenceDisabledError(ctx);
					return;
				}
				while (done.GetCount() > 0) {
					try {
						done.Await();
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}
				return;
			} else if (request.IsPartSet(LocalFileBrowserToadlet.selectFile)) {
				string filename = request.GetPartAsStringFailsafe("filename", MAX_FILENAME_LENGTH);
				if(logMINOR) Logger.Minor(this, "Inserting local file: "+filename);
				FileInfo file = new FileInfo(filename);
				string identifier = file.GetName() + "-fred-" + Java.CurrentTimeMillis();
				string contentType = DefaultMIMETypes.GuessMIMEType(filename, false);
				FreenetURI furi;
				string key = request.GetPartAsStringFailsafe("key", MAX_KEY_LENGTH);
				bool compress = request.IsPartSet("compress");
				string compatibilityMode = request.GetPartAsStringFailsafe("compatibilityMode", 100);
				CompatibilityMode cmode;
				if(compatibilityMode.JIsEmpty())
					cmode = CompatibilityMode.COMPAT_DEFAULT;
				else
					cmode = CompatibilityMode.ValueOf(compatibilityMode);
				string s = request.GetPartAsStringFailsafe("overrideSplitfileKey", 65);
				byte[] overrideSplitfileKey;
				if(s != null && !s.JIsEmpty())
					overrideSplitfileKey = HexUtil.HexToBytes(s);
				else
					overrideSplitfileKey = null;
				if(key != null) {
					try {
						furi = new FreenetURI(key);
					} catch (MalformedURLException e) {
						WriteError(L10n("errorInvalidURI"), L10n("errorInvalidURIToU"), ctx);
						return;
					}
				} else {
					furi = new FreenetURI("CHK@");
				}
				string target;
				if(furi.GetDocName() != null)
					target = null;
				else
					target = file.GetName();
				CountDownLatch done = new CountDownLatch(1);
				try {
					core.GetClientLayerPersister().Queue(new PersistentJob_Anon2(this, cmode, compress, contentType, ctx, done, file, furi, identifier, overrideSplitfileKey, target), NativeThread.HIGH_PRIORITY+1);
				} catch (PersistenceDisabledException e1) {
					SendPersistenceDisabledError(ctx);
					return;
				}
				while (done.GetCount() > 0) {
					try {
						done.Await();
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}
				return;
			} else if (request.IsPartSet(LocalFileBrowserToadlet.selectDir)) {
				string filename = request.GetPartAsStringFailsafe("filename", MAX_FILENAME_LENGTH);
				if(logMINOR) Logger.Minor(this, "Inserting local directory: "+filename);
				FileInfo file = new FileInfo(filename);
				string identifier = file.GetName() + "-fred-" + Java.CurrentTimeMillis();
				FreenetURI furi;
				string key = request.GetPartAsStringFailsafe("key", MAX_KEY_LENGTH);
				bool compress = request.IsPartSet("compress");
				string s = request.GetPartAsStringFailsafe("overrideSplitfileKey", 65);
				byte[] overrideSplitfileKey;
				if(s != null && !s.JIsEmpty())
					overrideSplitfileKey = HexUtil.HexToBytes(s);
				else
					overrideSplitfileKey = null;
				if(key != null) {
					try {
						furi = new FreenetURI(key);
					} catch (MalformedURLException e) {
						WriteError(L10n("errorInvalidURI"), L10n("errorInvalidURIToU"), ctx);
						return;
					}
				} else {
					furi = new FreenetURI("CHK@");
				}
				CountDownLatch done = new CountDownLatch(1);
				try {
					core.GetClientLayerPersister().Queue(new PersistentJob_Anon3(this, compress, ctx, done, file, furi, identifier, overrideSplitfileKey), NativeThread.HIGH_PRIORITY+1);
				} catch (PersistenceDisabledException e1) {
					SendPersistenceDisabledError(ctx);
					return;
				}
				while (done.GetCount() > 0) {
					try {
						done.Await();
					} catch (ThreadInterruptedException e) {
						// Ignore
					}
				}
				return;
			} else if (request.IsPartSet("recommend_request")) {
				PageNode page = ctx.GetPageMaker().GetPageNode(L10n("recommendAFileToFriends"), ctx);
				HTMLNode contentNode = page.GetContentNode();
				HTMLNode infoboxContent = ctx.GetPageMaker().GetInfobox("#", L10n("recommendAFileToFriends"), contentNode, "recommend-file", true);
				HTMLNode form = ctx.AddFormChild(infoboxContent, Path(), "recommendForm2");
				
				int x = 0;
				foreach (string part in request.GetParts()) {
					if(!part.JStartsWith("identifier-")) continue;
					string key = request.GetPartAsStringFailsafe("key-"+part.JSubstring("identifier-".Length), MAX_KEY_LENGTH);
					if(key == null || key.JIsEmpty()) {
						continue;
					}
					form.AddChild("#", L10n("key") + ":");
					form.AddChild("br");
					form.AddChild("#", key);
					form.AddChild("br");
					form.AddChild("input", new string[] { "type", "name", "value" },
							new string[] { "hidden", "key-"+x, key });
					x += 1;
				}
				form.AddChild("label", "for", "descB", (L10n("recommendDescription") + ' '));
				form.AddChild("br");
				form.AddChild("textarea",
					new string[]{"id", "name", "row", "cols"},
					new string[]{"descB", "description", "3", "70"});
				form.AddChild("br");
				if (core.GetNode().IsFProxyJavascriptEnabled()) {
					form.AddChild("script", new string[] {"type", "src"}, new string[] {"text/javascript", "/static/js/checkall.js"});
				}
				HTMLNode peerTable = form.AddChild("table", "class", "darknet_connections");
				if (core.GetNode().IsFProxyJavascriptEnabled()) {
					HTMLNode headerRow = peerTable.AddChild("tr");
					headerRow.AddChild("th").AddChild("input", new string[] { "type", "onclick" }, new string[] { "checkbox", "checkAll(this, 'darknet_connections')" });
					headerRow.AddChild("th", L10n("recommendToFriends"));
				} else {
					peerTable.AddChild("tr").AddChild("th", "colspan", "2", L10n("recommendToFriends"));
				}
				foreach (DarknetPeerNode peer in core.GetNode().GetDarknetConnections()) {
					HTMLNode peerRow = peerTable.AddChild("tr", "class", "darknet_connections_normal");
					peerRow.AddChild("td", "class", "peer-marker").AddChild("input",
						new string[] { "type", "name" }, 
						new string[] { "checkbox", "node_" + peer.GetHashCode() });
					peerRow.AddChild("td", "class", "peer-name").AddChild("#", peer.GetName());
				}

				form.AddChild("input",
					new string[]{"type", "name", "value"},
					new string[]{"submit", "recommend_uri", L10n("recommend")});

				this.WriteHTMLReply(ctx, 200, "OK", page.Generate());
				return;
			} else if(request.IsPartSet("recommend_uri")) {
				string description = request.GetPartAsStringFailsafe("description", 32768);
				List<FreenetURI> uris = new List<FreenetURI>();
				foreach (string part in request.GetParts()) {
					if(!part.JStartsWith("key-")) continue;
					string key = request.GetPartAsStringFailsafe(part, MAX_KEY_LENGTH);
					try {
						FreenetURI furi = new FreenetURI(key);
						uris.JAdd(furi);
					} catch (MalformedURLException e) {
						WriteError(L10n("errorInvalidURI"), L10n("errorInvalidURIToU"), ctx);
						return;
					}
				}
				
				foreach (DarknetPeerNode peer in core.GetNode().GetDarknetConnections()) {
					if(request.IsPartSet("node_" + peer.GetHashCode())) {
						foreach (FreenetURI furi in uris)
							peer.SendDownloadFeed(furi, description);
					}
				}
				WritePermanentRedirect(ctx, "Done", Path());
				return;
			}
		} finally {
			request.FreeParts();
		}
		this.HandleMethodGET(uri, new HTTPRequestImpl(uri, "GET"), ctx);
	}

	private void HandleChangePriority(IHTTPRequest request, IToadletContext ctx, string suffix) {
		short newPriority = Java.ParseShort(request.GetPartAsStringFailsafe("priority"+suffix, 32));
		string identifier = "";
		foreach (string part in request.GetParts()) {
			if(!part.JStartsWith("identifier-")) continue;
			identifier = part.JSubstring("identifier-".Length);
			if(identifier.Length > 50) continue;
			identifier = request.GetPartAsStringFailsafe(part, MAX_IDENTIFIER_LENGTH);
			try {
				fcp.ModifyGlobalRequestBlocking(identifier, null, newPriority);
			} catch (PersistenceDisabledException e) {
				SendPersistenceDisabledError(ctx);
				return;
			}
		}
		WritePermanentRedirect(ctx, "Done", Path());
	}

	private void DownloadDisallowedPage (NotAllowedException e, string downloadPath, IToadletContext ctx)
		{
		PageNode page = ctx.GetPageMaker().GetPageNode(L10n("downloadFiles"), ctx);
		HTMLNode contentNode = page.GetContentNode();
		Logger.Warning(this, e.ToString());
		HTMLNode alert = ctx.GetPageMaker().GetInfobox("infobox-alert",
			L10n("downloadFiles"), contentNode, "grouped-downloads", true);
		alert.AddChild("ul", L10n("downloadDisallowed", "directory", downloadPath));
		alert.AddChild("a", "href", Path(),
			NodeL10n.GetBase().GetString("Toadlet.returnToQueuepage"));
		WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private FileInfo GetDownloadsDir (string downloadPath) {
		FileInfo downloadsDir = new FileInfo(downloadPath);
		//Invalid if it's disallowed, doesn't exist, isn't a directory, or can't be created.
		if(!core.AllowDownloadTo(downloadsDir) || !((downloadsDir.JExists() && 
				downloadsDir.IsDirectory()) || !downloadsDir.Mkdirs())) {
			throw new NotAllowedException();
		}
		return downloadsDir;
	}

	private void SendPanicingPage(IToadletContext ctx) {
		WriteHTMLReply(ctx, 200, "OK", WelcomeToadlet.SendRestartingPageInner(ctx).Generate());
	}

	private void SendConfirmPanicPage(IToadletContext ctx) {
		PageNode page = ctx.GetPageMaker().GetPageNode(L10n("confirmPanicButtonPageTitle"), ctx);
		HTMLNode contentNode = page.GetContentNode();

		HTMLNode content = ctx.GetPageMaker().GetInfobox("infobox-error",
			L10n("confirmPanicButtonPageTitle"), contentNode, "confirm-panic", true).
			AddChild("div", "class", "infobox-content");

		content.AddChild("p", L10n("confirmPanicButton"));

		HTMLNode form = ctx.AddFormChild(content, Path(), "confirmPanicButton");
		form.AddChild("p").AddChild("input",
			new string[] { "type", "name", "value" },
			new string[] { "submit", "confirmpanic", L10n("confirmPanicButtonYes") });
		form.AddChild("p").AddChild("input",
			new string[] { "type", "name", "value" },
			new string[] { "submit", "noconfirmpanic", L10n("confirmPanicButtonNo") });

		if(uploads)
			content.AddChild("p").AddChild("a", "href", Path(), L10n("backToUploadsPage"));
		else
			content.AddChild("p").AddChild("a", "href", Path(), L10n("backToDownloadsPage"));

		WriteHTMLReply(ctx, 200, "OK", page.Generate());
	}

	private void SendPersistenceDisabledError(IToadletContext ctx) {
		string title = L10n("awaitingPasswordTitle"+(uploads ? "Uploads" : "Downloads"));
		if(core.GetNode().AwaitingPassword()) {
			PageNode page = ctx.GetPageMaker().GetPageNode(title, ctx);
			HTMLNode contentNode = page.GetContentNode();

			HTMLNode infoboxContent = ctx.GetPageMaker().GetInfobox("infobox-error", title, contentNode, null, true);

			SecurityLevelsToadlet.GeneratePasswordFormPage(false, container, infoboxContent, false, false, false, null, Path());

			AddHomepageLink(infoboxContent);

			WriteHTMLReply(ctx, 500, "Internal Server Error", page.Generate());
			return;

		}
		if(core.GetNode().IsStopping())
			SendErrorPage(ctx, 200,
					L10n("shuttingDownTitle"),
					L10n("shuttingDown"));
		else
			SendErrorPage(ctx, 200,
					L10n("persistenceBrokenTitle"),
					L10n("persistenceBroken",
							new string[]{ "TEMPDIR", "DBFILE" },
							new string[]{ FileUtil.GetCanonicalFile(core.GetPersistentTempDir()).ToString()+JavaFile.separator, core.GetNode().GetDatabasePath() }
					));
	}

	private void WriteError(string header, string message, IToadletContext context) {
		WriteError(header, message, context, true, false);
	}

	private void WriteError(string header, string message, IToadletContext context, bool returnToQueuePage, bool returnToInsertPage) {
		PageMaker pageMaker = context.GetPageMaker();
		PageNode page = pageMaker.GetPageNode(header, context);
		HTMLNode contentNode = page.GetContentNode();
		if(context.IsAllowedFullAccess())
			contentNode.AddChild(context.GetAlertManager().CreateSummary());
		HTMLNode infoboxContent = pageMaker.GetInfobox("infobox-error", header, contentNode, "queue-error", false);
		infoboxContent.AddChild("#", message);
		if(returnToQueuePage)
			NodeL10n.GetBase().AddL10nSubstitution(infoboxContent.AddChild("div"), "QueueToadlet.returnToQueuePage", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link(Path()) });
		else if(returnToInsertPage)
			NodeL10n.GetBase().AddL10nSubstitution(infoboxContent.AddChild("div"), "QueueToadlet.tryAgainUploadFilePage", new string[] { "link" }, new HTMLNode[] { HTMLNode.Link(FileInsertWizardToadlet.PATH) });
		WriteHTMLReply(context, 400, "Bad request", page.Generate());
	}

	public override void HandleMethodGET(JavaURI uri, IHTTPRequest request, IToadletContext ctx)
	{

		// We ensure that we have a FCP server running
		if(!fcp.IsEnabled()){
			WriteError(L10n("fcpIsMissing"), L10n("pleaseEnableFCP"), ctx, false, false);
			return;
		}

		if(container.PublicGatewayMode() && !ctx.IsAllowedFullAccess()) {
		    SendUnauthorizedPage(ctx);
			return;
		}

		string requestPath = request.GetPath().JSubstring(Path().Length);

		bool countRequests = false;
		bool listKeys = false;

		if (!requestPath.JIsEmpty()) {
			if(requestPath.JEquals("countRequests.html") || requestPath.JEquals("/countRequests.html")) {
				countRequests = true;
			} else if(requestPath.JEquals(KEY_LIST_LOCATION)) {
				listKeys = true;
			}
		}

		

		OutputWrapper ow = new OutputWrapper(this);

		PageMaker pageMaker = ctx.GetPageMaker();

		bool count = countRequests;
		bool keys = listKeys;
		
		if(!(count || keys)) {
			try {
				RequestStatus[] reqs = fcp.GetGlobalRequests();
				HTMLNode pageNode = HandleGetInner(pageMaker, reqs, core.clientContext, request, ctx);
				WriteHTMLReply(ctx, 200, "OK", new MultiValueTable<string, string>(), pageNode.Generate());
				return;
			} catch (PersistenceDisabledException e) {
				SendPersistenceDisabledError(ctx);
				return;
			}
		}

		try {
			core.GetClientContext().jobRunner.Queue(new PersistentJob_Anon4(this, count, ctx, ow, pageMaker), NativeThread.HIGH_PRIORITY);
		} catch (PersistenceDisabledException e1) {
			SendPersistenceDisabledError(ctx);
			return;
		}

		HTMLNode pageNode_1;
		string plainText;
		lock (ow) {
			while(true) {
				if(ow.done) {
					pageNode_1 = ow.pageNode;
					plainText = ow.plainText;
					break;
				}
				try {
					Monitor.Wait(ow);
				} catch (ThreadInterruptedException e) {
					// Ignore
				}
			}
		}

		if (pageNode_1 != null) {
			WriteHTMLReply(ctx, 200, "OK", new MultiValueTable<string, string>(), pageNode_1.Generate());
		} else if (plainText != null) {
			this.WriteReply(ctx, 200, "text/plain", "OK", plainText);
		} else {
			if (core.KilledDatabase()) {
				SendPersistenceDisabledError(ctx);
			} else {
				this.WriteError("Internal error", "Internal error", ctx);
			}
		}
	}

	protected internal virtual string MakeKeysList(ClientContext context, bool inserts) {
		RequestStatus[] reqs = fcp.GetGlobalRequests();

		StringBuilder sb = new StringBuilder();

		foreach (RequestStatus req in reqs) {
			if(!inserts && req is DownloadRequestStatus) {
				DownloadRequestStatus get = (DownloadRequestStatus)req;
				FreenetURI uri = get.GetURI();
				sb.Append(uri.ToString());
				sb.Append("\n");
			} else if (inserts && req is UploadRequestStatus) {
		UploadRequestStatus put = (UploadRequestStatus)req;
				FreenetURI uri = put.GetURI();
		if (uri != null) {
		    sb.Append(uri.ToString());
		    sb.Append("\n");
		}
	    }
		}
		return sb.ToString();
	}

	private HTMLNode HandleGetInner(PageMaker pageMaker, RequestStatus[] reqs, ClientContext context, IHTTPRequest request, IToadletContext ctx) {

		// First, get the queued requests, and separate them into different types.
		JavaLinkedList<DownloadRequestStatus> completedDownloadToDisk = new JavaLinkedList<DownloadRequestStatus>();
		JavaLinkedList<DownloadRequestStatus> completedDownloadToTemp = new JavaLinkedList<DownloadRequestStatus>();
		JavaLinkedList<UploadFileRequestStatus> completedUpload = new JavaLinkedList<UploadFileRequestStatus>();
		JavaLinkedList<UploadDirRequestStatus> completedDirUpload = new JavaLinkedList<UploadDirRequestStatus>();

		JavaLinkedList<DownloadRequestStatus> failedDownload = new JavaLinkedList<DownloadRequestStatus>();
		JavaLinkedList<UploadFileRequestStatus> failedUpload = new JavaLinkedList<UploadFileRequestStatus>();
		JavaLinkedList<UploadDirRequestStatus> failedDirUpload = new JavaLinkedList<UploadDirRequestStatus>();

		JavaLinkedList<DownloadRequestStatus> uncompletedDownload = new JavaLinkedList<DownloadRequestStatus>();
		JavaLinkedList<UploadFileRequestStatus> uncompletedUpload = new JavaLinkedList<UploadFileRequestStatus>();
		JavaLinkedList<UploadDirRequestStatus> uncompletedDirUpload = new JavaLinkedList<UploadDirRequestStatus>();

		IDictionary<string, JavaLinkedList<DownloadRequestStatus>> failedUnknownMIMEType = new JavaHashMap<string, JavaLinkedList<DownloadRequestStatus>>();
		IDictionary<string, JavaLinkedList<DownloadRequestStatus>> failedBadMIMEType = new JavaHashMap<string, JavaLinkedList<DownloadRequestStatus>>();

		if(logMINOR)
			Logger.Minor(this, "Request count: "+reqs.Length);

		if(reqs.Length < 1){
		    return SendEmptyQueuePage(ctx, pageMaker);
		}

		short lowestQueuedPrio = RequestStarter.PAUSED_PRIORITY_CLASS;

		long totalQueuedDownloadSize = 0;
		long totalQueuedUploadSize = 0;

		bool added = false;
		foreach (RequestStatus req in reqs) {
			if(req is DownloadRequestStatus && !uploads) {
				DownloadRequestStatus download = (DownloadRequestStatus)req;
				if(download.HasSucceeded()) {
					if(download.ToTempSpace())
						completedDownloadToTemp.JAdd(download);
					else // to disk
						completedDownloadToDisk.JAdd(download);
				} else if(download.HasFinished()) {
				    FetchExceptionMode failureCode = download.GetFailureCode();
					string mimeType = download.GetMIMEType();
					if(mimeType == null && (failureCode == FetchExceptionMode.CONTENT_VALIDATION_UNKNOWN_MIME || failureCode == FetchExceptionMode.CONTENT_VALIDATION_BAD_MIME)) {
						Logger.Error(this, "MIME type is null but failure code is "+FetchException.GetMessage(failureCode)+" for "+download.GetIdentifier()+" : "+download.GetURI());
						mimeType = DefaultMIMETypes.DEFAULT_MIME_TYPE;
					}
					if(failureCode == FetchExceptionMode.CONTENT_VALIDATION_UNKNOWN_MIME) {
						mimeType = ContentFilter.StripMIMEType(mimeType);
						JavaLinkedList<DownloadRequestStatus> list = failedUnknownMIMEType.JGet(mimeType);
						if(list == null) {
							list = new JavaLinkedList<DownloadRequestStatus>();
							failedUnknownMIMEType.JPut(mimeType, list);
						}
						list.JAdd(download);
					} else if(failureCode == FetchExceptionMode.CONTENT_VALIDATION_BAD_MIME) {
						mimeType = ContentFilter.StripMIMEType(mimeType);
						FilterMIMEType type = ContentFilter.GetMIMEType(mimeType);
						JavaLinkedList<DownloadRequestStatus> list;
						if(type == null) {
							Logger.Error(this, "Bad MIME failure code yet MIME is "+mimeType+" which does not have a handler!");
							list = failedUnknownMIMEType.JGet(mimeType);
							if(list == null) {
								list = new JavaLinkedList<DownloadRequestStatus>();
								failedUnknownMIMEType.JPut(mimeType, list);
							}
						} else {
							list = failedBadMIMEType.JGet(mimeType);
							if(list == null) {
								list = new JavaLinkedList<DownloadRequestStatus>();
								failedBadMIMEType.JPut(mimeType, list);
							}
						}
						list.JAdd(download);
					} else {
						failedDownload.JAdd(download);
					}
				} else {
					short prio = download.GetPriority();
					if(prio < lowestQueuedPrio)
						lowestQueuedPrio = prio;
					uncompletedDownload.JAdd(download);
					long size = download.GetDataSize();
					if(size > 0)
						totalQueuedDownloadSize += size;
				}
				added = true;
			} else if(req is UploadFileRequestStatus && uploads) {
				UploadFileRequestStatus upload = (UploadFileRequestStatus)req;
				if(upload.HasSucceeded()) {
					completedUpload.JAdd(upload);
				} else if(upload.HasFinished()) {
					failedUpload.JAdd(upload);
				} else {
					short prio = upload.GetPriority();
					if(prio < lowestQueuedPrio)
						lowestQueuedPrio = prio;
					uncompletedUpload.JAdd(upload);
				}
				long size = upload.GetDataSize();
				if(size > 0)
					totalQueuedUploadSize += size;
				added = true;
			} else if(req is UploadDirRequestStatus && uploads) {
				UploadDirRequestStatus upload = (UploadDirRequestStatus)req;
				if(upload.HasSucceeded()) {
					completedDirUpload.JAdd(upload);
				} else if(upload.HasFinished()) {
					failedDirUpload.JAdd(upload);
				} else {
					short prio = upload.GetPriority();
					if(prio < lowestQueuedPrio)
						lowestQueuedPrio = prio;
					uncompletedDirUpload.JAdd(upload);
				}
				long size = upload.GetTotalDataSize();
				if(size > 0)
					totalQueuedUploadSize += size;
		added = true;
			}
		}
		if(!added) {
		    return SendEmptyQueuePage(ctx, pageMaker);
		}
		Logger.Minor(this, "Total queued downloads: "+SizeUtil.FormatSize(totalQueuedDownloadSize));
		Logger.Minor(this, "Total queued uploads: "+SizeUtil.FormatSize(totalQueuedUploadSize));

		IComparer<RequestStatus> jobComparator = new Comparator_Anon1(this, request);

		JavaArrays.SortList(completedDownloadToDisk, jobComparator);
		JavaArrays.SortList(completedDownloadToTemp, jobComparator);
		JavaArrays.SortList(completedUpload, jobComparator);
		JavaArrays.SortList(completedDirUpload, jobComparator);
		JavaArrays.SortList(failedDownload, jobComparator);
		JavaArrays.SortList(failedUpload, jobComparator);
		JavaArrays.SortList(failedDirUpload, jobComparator);
		JavaArrays.SortList(uncompletedDownload, jobComparator);
		JavaArrays.SortList(uncompletedUpload, jobComparator);
		JavaArrays.SortList(uncompletedDirUpload, jobComparator);

		string pageName;
		if(uploads)
			pageName =
				"(" + (uncompletedDirUpload.Size() + uncompletedUpload.Size()) +
				'/' + (failedDirUpload.Size() + failedUpload.Size()) +
				'/' + (completedDirUpload.Size() + completedUpload.Size()) +
				") "+L10n("titleUploads");
		else
			pageName =
				"(" + uncompletedDownload.Size() +
				'/' + failedDownload.Size() +
				'/' + (completedDownloadToDisk.Size() + completedDownloadToTemp.Size()) +
				") "+L10n("titleDownloads");

		PageNode page = pageMaker.GetPageNode(pageName, ctx);
		HTMLNode pageNode = page.GetOuterNode();
		HTMLNode contentNode = page.GetContentNode();

		/* add alert summary box */
		if(ctx.IsAllowedFullAccess())
			contentNode.AddChild(ctx.GetAlertManager().CreateSummary());

		/* navigation bar */
		InfoboxNode infobox = pageMaker.GetInfobox("navbar", L10n("requestNavigation"), null, false);
		HTMLNode navigationBar = infobox.GetOuterNode();
		HTMLNode navigationContent = infobox.GetContentNode().AddChild("ul");
		bool includeNavigationBar = false;
		if (!completedDownloadToTemp.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#completedDownloadToTemp", L10n("completedDtoTemp", new string[]{ "size" }, new string[]{ JavaString.ValueOf(completedDownloadToTemp.Size()) }));
			includeNavigationBar = true;
		}
		if (!completedDownloadToDisk.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#completedDownloadToDisk", L10n("completedDtoDisk", new string[]{ "size" }, new string[]{ JavaString.ValueOf(completedDownloadToDisk.Size()) }));
			includeNavigationBar = true;
		}
		if (!completedUpload.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#completedUpload", L10n("completedU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(completedUpload.Size()) }));
			includeNavigationBar = true;
		}
		if (!completedDirUpload.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#completedDirUpload", L10n("completedDU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(completedDirUpload.Size()) }));
			includeNavigationBar = true;
		}
		if (!failedDownload.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#failedDownload", L10n("failedD", new string[]{ "size" }, new string[]{ JavaString.ValueOf(failedDownload.Size()) }));
			includeNavigationBar = true;
		}
		if (!failedUpload.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#failedUpload", L10n("failedU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(failedUpload.Size()) }));
			includeNavigationBar = true;
		}
		if (!failedDirUpload.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#failedDirUpload", L10n("failedDU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(failedDirUpload.Size()) }));
			includeNavigationBar = true;
		}
		if (!failedUnknownMIMEType.JIsEmpty()) {
			string[] types = failedUnknownMIMEType.Keys.JToArray<string>();
			JavaArrays.Sort(types);
			foreach (string type in types) {
				string atype = type.JReplace("-", "--").JReplace('/', '-');
				navigationContent.AddChild("li").AddChild("a", "href", "#failedDownload-unknowntype-"+atype, L10n("failedDUnknownMIME", new string[]{ "size", "type" }, new string[]{ JavaString.ValueOf(failedUnknownMIMEType.JGet(type).Size()), type }));
			}
		}
		if (!failedBadMIMEType.JIsEmpty()) {
			string[] types = failedBadMIMEType.Keys.JToArray<string>();
			JavaArrays.Sort(types);
			foreach (string type in types) {
				string atype = type.JReplace("-", "--").JReplace('/', '-');
				navigationContent.AddChild("li").AddChild("a", "href", "#failedDownload-badtype-"+atype, L10n("failedDBadMIME", new string[]{ "size", "type" }, new string[]{ JavaString.ValueOf(failedBadMIMEType.JGet(type).Size()), type }));
			}
		}
		if (!uncompletedDownload.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#uncompletedDownload", L10n("DinProgress", new string[]{ "size" }, new string[]{ JavaString.ValueOf(uncompletedDownload.Size()) }));
			includeNavigationBar = true;
		}
		if (!uncompletedUpload.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#uncompletedUpload", L10n("UinProgress", new string[]{ "size" }, new string[]{ JavaString.ValueOf(uncompletedUpload.Size()) }));
			includeNavigationBar = true;
		}
		if (!uncompletedDirUpload.JIsEmpty()) {
			navigationContent.AddChild("li").AddChild("a", "href", "#uncompletedDirUpload", L10n("DUinProgress", new string[]{ "size" }, new string[]{ JavaString.ValueOf(uncompletedDirUpload.Size()) }));
			includeNavigationBar = true;
		}
		if (totalQueuedDownloadSize > 0) {
			navigationContent.AddChild("li", L10n("totalQueuedDownloads", "size", SizeUtil.FormatSize(totalQueuedDownloadSize)));
			includeNavigationBar = true;
		}
		if (totalQueuedUploadSize > 0) {
			navigationContent.AddChild("li", L10n("totalQueuedUploads", "size", SizeUtil.FormatSize(totalQueuedUploadSize)));
			includeNavigationBar = true;
		}

	navigationContent.AddChild("li").AddChild("a", "href", KEY_LIST_LOCATION,
						  L10n("openKeyList"));

		if (includeNavigationBar) {
			contentNode.AddChild(navigationBar);
		}

		string[] priorityClasses = new string[] {
				L10n("priority0"),
				L10n("priority1"),
				L10n("priority2"),
				L10n("priority3"),
				L10n("priority4"),
				L10n("priority5"),
				L10n("priority6")
		};

		bool advancedModeEnabled = pageMaker.AdvancedMode(request, this.container);

		HTMLNode legendContent = pageMaker.GetInfobox("legend", L10n("legend"), contentNode, "queue-legend", true);
		HTMLNode legendTable = legendContent.AddChild("table", "class", "queue");
		HTMLNode legendRow = legendTable.AddChild("tr");
		for(int i=0; i<7; i++){
		    if(i > RequestStarter.INTERACTIVE_PRIORITY_CLASS || advancedModeEnabled || i <= lowestQueuedPrio)
			legendRow.AddChild("td", "class", "priority" + i, priorityClasses[i]);
		}

		if (SimpleToadletServer.isPanicButtonToBeShown) {
		    // There may be persistent downloads etc under other PersistentRequestClient's, so still show it.
			contentNode.AddChild(CreatePanicBox(pageMaker, ctx));
		}

		QueueColumn[] advancedModeFailure = new QueueColumn[] {
			QueueColumn.IDENTIFIER,
			QueueColumn.FILENAME,
			QueueColumn.SIZE,
			QueueColumn.MIME_TYPE,
			QueueColumn.PROGRESS,
			QueueColumn.REASON,
			QueueColumn.PERSISTENCE,
			QueueColumn.KEY };
		
		QueueColumn[] simpleModeFailure = new QueueColumn[] {
			QueueColumn.FILENAME,
			QueueColumn.SIZE,
			QueueColumn.PROGRESS,
			QueueColumn.REASON,
			QueueColumn.KEY };

		if (!completedDownloadToTemp.JIsEmpty()) {
			contentNode.AddChild("a", "id", "completedDownloadToTemp");
			HTMLNode completedDownloadsToTempContent = pageMaker.GetInfobox("completed_requests", L10n("completedDinTempDirectory", new string[]{ "size" }, new string[]{ JavaString.ValueOf(completedDownloadToTemp.Size()) }), contentNode, "request-completed", false);
			if (advancedModeEnabled) {
				completedDownloadsToTempContent.AddChild(CreateRequestTable(pageMaker, ctx, completedDownloadToTemp, new QueueColumn[] { QueueColumn.IDENTIFIER, QueueColumn.SIZE, QueueColumn.MIME_TYPE, QueueColumn.PERSISTENCE, QueueColumn.KEY, QueueColumn.COMPAT_MODE }, priorityClasses, advancedModeEnabled, "completed-temp", QueueType.CompletedDownloadToTemp));
			} else {
				completedDownloadsToTempContent.AddChild(CreateRequestTable(pageMaker, ctx, completedDownloadToTemp, new QueueColumn[] { QueueColumn.SIZE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "completed-temp", QueueType.CompletedDownloadToTemp));
			}
		}

		if (!completedDownloadToDisk.JIsEmpty()) {
			contentNode.AddChild("a", "id", "completedDownloadToDisk");
			HTMLNode completedToDiskInfoboxContent = pageMaker.GetInfobox("completed_requests", L10n("completedDinDownloadDirectory", new string[]{ "size" }, new string[]{ JavaString.ValueOf(completedDownloadToDisk.Size()) }), contentNode, "request-completed", false);
			if (advancedModeEnabled) {
				completedToDiskInfoboxContent.AddChild(CreateRequestTable(pageMaker, ctx, completedDownloadToDisk, new QueueColumn[] { QueueColumn.IDENTIFIER, QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.MIME_TYPE, QueueColumn.PERSISTENCE, QueueColumn.KEY, QueueColumn.COMPAT_MODE }, priorityClasses, advancedModeEnabled, "completed-disk", QueueType.CompletedDownloadToDisk));
			} else {
				completedToDiskInfoboxContent.AddChild(CreateRequestTable(pageMaker, ctx, completedDownloadToDisk, new QueueColumn[] { QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "completed-disk", QueueType.CompletedDownloadToDisk));
			}
		}

		if (!completedUpload.JIsEmpty()) {
			contentNode.AddChild("a", "id", "completedUpload");
			HTMLNode completedUploadInfoboxContent = pageMaker.GetInfobox("completed_requests", L10n("completedU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(completedUpload.Size()) }), contentNode, "download-completed", false);
			if (advancedModeEnabled) {
				completedUploadInfoboxContent.AddChild(CreateRequestTable(pageMaker, ctx, completedUpload, new QueueColumn[] { QueueColumn.IDENTIFIER, QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.MIME_TYPE, QueueColumn.PERSISTENCE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "completed-upload-file", QueueType.CompletedUpload));
			} else {
				completedUploadInfoboxContent.AddChild(CreateRequestTable(pageMaker, ctx, completedUpload, new QueueColumn[] { QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "completed-upload-file", QueueType.CompletedUpload));
			}
		}

		if (!completedDirUpload.JIsEmpty()) {
			contentNode.AddChild("a", "id", "completedDirUpload");
			HTMLNode completedUploadDirContent = pageMaker.GetInfobox("completed_requests", L10n("completedUDirectory", new string[]{ "size" }, new string[]{ JavaString.ValueOf(completedDirUpload.Size()) }), contentNode, "download-completed", false);
			if (advancedModeEnabled) {
				completedUploadDirContent.AddChild(CreateRequestTable(pageMaker, ctx, completedDirUpload, new QueueColumn[] { QueueColumn.IDENTIFIER, QueueColumn.FILES, QueueColumn.TOTAL_SIZE, QueueColumn.PERSISTENCE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "completed-upload-dir", QueueType.CompletedDirUpload));
			} else {
				completedUploadDirContent.AddChild(CreateRequestTable(pageMaker, ctx, completedDirUpload, new QueueColumn[] { QueueColumn.FILES, QueueColumn.TOTAL_SIZE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "completed-upload-dir", QueueType.CompletedDirUpload));
			}
		}

		if (!failedDownload.JIsEmpty()) {
			contentNode.AddChild("a", "id", "failedDownload");
			HTMLNode failedContent = pageMaker.GetInfobox("failed_requests", L10n("failedD", new string[]{ "size" }, new string[]{ JavaString.ValueOf(failedDownload.Size()) }), contentNode, "download-failed", false);
			if (advancedModeEnabled) {
				failedContent.AddChild(CreateRequestTable(pageMaker, ctx, failedDownload, advancedModeFailure, priorityClasses, advancedModeEnabled, "failed-download", QueueType.FailedDownload));
			} else {
				failedContent.AddChild(CreateRequestTable(pageMaker, ctx, failedDownload, simpleModeFailure, priorityClasses, advancedModeEnabled, "failed-download", QueueType.FailedDownload));
			}
		}

		if (!failedUpload.JIsEmpty()) {
			contentNode.AddChild("a", "id", "failedUpload");
			HTMLNode failedContent = pageMaker.GetInfobox("failed_requests", L10n("failedU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(failedUpload.Size()) }), contentNode, "upload-failed", false);
			if (advancedModeEnabled) {
				failedContent.AddChild(CreateRequestTable(pageMaker, ctx, failedUpload, advancedModeFailure, priorityClasses, advancedModeEnabled, "failed-upload-file", QueueType.FailedUpload));
			} else {
				failedContent.AddChild(CreateRequestTable(pageMaker, ctx, failedUpload, simpleModeFailure, priorityClasses, advancedModeEnabled, "failed-upload-file", QueueType.FailedUpload));
			}
		}

		if (!failedDirUpload.JIsEmpty()) {
			contentNode.AddChild("a", "id", "failedDirUpload");
			HTMLNode failedContent = pageMaker.GetInfobox("failed_requests", L10n("failedU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(failedDirUpload.Size()) }), contentNode, "upload-failed", false);
			if (advancedModeEnabled) {
				failedContent.AddChild(CreateRequestTable(pageMaker, ctx, failedDirUpload, new QueueColumn[] { QueueColumn.IDENTIFIER, QueueColumn.FILES, QueueColumn.TOTAL_SIZE, QueueColumn.PROGRESS, QueueColumn.REASON, QueueColumn.PERSISTENCE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "failed-upload-dir", QueueType.FailedDirUpload));
			} else {
				failedContent.AddChild(CreateRequestTable(pageMaker, ctx, failedDirUpload, new QueueColumn[] { QueueColumn.FILES, QueueColumn.TOTAL_SIZE, QueueColumn.PROGRESS, QueueColumn.REASON, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "failed-upload-dir", QueueType.FailedDirUpload));
			}
		}

		if(!failedBadMIMEType.JIsEmpty()) {
			string[] types = failedBadMIMEType.Keys.JToArray<string>();
			JavaArrays.Sort(types);
			foreach (string type in types) {
				JavaLinkedList<DownloadRequestStatus> getters = failedBadMIMEType.JGet(type);
				string atype = type.JReplace("-", "--").JReplace('/', '-');
				contentNode.AddChild("a", "id", "failedDownload-badtype-"+atype);
				FilterMIMEType typeHandler = ContentFilter.GetMIMEType(type);
				HTMLNode failedContent = pageMaker.GetInfobox("failed_requests", L10n("failedDBadMIME", new string[]{ "size", "type" }, new string[]{ JavaString.ValueOf(getters.Size()), type }), contentNode, "download-failed-"+atype, false);
				// FIXME add a class for easier styling.
				KnownUnsafeContentTypeException e = new KnownUnsafeContentTypeException(typeHandler);
				failedContent.AddChild("p", L10n("badMIMETypeIntro", "type", type));
				IList<string> detail = e.Details();
				if(detail != null && !detail.JIsEmpty()) {
					HTMLNode list = failedContent.AddChild("ul");
					foreach (string s in detail)
						list.AddChild("li", s);
				}
				failedContent.AddChild("p", L10n("mimeProblemFetchAnyway"));
				JavaArrays.SortList(getters, jobComparator);
				if (advancedModeEnabled) {
					failedContent.AddChild(CreateRequestTable(pageMaker, ctx, getters, new QueueColumn[] { QueueColumn.IDENTIFIER, QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.PERSISTENCE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "failed-download-file-badmime", type, QueueType.FailedBadMIMEType));
				} else {
					failedContent.AddChild(CreateRequestTable(pageMaker, ctx, getters, new QueueColumn[] { QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "failed-download-file-badmime", type, QueueType.FailedBadMIMEType));
				}
			}
		}

		if(!failedUnknownMIMEType.JIsEmpty()) {
			string[] types = failedUnknownMIMEType.Keys.JToArray<string>();
			JavaArrays.Sort(types);
			foreach (string type in types) {
				JavaLinkedList<DownloadRequestStatus> getters = failedUnknownMIMEType.JGet(type);
				string atype = type.JReplace("-", "--").JReplace('/', '-');
				contentNode.AddChild("a", "id", "failedDownload-unknowntype-"+atype);
				HTMLNode failedContent = pageMaker.GetInfobox("failed_requests", L10n("failedDUnknownMIME", new string[]{ "size", "type" }, new string[]{ JavaString.ValueOf(getters.Size()), type }), contentNode, "download-failed-"+atype, false);
				// FIXME add a class for easier styling.
				failedContent.AddChild("p", NodeL10n.GetBase().GetString("UnknownContentTypeException.explanation", "type", type));
				failedContent.AddChild("p", L10n("mimeProblemFetchAnyway"));
				JavaArrays.SortList(getters, jobComparator);
				if (advancedModeEnabled) {
					failedContent.AddChild(CreateRequestTable(pageMaker, ctx, getters, new QueueColumn[] { QueueColumn.IDENTIFIER, QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.PERSISTENCE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "failed-download-file-unknownmime", type, QueueType.FailedUnknownMIMEType));
				} else {
					failedContent.AddChild(CreateRequestTable(pageMaker, ctx, getters, new QueueColumn[] { QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "failed-download-file-unknownmime", type, QueueType.FailedUnknownMIMEType));
				}
			}

		}

		if (!uncompletedDownload.JIsEmpty()) {
			contentNode.AddChild("a", "id", "uncompletedDownload");
			HTMLNode uncompletedContent = pageMaker.GetInfobox("requests_in_progress", L10n("wipD", new string[]{ "size" }, new string[]{ JavaString.ValueOf(uncompletedDownload.Size()) }), contentNode, "download-progressing", false);
			if (advancedModeEnabled) {
		uncompletedContent.AddChild(
		    CreateRequestTable(
			pageMaker, ctx, uncompletedDownload,
			new QueueColumn[] {
			    QueueColumn.IDENTIFIER, QueueColumn.PRIORITY, QueueColumn.SIZE,
			    QueueColumn.MIME_TYPE, QueueColumn.PROGRESS, QueueColumn.LAST_ACTIVITY,
			    /* FIXME: This column has been disabled since it will always show
			     * "never" even if parts of the file transfer failed due to temporary
			     * reasons such as "data not found" / "route not found" / etc. This is
			     * due to shortcomings in the underlying event framework. Please
			     * re-enable it once the underlying issue is fixed:
			     * http://bugs.hyphanet.org/view.php?id=6526 */
			    // QueueColumn.LAST_FAILURE,
			    QueueColumn.PERSISTENCE, QueueColumn.FILENAME,
			    QueueColumn.KEY, QueueColumn.COMPAT_MODE },
			priorityClasses, advancedModeEnabled, "uncompleted-download",
			QueueType.UncompletedDownload)
		);
			} else {
				uncompletedContent.AddChild(CreateRequestTable(pageMaker, ctx, uncompletedDownload, new QueueColumn[] { QueueColumn.PRIORITY, QueueColumn.SIZE, QueueColumn.PROGRESS, QueueColumn.LAST_ACTIVITY, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "uncompleted-download", QueueType.UncompletedDownload));
			}
		}

		if (!uncompletedUpload.JIsEmpty()) {
			contentNode.AddChild("a", "id", "uncompletedUpload");
			HTMLNode uncompletedContent = pageMaker.GetInfobox("requests_in_progress", L10n("wipU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(uncompletedUpload.Size()) }), contentNode, "upload-progressing", false);
			if (advancedModeEnabled) {
		uncompletedContent.AddChild(
		    CreateRequestTable(
			pageMaker, ctx, uncompletedUpload,
			new QueueColumn[] {
			    QueueColumn.IDENTIFIER, QueueColumn.PRIORITY, QueueColumn.SIZE,
			    QueueColumn.MIME_TYPE, QueueColumn.PROGRESS, QueueColumn.LAST_ACTIVITY,
			    /* FIXME: This column has been disabled since it will always show
			     * "never" even if parts of the file transfer failed due to temporary
			     * reasons such as "data not found" / "route not found" / etc. This is
			     * due to shortcomings in the underlying event framework. Please
			     * re-enable it once the underlying issue is fixed:
			     * http://bugs.hyphanet.org/view.php?id=6526 */
			    // QueueColumn.LAST_FAILURE,
			    QueueColumn.PERSISTENCE, QueueColumn.FILENAME,
			    QueueColumn.KEY },
			priorityClasses, advancedModeEnabled, "uncompleted-upload-file",
			QueueType.UncompletedUpload)
		);
			} else {
				uncompletedContent.AddChild(CreateRequestTable(pageMaker, ctx, uncompletedUpload, new QueueColumn[] { QueueColumn.PRIORITY, QueueColumn.FILENAME, QueueColumn.SIZE, QueueColumn.PROGRESS, QueueColumn.LAST_ACTIVITY, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "uncompleted-upload-file", QueueType.UncompletedUpload));
			}
		}

		if (!uncompletedDirUpload.JIsEmpty()) {
			contentNode.AddChild("a", "id", "uncompletedDirUpload");
			HTMLNode uncompletedContent = pageMaker.GetInfobox("requests_in_progress", L10n("wipDU", new string[]{ "size" }, new string[]{ JavaString.ValueOf(uncompletedDirUpload.Size()) }), contentNode, "download-progressing upload-progressing", false);
			if (advancedModeEnabled) {
		uncompletedContent.AddChild(
		    CreateRequestTable(
			pageMaker, ctx, uncompletedDirUpload,
			new QueueColumn[] {
			    QueueColumn.IDENTIFIER, QueueColumn.FILES, QueueColumn.PRIORITY,
			    QueueColumn.TOTAL_SIZE, QueueColumn.PROGRESS, QueueColumn.LAST_ACTIVITY,
			    /* FIXME: This column has been disabled since it will always show
			     * "never" even if parts of the file transfer failed due to temporary
			     * reasons such as "data not found" / "route not found" / etc. This is
			     * due to shortcomings in the underlying event framework. Please
			     * re-enable it once the underlying issue is fixed:
			     * http://bugs.hyphanet.org/view.php?id=6526 */
			    // QueueColumn.LAST_FAILURE,
			    QueueColumn.PERSISTENCE, QueueColumn.KEY },
			priorityClasses, advancedModeEnabled, "uncompleted-upload-dir",
			QueueType.UncompletedDirUpload)
		);
			} else {
				uncompletedContent.AddChild(CreateRequestTable(pageMaker, ctx, uncompletedDirUpload, new QueueColumn[] { QueueColumn.PRIORITY, QueueColumn.FILES, QueueColumn.TOTAL_SIZE, QueueColumn.PROGRESS, QueueColumn.LAST_ACTIVITY, QueueColumn.KEY }, priorityClasses, advancedModeEnabled, "uncompleted-upload-dir", QueueType.UncompletedDirUpload));
			}
		}

		if(!uploads) {
			contentNode.AddChild(CreateBulkDownloadForm(ctx, pageMaker));
		}

		return pageNode;
	}

	private HTMLNode SendEmptyQueuePage(IToadletContext ctx, PageMaker pageMaker) {
	PageNode page = pageMaker.GetPageNode(L10n("title"+(uploads?"Uploads":"Downloads")), ctx);
	HTMLNode pageNode = page.GetOuterNode();
	HTMLNode contentNode = page.GetContentNode();
	/* add alert summary box */
	if(ctx.IsAllowedFullAccess())
	    contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
	HTMLNode infoboxContent = pageMaker.GetInfobox("infobox-information", L10n("globalQueueIsEmpty"), contentNode, "queue-empty", true);
	infoboxContent.AddChild("#", L10n("noTaskOnGlobalQueue"));
	if(!uploads)
	    contentNode.AddChild(CreateBulkDownloadForm(ctx, pageMaker));
	return pageNode;
    }

    private HTMLNode CreateReasonCell(string failureReason) {
		HTMLNode reasonCell = new HTMLNode("td", "class", "request-reason");
		if (failureReason == null) {
			reasonCell.AddChild("span", "class", "failure_reason_unknown", L10n("unknown"));
		} else {
			reasonCell.AddChild("span", "class", "failure_reason_is", failureReason);
		}
		return reasonCell;
	}

	public static HTMLNode CreateProgressCell(bool advancedMode, bool started, COMPRESS_STATE compressing, int fetched, int failed, int fatallyFailed, int min, int total, bool finalized, bool upload) {
		HTMLNode progressCell = new HTMLNode("td", "class", "request-progress");
		if (!started) {
			progressCell.AddChild("#", L10n("starting"));
			return progressCell;
		}
		if(compressing == COMPRESS_STATE.WAITING && advancedMode) {
			progressCell.AddChild("#", L10n("awaitingCompression"));
			return progressCell;
		}
		if(compressing != COMPRESS_STATE.WORKING) {
			progressCell.AddChild("#", L10n("compressing"));
			return progressCell;
		}

		//double frac = p.getSuccessFraction();
		if (!advancedMode || total < min /* FIXME why? */) {
			total = min;
		}

		if ((fetched < 0) || (total <= 0)) {
			progressCell.AddChild("span", "class", "progress_fraction_unknown", L10n("unknown"));
		} else {
			int fetchedPercent = (int) (fetched / (double) total * 100);
			int failedPercent = (int) (failed / (double) total * 100);
			int fatallyFailedPercent = (int) (fatallyFailed / (double) total * 100);
			int minPercent = (int) (min / (double) total * 100);
			HTMLNode progressBar = progressCell.AddChild("div", "class", "progressbar");
			progressBar.AddChild("div", new string[] { "class", "style" }, new string[] { "progressbar-done", "width: " + fetchedPercent + "%;" });

			if (failed > 0)
				progressBar.AddChild("div", new string[] { "class", "style" }, new string[] { "progressbar-failed", "width: " + failedPercent + "%;" });
			if (fatallyFailed > 0)
				progressBar.AddChild("div", new string[] { "class", "style" }, new string[] { "progressbar-failed2", "width: " + fatallyFailedPercent + "%;" });
			if ((fetched + failed + fatallyFailed) < min)
				progressBar.AddChild("div", new string[] { "class", "style" }, new string[] { "progressbar-min", "width: " + (minPercent - fetchedPercent) + "%;" });

			NumberFormat nf = NumberFormat.GetInstance();
			nf.SetMaximumFractionDigits(1);
			string prefix = '('+JavaString.ValueOf(fetched) + "/ " + JavaString.ValueOf(min)+"): ";
			if (finalized) {
				progressBar.AddChild("div", new string[] { "class", "title" }, new string[] { "progress_fraction_finalized", prefix + L10n("progressbarAccurate") }, nf.Format((int) ((fetched / (double) min) * 1000) / 10.0) + '%');
			} else {
				string text = nf.Format((int) ((fetched / (double) min) * 1000) / 10.0)+ '%';
				if(!finalized)
					text = "" + fetched + " ("+text+"??)";
				progressBar.AddChild("div", new string[] { "class", "title" }, new string[] { "progress_fraction_not_finalized", prefix + NodeL10n.GetBase().GetString(upload ? "QueueToadlet.uploadProgressbarNotAccurate" : "QueueToadlet.progressbarNotAccurate") }, text);
			}
		}
		return progressCell;
	}

	private HTMLNode CreateNumberCell(int numberOfFiles) {
		HTMLNode numberCell = new HTMLNode("td", "class", "request-files");
		numberCell.AddChild("span", "class", "number_of_files", JavaString.ValueOf(numberOfFiles));
		return numberCell;
	}

	private HTMLNode CreateFilenameCell(FileInfo filename) {
		HTMLNode filenameCell = new HTMLNode("td", "class", "request-filename");
		if (filename != null) {
			filenameCell.AddChild("span", "class", "filename_is", filename.ToString());
		} else {
			filenameCell.AddChild("span", "class", "filename_none", L10n("none"));
		}
		return filenameCell;
	}

	private HTMLNode CreatePriorityCell(short priorityClass, string[] priorityClasses) {
		HTMLNode priorityCell = new HTMLNode("td", "class", "request-priority");
		if(priorityClass < 0 || priorityClass >= priorityClasses.Length) {
			priorityCell.AddChild("span", "class", "priority_unknown", L10n("unknown"));
		} else {
			priorityCell.AddChild("span", "class", "priority_is", priorityClasses[priorityClass]);
		}
		return priorityCell;
	}

	private HTMLNode CreatePriorityControl(PageMaker pageMaker, IToadletContext ctx, short priorityClass, string[] priorityClasses, bool advancedModeEnabled, bool isUpload, string controlSuffix) {
		HTMLNode priorityDiv = new HTMLNode("div", "class", "request-priority nowrap");
		priorityDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "change_priority" + controlSuffix, NodeL10n.GetBase().GetString(isUpload ? "QueueToadlet.changeUploadPriorities" : "QueueToadlet.changeDownloadPriorities") });
		HTMLNode prioritySelect = priorityDiv.AddChild("select", "name", "priority"+controlSuffix);
		for (int p = 0; p < RequestStarter.NUMBER_OF_PRIORITY_CLASSES; p++) {
			if(p <= RequestStarter.INTERACTIVE_PRIORITY_CLASS && !advancedModeEnabled) continue;
			if (p == priorityClass) {
				prioritySelect.AddChild("option", new string[] { "value", "selected" }, new string[] { JavaString.ValueOf(p), "selected" }, priorityClasses[p]);
			} else {
				prioritySelect.AddChild("option", "value", JavaString.ValueOf(p), priorityClasses[p]);
			}
		}
		return priorityDiv;
	}
	
	private HTMLNode CreateRecommendControl(PageMaker pageMaker, IToadletContext ctx) {
		HTMLNode recommendDiv = new HTMLNode("div", "class", "request-recommend");
		recommendDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "recommend_request", L10n("recommendFilesToFriends") });
		return recommendDiv;
	}

	/** Create a delete or restart control at the top of a table. It applies to whichever requests are checked in the table below. */
	private HTMLNode CreateDeleteControl(PageMaker pageMaker, IToadletContext ctx, string mimeType, QueueType queueType) {
		HTMLNode deleteDiv = new HTMLNode("div", "class", "request-delete");
		if (queueType == QueueType.CompletedDownloadToTemp) {
			deleteDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "delete_request", L10n("deleteFilesFromTemp") });
		} else if (!queueType.isCompleted) {
			deleteDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "remove_request", L10n("cancelSelected") });
		} else {
			deleteDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "remove_request", L10n("removeFilesFromList") });
		}
		if (queueType == QueueType.CompletedDownloadToDisk) {
			deleteDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "remove_finished_downloads_request", L10n("removeFinishedDownloads") });
		}
		if (queueType == QueueType.CompletedUpload) {
			deleteDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "remove_finished_uploads_request", L10n("removeFinishedUploads") });
		}
		if (queueType.isFailed) {
			string restartName = NodeL10n.GetBase().GetString("QueueToadlet.restartSelected");
			deleteDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "restart_request", restartName });
			if(mimeType != null) {
				HTMLNode input = deleteDiv.AddChild("input", new string[] { "type", "name", "value" }, new string[] {"checkbox", "disableFilterData", "disableFilterData" });
				deleteDiv.AddChild("#", L10n("disableFilter", "type", mimeType));
			}
		}
		return deleteDiv;
	}

	private HTMLNode CreatePanicBox(PageMaker pageMaker, IToadletContext ctx) {
		InfoboxNode infobox = pageMaker.GetInfobox("infobox-alert", L10n("panicButtonTitle"), "panic-button", true);
		HTMLNode panicBox = infobox.GetOuterNode();
		HTMLNode panicForm = ctx.AddFormChild(infobox.GetContentNode(), Path(), "queuePanicForm");
		panicForm.AddChild("#", (SimpleToadletServer.noConfirmPanic ? L10n("panicButtonNoConfirmation") : L10n("panicButtonWithConfirmation")) + ' ');
		panicForm.AddChild("input", new string[] { "type", "name", "value" }, new string[] { "submit", "panic", L10n("panicButton") });
		return panicBox;
	}

	private HTMLNode CreateIdentifierCell(FreenetURI uri, string identifier, bool directory) {
		HTMLNode identifierCell = new HTMLNode("td", "class", "request-identifier");
		if (uri != null) {
			identifierCell.AddChild("span", "class", "identifier_with_uri").AddChild("a", "href", "/" + uri + (directory ? "/" : ""), identifier);
		} else {
			identifierCell.AddChild("span", "class", "identifier_without_uri", identifier);
		}
		return identifierCell;
	}

	private HTMLNode CreatePersistenceCell(bool persistent, bool persistentForever) {
		HTMLNode persistenceCell = new HTMLNode("td", "class", "request-persistence");
		if (persistentForever) {
			persistenceCell.AddChild("span", "class", "persistence_forever", L10n("persistenceForever"));
		} else if (persistent) {
			persistenceCell.AddChild("span", "class", "persistence_reboot", L10n("persistenceReboot"));
		} else {
			persistenceCell.AddChild("span", "class", "persistence_none", L10n("persistenceNone"));
		}
		return persistenceCell;
	}

	private HTMLNode CreateTypeCell(string type) {
		HTMLNode typeCell = new HTMLNode("td", "class", "request-type");
		if (type != null) {
			typeCell.AddChild("span", "class", "mimetype_is", type);
		} else {
			typeCell.AddChild("span", "class", "mimetype_unknown", L10n("unknown"));
		}
		return typeCell;
	}

	private HTMLNode CreateSizeCell(long dataSize, bool confirmed, bool advancedModeEnabled) {
		HTMLNode sizeCell = new HTMLNode("td", "class", "request-size");
		if (dataSize > 0 && (confirmed || advancedModeEnabled)) {
			sizeCell.AddChild("span", "class", "filesize_is", (confirmed ? "" : ">= ") + SizeUtil.FormatSize(dataSize) + (confirmed ? "" : " ??"));
		} else {
			sizeCell.AddChild("span", "class", "filesize_unknown", L10n("unknown"));
		}
		return sizeCell;
	}

	private HTMLNode CreateKeyCell(FreenetURI uri, bool addSlash) {
		HTMLNode keyCell = new HTMLNode("td", "class", "request-key");
		if (uri != null) {
			keyCell.AddChild("span", "class", "key_is").AddChild("a", "href", '/' + uri.ToString() + (addSlash ? "/" : ""), uri.ToShortString() + (addSlash ? "/" : ""));
		} else {
			keyCell.AddChild("span", "class", "key_unknown", L10n("unknown"));
		}
		return keyCell;
	}

	private HTMLNode CreateBulkDownloadForm(IToadletContext ctx, PageMaker pageMaker) {
		InfoboxNode infobox = pageMaker.GetInfobox(
			L10n("downloadFiles"), "grouped-downloads", true);
		HTMLNode downloadBox = infobox.GetOuterNode();
		HTMLNode downloadBoxContent = infobox.GetContentNode();
		HTMLNode downloadForm = ctx.AddFormChild(downloadBoxContent, Path(), "queueDownloadForm");
		downloadForm.AddChild("#", L10n("downloadFilesInstructions"));
		downloadForm.AddChild("br");
		downloadForm.AddChild("textarea",
			new string[] { "id", "name", "cols", "rows" },
			new string[] { "bulkDownloads", "bulkDownloads", "120", "8" });
		downloadForm.AddChild("br");
		PHYSICAL_THREAT_LEVEL threatLevel = core.GetNode().GetSecurityLevels().GetPhysicalThreatLevel();
		//Force downloading to encrypted space if high/maximum threat level or if the user has disabled
		//downloading to disk.
		if(threatLevel == PHYSICAL_THREAT_LEVEL.HIGH || threatLevel == PHYSICAL_THREAT_LEVEL.MAXIMUM ||
			FProxyToadlet.IsDownloadDisabledOrUnsafe(ctx, core)) {
			downloadForm.AddChild("input",
				new string[] { "type", "name", "value" },
				new string[] { "hidden", "target", "direct" });
		} else if(threatLevel == PHYSICAL_THREAT_LEVEL.LOW) {
			downloadForm.AddChild("input",
				new string[] { "type", "name", "value" },
				new string[] { "hidden", "target", "disk" });
			SelectLocation(downloadForm);
		} else {
			downloadForm.AddChild("br");
			downloadForm.AddChild("input",
				new string[] { "type", "value", "name", "id" },
				new string[] { "radio", "disk", "target", "bulkDownloadSelectOptionDisk" }
					//Nicer spacing for radio button
				).AddChild("label",
					new string[] { "for" },
					new string[] { "bulkDownloadSelectOptionDisk" },
					' '+L10n("bulkDownloadSelectOptionDisk")+' ');
			SelectLocation(downloadForm);
			downloadForm.AddChild("br");
			downloadForm.AddChild("input",
				new string[] { "type", "value", "name", "checked", "id" },
				new string[] { "radio", "direct", "target", "checked", "bulkDownloadSelectOptionDirect" }
				).AddChild("label",
					new string[] { "for" },
					new string[] { "bulkDownloadSelectOptionDirect" },
					' '+L10n("bulkDownloadSelectOptionDirect")+' ');
		}
		HTMLNode filterControl = downloadForm.AddChild("div", L10n("filterData"));
		filterControl.AddChild("input",
			new string[] { "type", "name", "value", "checked", "id" },
			new string[] { "checkbox", "filterData", "filterData", "checked", "filterDataMessage"});
		filterControl.AddChild("label",
			new string[] { "for" },
			new string[] { "filterDataMessage" },
			L10n("filterDataMessage"));
		downloadForm.AddChild("br");
		downloadForm.AddChild("input",
			new string[] { "type", "name", "value" },
			new string[] { "submit", "insert", L10n("download") });
		return downloadBox;
	}

	private void SelectLocation(HTMLNode node) {
		string downloadLocation = core.GetDownloadsDir().GetAbsolutePath();
		//If the download directory isn't allowed, yet downloading is, at least one directory must
		//have been explicitly defined, so take the first one.
		if (!core.AllowDownloadTo(core.GetDownloadsDir())) {
			downloadLocation = core.GetAllowedDownloadDirs()[0].GetAbsolutePath();
		}
		node.AddChild("input",
			new string[] { "type", "name", "value", "maxlength", "size" },
			new string[] { "text", "path", downloadLocation, JavaString.ValueOf(MAX_FILENAME_LENGTH),
				JavaString.ValueOf(downloadLocation.Length)});
		node.AddChild("input",
			new string[] { "type", "name", "value" },
			new string[] { "submit", "select-location", L10n("browseToChange")+"..." });
	}

	/**
	 * Creates a table cell that contains the time of the last activity, as per
	 * {@link TimeUtil#formatTime(long)}.
	 *
	 * @param now
	 *	      The current time (for a unified point of reference for the
	 *	      whole page)
	 * @param lastActivity
	 *	      The last activity of the request
	 * @return The created table cell HTML node
	 */
	private HTMLNode CreateLastActivityCell(long now, JavaDate lastActivity) {
		HTMLNode lastActivityCell = new HTMLNode("td", "class", "request-last-activity");
		if (lastActivity == null) {
	    // During normal operation, lastActivity will never be null even if there was no
	    // activity yet. It will default to the Date when the request was added. (See
	    // ClientRequester.getLatestSuccess() for the usability motivation behind that.)
	    // lastActivity can however be null if the user had been using a pre-release of
	    // purge-db4o which did not store the lastActivity Date to the database yet.
	    // Thus, we initialize to "unknown" instead of "never" to stress that there was possibly
	    // activity but we cannot know because the Date was not stored yet.
			lastActivityCell.AddChild("i", L10n("lastActivity.unknown"));
		} else {
	    lastActivityCell.AddChild("#", L10n("lastActivity.ago", "time",
		TimeUtil.FormatTime(now - lastActivity.GetTime())));
		}
		return lastActivityCell;
	}
	
    /** @see #createLastActivityCell(long, Date) */
    private HTMLNode CreateLastFailureCell(long now, JavaDate lastFailure) {
	HTMLNode lastFailureCell = new HTMLNode("td", "class", "request-last-failure");
	if (lastFailure == null) {
	    // This is "never" instead of "unknown" because the backend of RequestStatus uses null
	    // to signalize that no failure has happened yet.
	    lastFailureCell.AddChild("i", L10n("lastFailure.never"));
	} else {
	    lastFailureCell.AddChild("#", L10n("lastFailure.ago", "time",
		TimeUtil.FormatTime(now - lastFailure.GetTime())));
	}
	return lastFailureCell;
    }

	private HTMLNode CreateRequestTable(PageMaker pageMaker, IToadletContext ctx, IReadOnlyList<RequestStatus> requests, QueueColumn[] columns, string[] priorityClasses, bool advancedModeEnabled, string id, QueueType queueType) {
		return CreateRequestTable(pageMaker, ctx, requests, columns, priorityClasses, advancedModeEnabled, id, null, queueType);
	}
	
	private HTMLNode CreateRequestTable(PageMaker pageMaker, IToadletContext ctx, IReadOnlyList<RequestStatus> requests, QueueColumn[] columns, string[] priorityClasses, bool advancedModeEnabled, string id, string mimeType, QueueType queueType) {
		bool hasFriends = core.GetNode().GetDarknetConnections().Length > 0;
		long now = Java.CurrentTimeMillis();
		
		HTMLNode formDiv = new HTMLNode("div", "class", "request-table-form");
		HTMLNode form = ctx.AddFormChild(formDiv, Path(), "request-table-form-"+id+(advancedModeEnabled?"-advanced":"-simple"));
		
		CreateRequestTableButtons(form, pageMaker, ctx, mimeType, hasFriends, advancedModeEnabled, priorityClasses, true, queueType);

		HTMLNode table = form.AddChild("table", "class", "requests");
		HTMLNode headerRow = table.AddChild("tr", "class", "table-header");

		// Checkbox header
		headerRow.AddChild("th"); // No description

		//Add a header for each column.
		foreach (QueueColumn column in columns) {
			switch (column) {
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.IDENTIFIER:
					headerRow.AddChild("th").AddChild("a", "href", (isReversed ? "?sortBy=id" : "?sortBy=id&reversed")).AddChild("#", L10n("identifier"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.SIZE:
					headerRow.AddChild("th").AddChild("a", "href", (isReversed ? "?sortBy=size" : "?sortBy=size&reversed")).AddChild("#", L10n("size"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.MIME_TYPE:
					headerRow.AddChild("th", L10n("mimeType"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.PERSISTENCE:
					headerRow.AddChild("th", L10n("persistence"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.KEY:
					headerRow.AddChild("th", L10n("key"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.FILENAME:
					headerRow.AddChild("th", L10n("fileName"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.PRIORITY:
					headerRow.AddChild("th", L10n("priority"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.FILES:
					headerRow.AddChild("th", L10n("files"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.TOTAL_SIZE:
					headerRow.AddChild("th", L10n("totalSize"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.PROGRESS:
					headerRow.AddChild("th").AddChild("a", "href", (isReversed ? "?sortBy=progress" : "?sortBy=progress&reversed")).AddChild("#", L10n("progress"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.REASON:
					headerRow.AddChild("th", L10n("reason"));
					break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.LAST_ACTIVITY:
					headerRow.AddChild("th").AddChild("a", "href", (isReversed ? "?sortBy=lastActivity" : "?sortBy=lastActivity&reversed"), L10n("lastActivity"));
					break;
		case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.LAST_FAILURE:
		    headerRow.AddChild("th").AddChild("a", "href",
			    (isReversed ? "?sortBy=lastFailure" : "?sortBy=lastFailure&reversed"),
			    L10n("lastFailure"));
		    break;
				case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.COMPAT_MODE:
					headerRow.AddChild("th", L10n("compatibilityMode"));
					break;
			}
		}
		//Add a row with a checkbox for each request.
		int x = 0;
		foreach (RequestStatus clientRequest in requests) {
			HTMLNode requestRow = table.AddChild("tr", "class", "priority" + clientRequest.GetPriority());
			requestRow.AddChild(CreateCheckboxCell(clientRequest, x++));

			foreach (QueueColumn column in columns) {
				switch (column) {
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.IDENTIFIER:
						requestRow.AddChild(CreateIdentifierCell(clientRequest.GetURI(), clientRequest.GetIdentifier(), clientRequest is UploadDirRequestStatus));
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.SIZE:
						bool isFinal = true;
						if(clientRequest is DownloadRequestStatus)
							isFinal = ((DownloadRequestStatus)clientRequest).IsTotalFinalized();
						requestRow.AddChild(CreateSizeCell(clientRequest.GetDataSize(), isFinal, advancedModeEnabled));
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.MIME_TYPE:
						if (clientRequest is DownloadRequestStatus) {
							requestRow.AddChild(CreateTypeCell(((DownloadRequestStatus) clientRequest).GetMIMEType()));
						} else if (clientRequest is UploadFileRequestStatus) {
							requestRow.AddChild(CreateTypeCell(((UploadFileRequestStatus) clientRequest).GetMIMEType()));
						}
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.PERSISTENCE:
						requestRow.AddChild(CreatePersistenceCell(clientRequest.IsPersistent(), clientRequest.IsPersistentForever()));
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.KEY:
						if (clientRequest is DownloadRequestStatus) {
							requestRow.AddChild(CreateKeyCell(((DownloadRequestStatus) clientRequest).GetURI(), false));
						} else if (clientRequest is UploadFileRequestStatus) {
							requestRow.AddChild(CreateKeyCell(((UploadFileRequestStatus) clientRequest).GetFinalURI(), false));
						}else {
							requestRow.AddChild(CreateKeyCell(((UploadDirRequestStatus) clientRequest).GetFinalURI(), true));
						}
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.FILENAME:
						if (clientRequest is DownloadRequestStatus) {
							requestRow.AddChild(CreateFilenameCell(((DownloadRequestStatus) clientRequest).GetDestFilename()));
						} else if (clientRequest is UploadFileRequestStatus) {
							requestRow.AddChild(CreateFilenameCell(((UploadFileRequestStatus) clientRequest).GetOrigFilename()));
						}
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.PRIORITY:
						requestRow.AddChild(CreatePriorityCell(clientRequest.GetPriority(), priorityClasses));
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.FILES:
						requestRow.AddChild(CreateNumberCell(((UploadDirRequestStatus) clientRequest).GetNumberOfFiles()));
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.TOTAL_SIZE:
						requestRow.AddChild(CreateSizeCell(((UploadDirRequestStatus) clientRequest).GetTotalDataSize(), true, advancedModeEnabled));
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.PROGRESS:
						if(clientRequest is UploadFileRequestStatus)
							requestRow.AddChild(CreateProgressCell(ctx.IsAdvancedModeEnabled(),
									clientRequest.IsStarted(), ((UploadFileRequestStatus)clientRequest).IsCompressing(),
									clientRequest.GetFetchedBlocks(), clientRequest.GetFailedBlocks(),
									clientRequest.GetFatalyFailedBlocks(), clientRequest.GetMinBlocks(),
									clientRequest.GetTotalBlocks(),
									clientRequest.IsTotalFinalized() || clientRequest is UploadFileRequestStatus,
									queueType.isUpload));
						else
							requestRow.AddChild(CreateProgressCell(ctx.IsAdvancedModeEnabled(),
									clientRequest.IsStarted(), COMPRESS_STATE.WORKING,
									clientRequest.GetFetchedBlocks(), clientRequest.GetFailedBlocks(),
									clientRequest.GetFatalyFailedBlocks(), clientRequest.GetMinBlocks(),
									clientRequest.GetTotalBlocks(),
									clientRequest.IsTotalFinalized() || clientRequest is UploadFileRequestStatus,
									queueType.isUpload));
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.REASON:
						requestRow.AddChild(CreateReasonCell(clientRequest.GetFailureReason(false)));
						break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.LAST_ACTIVITY:
						requestRow.AddChild(CreateLastActivityCell(now, clientRequest.GetLastSuccess()));
						break;
		    case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.LAST_FAILURE:
			requestRow.AddChild(CreateLastFailureCell(now,
				clientRequest.GetLastFailure()));
			break;
					case var _ when column == Freenet.Clients.Http.QueueToadlet.QueueColumn.COMPAT_MODE:
						if(clientRequest is DownloadRequestStatus) {
							requestRow.AddChild(CreateCompatModeCell((DownloadRequestStatus)clientRequest));
						} else {
							requestRow.AddChild("td");
						}
						break;
				}
			}
		}
		CreateRequestTableButtons(form, pageMaker, ctx, mimeType, hasFriends, advancedModeEnabled, priorityClasses, false, queueType);
		return formDiv;
	}

	private bool QueueCannotRecommend(QueueType queueType) {
		return queueType.isUpload && !queueType.isCompleted;
	}
  
	private void CreateRequestTableButtons(HTMLNode form, PageMaker pageMaker,
			IToadletContext ctx, string mimeType, bool hasFriends,
			bool advancedModeEnabled, string[] priorityClasses,	bool top,
			QueueType queueType) {
		form.AddChild(CreateDeleteControl(pageMaker, ctx, mimeType, queueType));
		if (hasFriends && !QueueCannotRecommend(queueType)) {
			form.AddChild(CreateRecommendControl(pageMaker, ctx));
		}
		if (!(queueType.isFailed || queueType.isCompleted)) {
			form.AddChild(CreatePriorityControl(pageMaker, ctx, RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS, priorityClasses, advancedModeEnabled, queueType.isUpload, top ? "_top" : "_bottom"));
		}
	}

	private HTMLNode CreateCheckboxCell(RequestStatus clientRequest, int counter) {
		HTMLNode cell = new HTMLNode("td", "class", "checkbox-cell");
		string identifier = clientRequest.GetIdentifier();
		cell.AddChild("input", new string[] { "type", "name", "value" },
				new string[] { "checkbox", "identifier-"+counter, identifier } );
		FreenetURI uri;
		long size = -1;
		string filename = null;
		if(clientRequest is DownloadRequestStatus) {
			uri = clientRequest.GetURI();
			size = clientRequest.GetDataSize();
		} else if(clientRequest is UploadRequestStatus) {
			uri = ((UploadRequestStatus)clientRequest).GetFinalURI();
			size = clientRequest.GetDataSize();
		} else {
			uri = null;
		}
		if(uri != null) {
			cell.AddChild("input", new string[] { "type", "name", "value" },
					new string[] { "hidden", "key-"+counter, uri.ToASCIIString() });
		}
		filename = clientRequest.GetPreferredFilenameSafe();
		if(size != -1)
			cell.AddChild("input", new string[] { "type", "name", "value" },
					new string[] { "hidden", "size-"+counter, JavaString.ValueOf(size) });
		if(filename != null)
			cell.AddChild("input", new string[] { "type", "name", "value" },
					new string[] { "hidden", "filename-"+counter, filename });
		return cell;
	}

	private HTMLNode CreateCompatModeCell(DownloadRequestStatus get) {
		HTMLNode compatCell = new HTMLNode("td", "class", "request-compat-mode");
		InsertContext.CompatibilityMode[] compat = get.GetCompatibilityMode();
		if(!(compat[0] == InsertContext.CompatibilityMode.COMPAT_UNKNOWN && compat[1] == InsertContext.CompatibilityMode.COMPAT_UNKNOWN)) {
			if(compat[0] == compat[1])
				compatCell.AddChild("#", NodeL10n.GetBase().GetString("InsertContext.CompatibilityMode."+compat[0].Name())); // FIXME l10n
			else
				compatCell.AddChild("#", NodeL10n.GetBase().GetString("InsertContext.CompatibilityMode."+compat[0].Name())+" - "+NodeL10n.GetBase().GetString("InsertContext.CompatibilityMode."+compat[1].Name())); // FIXME l10n
			byte[] overrideCryptoKey = get.GetOverriddenSplitfileCryptoKey();
			if(overrideCryptoKey != null)
				compatCell.AddChild("#", " - "+L10n("overriddenCryptoKeyInCompatCell")+": "+HexUtil.BytesToHex(overrideCryptoKey));
			if(get.DetectedDontCompress())
				compatCell.AddChild("#", " ("+L10n("dontCompressInCompatCell")+")");
		}
		return compatCell;
	}

	/**
	 * List of completed request identifiers which the user hasn't acknowledged yet.
	 */
	private readonly HashSet<string> completedRequestIdentifiers = new HashSet<string>();

	private readonly IDictionary<string, GetCompletedEvent> completedGets = new OrderedDictionary<string, GetCompletedEvent>();
	private readonly IDictionary<string, PutCompletedEvent> completedPuts = new OrderedDictionary<string, PutCompletedEvent>();
	private readonly IDictionary<string, PutDirCompletedEvent> completedPutDirs = new OrderedDictionary<string, PutDirCompletedEvent>();

	public virtual void NotifyFailure(ClientRequest req) {
		// FIXME do something???
	}

	public virtual void NotifySuccess(ClientRequest req) {
		if(uploads == req is ClientGet) return;
		lock (completedRequestIdentifiers) {
			completedRequestIdentifiers.JAdd(req.GetIdentifier());
		}
		RegisterAlert(req); // should be safe here
		SaveCompletedIdentifiersOffThread();
	}

	private void SaveCompletedIdentifiersOffThread() {
		core.GetExecutor().Execute(new Runnable(() => {
				SaveCompletedIdentifiers();
			}), "Save completed identifiers");
	}

	private void LoadCompletedIdentifiers() {
		string dl = uploads ? "uploads" : "downloads";
		FileInfo completedIdentifiersList = core.GetNode().UserDir().File("completed.list."+dl);
		FileInfo completedIdentifiersListNew = core.GetNode().UserDir().File("completed.list."+dl+".bak");
		FileInfo oldCompletedIdentifiersList = core.GetNode().UserDir().File("completed.list");
		bool migrated = false;
		if(!ReadCompletedIdentifiers(completedIdentifiersList)) {
			if(!ReadCompletedIdentifiers(completedIdentifiersListNew)) {
				ReadCompletedIdentifiers(oldCompletedIdentifiersList);
				migrated = true;
			}
		} else
			oldCompletedIdentifiersList.JDelete();
		bool writeAnyway = migrated;
		core.GetClientContext().jobRunner.Queue(new PersistentJob(context => {
				string[] identifiers;
				bool changed = writeAnyway;
				lock (completedRequestIdentifiers) {
					identifiers = completedRequestIdentifiers.JToArray<string>();
				}
				foreach (string identifier in identifiers) {
					ClientRequest req = fcp.GetGlobalRequest(identifier);
					if(req == null || req is ClientGet == uploads) {
						lock (completedRequestIdentifiers) {
							completedRequestIdentifiers.JRemove(identifier);
						}
						changed = true;
						continue;
					}
					RegisterAlert(req);
				}
				if(changed) SaveCompletedIdentifiers();
				return false;
			}, "QueueToadlet LoadCompletedIdentifiers"), NativeThread.HIGH_PRIORITY);
	}

	private bool ReadCompletedIdentifiers(FileInfo file) {
		Stream fis = null;
		try {
			fis = JavaIO.OpenRead(file);
			Stream bis = new BufferedInputStream(fis);
			TextReader isr = JavaCharsets.NewReader(bis, Encoding.UTF8);
			TextReader br = isr;
			lock (completedRequestIdentifiers) {
				completedRequestIdentifiers.Clear();
				while(true) {
					string identifier = br.ReadLine();
					if(identifier == null) return true;
					completedRequestIdentifiers.JAdd(identifier);
				}
			}
		} catch (EOFException e) {
			// Normal
			return true;
		} catch (FileNotFoundException e) {
			// Normal
			return false;
		} catch (IOException e) {
			Logger.Error(this, "Could not read completed identifiers list from "+file);
			return false;
		} finally {
			Closer.Close(fis);
		}
	}

	private void SaveCompletedIdentifiers() {
		Stream fos = null;
		TextWriter bw = null;
		string dl = uploads ? "uploads" : "downloads";
		FileInfo completedIdentifiersList = core.GetNode().UserDir().File("completed.list."+dl);
		FileInfo completedIdentifiersListNew = core.GetNode().UserDir().File("completed.list."+dl+".bak");
		FileInfo temp;
		try {
			temp = JavaFile.CreateTempFile("completed.list", ".tmp", core.GetNode().GetUserDir());
			temp.DeleteOnExit();
			fos = JavaIO.OpenWrite(temp);
			TextWriter osw = JavaCharsets.NewWriter(fos, Encoding.UTF8);
			bw = JavaIO.Buffered(osw);
			string[] identifiers;
			lock (completedRequestIdentifiers) {
				identifiers = completedRequestIdentifiers.JToArray<string>();
			}
			foreach (string identifier in identifiers)
				bw.Write(identifier+'\n');
		} catch (FileNotFoundException e) {
			Logger.Error(this, "Unable to save completed requests list (can't find node directory?!!?): "+e, e);
			return;
		} catch (IOException e) {
			Logger.Error(this, "Unable to save completed requests list: "+e, e);
			return;
		} finally {
			if(bw != null) {
				try {
					bw.Close();
				} catch (IOException e) {
					try {
						fos.Close();
					} catch (IOException e1) {
						// Ignore
					}
				}
			} else {
				try {
					fos.Close();
				} catch (IOException e1) {
					// Ignore
				}
			}
		}
		completedIdentifiersListNew.JDelete();
		temp.RenameTo(completedIdentifiersListNew);
		if(!completedIdentifiersListNew.RenameTo(completedIdentifiersList)) {
			completedIdentifiersList.JDelete();
			if(!completedIdentifiersListNew.RenameTo(completedIdentifiersList)) {
				Logger.Error(this, "Unable to store completed identifiers list because unable to rename "+completedIdentifiersListNew+" to "+completedIdentifiersList);
			}
		}
	}

	private void RegisterAlert(ClientRequest req) {
		string identifier = req.GetIdentifier();
		if(logMINOR)
			Logger.Minor(this, "Registering alert for "+identifier);
		if(!req.HasFinished()) {
			if(logMINOR)
				Logger.Minor(this, "Request hasn't finished: "+req+" for "+identifier, new Exception("debug"));
			return;
		}
		if(req is ClientGet) {
			FreenetURI uri = ((ClientGet)req).GetURI();
			if(uri == null) {
				Logger.Error(this, "No URI for supposedly finished request "+req);
				return;
			}
			long size = ((ClientGet)req).GetDataSize();
			GetCompletedEvent @event = new GetCompletedEvent(this, identifier, uri, size);
			lock (completedGets) {
				completedGets.JPut(identifier, @event);
			}
			core.GetAlerts().Register(@event);
		} else if(req is ClientPut) {
			FreenetURI uri = ((ClientPut)req).GetFinalURI();
			if(uri == null) {
				Logger.Error(this, "No URI for supposedly finished request "+req);
				return;
			}
			long size = ((ClientPut)req).GetDataSize();
			PutCompletedEvent @event = new PutCompletedEvent(this, identifier, uri, size);
			lock (completedPuts) {
				completedPuts.JPut(identifier, @event);
			}
			core.GetAlerts().Register(@event);
		} else if(req is ClientPutDir) {
			FreenetURI uri = ((ClientPutDir)req).GetFinalURI();
			if(uri == null) {
				Logger.Error(this, "No URI for supposedly finished request "+req);
				return;
			}
			long size = ((ClientPutDir)req).GetTotalDataSize();
			int files = ((ClientPutDir)req).GetNumberOfFiles();
			PutDirCompletedEvent @event = new PutDirCompletedEvent(this, identifier, uri, size, files);
			lock (completedPutDirs) {
				completedPutDirs.JPut(identifier, @event);
			}
			core.GetAlerts().Register(@event);
		}
	}

	internal static string L10n(string key) {
		return NodeL10n.GetBase().GetString("QueueToadlet."+key);
	}

	internal static string L10n(string key, string pattern, string value) {
		return NodeL10n.GetBase().GetString("QueueToadlet."+key, pattern, value);
	}

	internal static string L10n(string key, string[] pattern, string[] value) {
		return NodeL10n.GetBase().GetString("QueueToadlet."+key, pattern, value);
	}

	public virtual void OnRemove(ClientRequest req) {
		string identifier = req.GetIdentifier();
		lock (completedRequestIdentifiers) {
			completedRequestIdentifiers.JRemove(identifier);
		}
		if(req is ClientGet)
			lock (completedGets) {
				completedGets.JRemove(identifier);
			}
		else if(req is ClientPut)
			lock (completedPuts) {
				completedPuts.JRemove(identifier);
			}
		else if(req is ClientPutDir)
			lock (completedPutDirs) {
				completedPutDirs.JRemove(identifier);
			}
		SaveCompletedIdentifiersOffThread();
	}

	public virtual bool IsEnabled(IToadletContext ctx) {
		return (!container.PublicGatewayMode()) || ((ctx != null) && ctx.IsAllowedFullAccess());
	}

	internal const string PATH_UPLOADS = "/uploads/";
	internal const string PATH_DOWNLOADS = "/downloads/";
	
	internal static readonly HTMLNode DOWNLOADS_LINK = 
		HTMLNode.Link(PATH_DOWNLOADS).SetReadOnly();
	internal static readonly HTMLNode UPLOADS_LINK =
		HTMLNode.Link(PATH_UPLOADS).SetReadOnly();

	public override string Path() {
		if(uploads)
			return PATH_UPLOADS;
		else
			return PATH_DOWNLOADS;
	}

	public partial class GetCompletedEvent : StoringUserEvent<GetCompletedEvent> {
	internal QueueToadlet outer;


		internal readonly string identifier;
		internal readonly FreenetURI uri;
		internal readonly long size;

		public GetCompletedEvent(QueueToadlet outer, string identifier, FreenetURI uri, long size) : base(Type.GetCompleted, true, null, null, null, null, IUserAlert.MINOR, true, NodeL10n.GetBase().GetString("UserAlert.hide"), true, null, outer.completedGets) { this.outer = outer;
			this.identifier = identifier;
			this.uri = uri;
			this.size = size;
		}

		public override void OnDismiss() {
			base.OnDismiss();
			outer.SaveCompletedIdentifiersOffThread();
		}

		public override void OnEventDismiss() {
			lock (outer.completedRequestIdentifiers) {
				outer.completedRequestIdentifiers.JRemove(identifier);
			}
		}

		public override HTMLNode GetEventHTMLText() {
			HTMLNode text = new HTMLNode("div");
			NodeL10n.GetBase().AddL10nSubstitution(text, "QueueToadlet.downloadSucceeded",
					new string[] { "link", "origlink", "filename", "size" },
					new HTMLNode[] { HTMLNode.Link("/"+uri.ToASCIIString()+"?max-size="+size), HTMLNode.Link("/"+uri.ToASCIIString()), HTMLNode.Text(uri.GetPreferredFilename()), HTMLNode.Text(SizeUtil.FormatSize(size))});
			return text;
		}

		public override string GetTitle() {
			string title = null;
			lock (events) {
				if(events.Size() == 1)
					title = L10n("downloadSucceededTitle", "filename", uri.GetPreferredFilename());
				else
					title = L10n("downloadsSucceededTitle", "nr", JavaString.ValueOf(events.Size()));
			}
			return title;
		}

		public override string GetShortText() {
			return GetTitle();
		}

		public override string GetEventText() {
			return L10n("downloadSucceededTitle", "filename", uri.GetPreferredFilename());
		}

	}

	public partial class PutCompletedEvent : StoringUserEvent<PutCompletedEvent> {
	internal QueueToadlet outer;


		internal readonly string identifier;
		internal readonly FreenetURI uri;
		internal readonly long size;

		public PutCompletedEvent(QueueToadlet outer, string identifier, FreenetURI uri, long size) : base(Type.PutCompleted, true, null, null, null, null, IUserAlert.MINOR, true, NodeL10n.GetBase().GetString("UserAlert.hide"), true, null, outer.completedPuts) { this.outer = outer;
			this.identifier = identifier;
			this.uri = uri;
			this.size = size;
		}

		public override void OnDismiss() {
			base.OnDismiss();
			outer.SaveCompletedIdentifiersOffThread();
		}

		public override void OnEventDismiss() {
			lock (outer.completedRequestIdentifiers) {
				outer.completedRequestIdentifiers.JRemove(identifier);
			}
		}

		public override HTMLNode GetEventHTMLText() {
			HTMLNode text = new HTMLNode("div");
			NodeL10n.GetBase().AddL10nSubstitution(text, "QueueToadlet.uploadSucceeded",
					new string[] { "link", "filename", "size" },
					new HTMLNode[] { HTMLNode.Link("/"+uri.ToASCIIString()), HTMLNode.Text(uri.GetPreferredFilename()), HTMLNode.Text(SizeUtil.FormatSize(size))});
			return text;
		}

		public override string GetTitle() {
			string title = null;
			lock (events) {
				if(events.Size() == 1)
					title = L10n("uploadSucceededTitle", "filename", uri.GetPreferredFilename());
				else
					title = L10n("uploadsSucceededTitle", "nr", JavaString.ValueOf(events.Size()));
			}
			return title;
		}

		public override string GetShortText() {
			return GetTitle();
		}

		public override string GetEventText() {
			return L10n("uploadSucceededTitle", "filename", uri.GetPreferredFilename());
		}

	}

	public partial class PutDirCompletedEvent : StoringUserEvent<PutDirCompletedEvent> {
	internal QueueToadlet outer;


		internal readonly string identifier;
		internal readonly FreenetURI uri;
		internal readonly long size;
		internal readonly int files;

		public PutDirCompletedEvent(QueueToadlet outer, string identifier, FreenetURI uri, long size, int files) : base(Type.PutDirCompleted, true, null, null, null, null, IUserAlert.MINOR, true, NodeL10n.GetBase().GetString("UserAlert.hide"), true, null, outer.completedPutDirs) { this.outer = outer;
			this.identifier = identifier;
			this.uri = uri;
			this.size = size;
			this.files = files;
		}

		public override void OnDismiss() {
			base.OnDismiss();
			outer.SaveCompletedIdentifiersOffThread();
		}

		public override void OnEventDismiss() {
			lock (outer.completedRequestIdentifiers) {
				outer.completedRequestIdentifiers.JRemove(identifier);
			}
		}

		public override HTMLNode GetEventHTMLText() {
			string name = uri.GetPreferredFilename();
			HTMLNode text = new HTMLNode("div");
			NodeL10n.GetBase().AddL10nSubstitution(text, "QueueToadlet.siteUploadSucceeded",
					new string[] { "link", "filename", "size", "files" },
					new HTMLNode[] { HTMLNode.Link("/"+uri.ToASCIIString()), HTMLNode.Text(name), HTMLNode.Text(SizeUtil.FormatSize(size)), HTMLNode.Text(files) });
			return text;
		}

		public override string GetTitle() {
			string title = null;
			lock (events) {
				if(events.Size() == 1)
					title = L10n("siteUploadSucceededTitle", "filename", uri.GetPreferredFilename());
				else
					title = L10n("sitesUploadSucceededTitle", "nr", JavaString.ValueOf(events.Size()));
			}
			return title;
		}

		public override string GetShortText() {
			return GetTitle();
		}

		public override string GetEventText() {
			return L10n("siteUploadSucceededTitle", "filename", uri.GetPreferredFilename());
		}

	}


	public partial class OutputWrapper {
	internal QueueToadlet outer;
	internal OutputWrapper(QueueToadlet outer) { this.outer = outer; }

			internal bool done;
			internal HTMLNode pageNode;
			internal string plainText;
		}

	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}

	public partial class PersistentJob_Anon1 : IPersistentJob {
	internal QueueToadlet outer;

		internal CompatibilityMode cmode;
		internal bool compress;
		internal IRandomAccessBucket copiedBucket;
		internal IToadletContext ctx;
		internal CountDownLatch done;
		internal IHTTPUploadedFile file;
		internal string fnam;
		internal string identifier;
		internal FreenetURI insertURI;
		internal byte[] overrideSplitfileKey;
		internal PersistentJob_Anon1(QueueToadlet outer, CompatibilityMode cmode, bool compress, IRandomAccessBucket copiedBucket, IToadletContext ctx, CountDownLatch done, IHTTPUploadedFile file, string fnam, string identifier, FreenetURI insertURI, byte[] overrideSplitfileKey) { this.outer = outer; this.cmode = cmode; this.compress = compress; this.copiedBucket = copiedBucket; this.ctx = ctx; this.done = done; this.file = file; this.fnam = fnam; this.identifier = identifier; this.insertURI = insertURI; this.overrideSplitfileKey = overrideSplitfileKey; }


						public override string ToString() {
							return "QueueToadlet StartInsert";
						}

						public virtual bool Run(ClientContext context) {
							try {
							ClientPut clientPut;
							try {
								clientPut = new ClientPut(outer.fcp.GetGlobalForeverClient(), insertURI, identifier, int.MaxValue, null, RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS, Persistence.FOREVER, null, false, !compress, -1, UploadFrom.DIRECT, null, file.GetContentType(), copiedBucket, null, fnam, false, false, Freenet.Node.Node.FORK_ON_CACHEABLE_DEFAULT, HighLevelSimpleClientImpl.EXTRA_INSERTS_SINGLE_BLOCK, HighLevelSimpleClientImpl.EXTRA_INSERTS_SPLITFILE_HEADER, false, cmode, overrideSplitfileKey, false, outer.fcp.GetCore());
								if(clientPut != null)
									try {
										outer.fcp.StartBlocking(clientPut, context);
									} catch (IdentifierCollisionException e) {
										Logger.Error(this, "Cannot put same file twice in same millisecond");
										WritePermanentRedirect(ctx, "Done", outer.Path());
										return false;
									}
								WritePermanentRedirect(ctx, "Done", outer.Path());
								return true;
							} catch (IdentifierCollisionException e) {
								Logger.Error(this, "Cannot put same file twice in same millisecond");
								WritePermanentRedirect(ctx, "Done", outer.Path());
								return false;
							} catch (NotAllowedException e) {
								outer.WriteError(L10n("errorAccessDenied"), L10n("errorAccessDeniedFile", "file", file.GetFilename()), ctx, false, true);
								return false;
							} catch (FileNotFoundException e) {
								outer.WriteError(L10n("errorNoFileOrCannotRead"), L10n("errorAccessDeniedFile", "file", file.GetFilename()), ctx, false, true);
								return false;
							} catch (MalformedURLException mue1) {
								outer.WriteError(L10n("errorInvalidURI"), L10n("errorInvalidURIToU"), ctx, false, true);
								return false;
							} catch (MetadataUnresolvedException e) {
								Logger.Error(this, "Unresolved metadata in starting insert from data uploaded from browser: "+e, e);
								WritePermanentRedirect(ctx, "Done", outer.Path());
								return false;
								// FIXME should this be a proper localised message? It shouldn't happen... but we'd like to get reports if it does.
							} catch (Exception t) {
								outer.WriteInternalError(t, ctx);
								return false;
							} finally {
								done.CountDown();
							}
							} catch (IOException e) {
								// Ignore
								return false;
							} catch (ToadletContextClosedException e) {
								// Ignore
								return false;
							}
						}

					
	}

	public partial class PersistentJob_Anon2 : IPersistentJob {
	internal QueueToadlet outer;

		internal CompatibilityMode cmode;
		internal bool compress;
		internal string contentType;
		internal IToadletContext ctx;
		internal CountDownLatch done;
		internal FileInfo file;
		internal FreenetURI furi;
		internal string identifier;
		internal byte[] overrideSplitfileKey;
		internal string target;
		internal PersistentJob_Anon2(QueueToadlet outer, CompatibilityMode cmode, bool compress, string contentType, IToadletContext ctx, CountDownLatch done, FileInfo file, FreenetURI furi, string identifier, byte[] overrideSplitfileKey, string target) { this.outer = outer; this.cmode = cmode; this.compress = compress; this.contentType = contentType; this.ctx = ctx; this.done = done; this.file = file; this.furi = furi; this.identifier = identifier; this.overrideSplitfileKey = overrideSplitfileKey; this.target = target; }


						public override string ToString() {
							return "QueueToadlet StartLocalFileInsert";
						}

						public virtual bool Run(ClientContext context) {
							ClientPut clientPut;
							try {
							try {
								clientPut = new ClientPut(outer.fcp.GetGlobalForeverClient(), furi, identifier, int.MaxValue, null, RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS, Persistence.FOREVER, null, false, !compress, -1, UploadFrom.DISK, file, contentType, new FileBucket(file, true, false, false, false), null, target, false, false, Freenet.Node.Node.FORK_ON_CACHEABLE_DEFAULT, HighLevelSimpleClientImpl.EXTRA_INSERTS_SINGLE_BLOCK, HighLevelSimpleClientImpl.EXTRA_INSERTS_SPLITFILE_HEADER, false, cmode, overrideSplitfileKey, false, outer.fcp.GetCore());
								if(logMINOR) Logger.Minor(this, "Started global request to insert "+file+" to CHK@ as "+identifier);
								if(clientPut != null)
									try {
										outer.fcp.StartBlocking(clientPut, context);
									} catch (IdentifierCollisionException e) {
										Logger.Error(this, "Cannot put same file twice in same millisecond");
										WritePermanentRedirect(ctx, "Done", outer.Path());
										return false;
									} catch (PersistenceDisabledException e) {
										// Impossible???
									}
								WritePermanentRedirect(ctx, "Done", outer.Path());
								return true;
							} catch (IdentifierCollisionException e) {
								Logger.Error(this, "Cannot put same file twice in same millisecond");
								WritePermanentRedirect(ctx, "Done", outer.Path());
								return false;
							} catch (MalformedURLException e) {
								outer.WriteError(L10n("errorInvalidURI"), L10n("errorInvalidURIToU"), ctx);
								return false;
							} catch (FileNotFoundException e) {
								outer.WriteError(L10n("errorNoFileOrCannotRead"), L10n("errorAccessDeniedFile", "file", target), ctx);
								return false;
							} catch (NotAllowedException e) {
								outer.WriteError(L10n("errorAccessDenied"), L10n("errorAccessDeniedFile", new string[]{ "file" }, new string[]{ file.GetName() }), ctx);
								return false;
							} catch (MetadataUnresolvedException e) {
								Logger.Error(this, "Unresolved metadata in starting insert from data from file: "+e, e);
								WritePermanentRedirect(ctx, "Done", outer.Path());
								return false;
								// FIXME should this be a proper localised message? It shouldn't happen... but we'd like to get reports if it does.
							} finally {
								done.CountDown();
							}
							} catch (IOException e) {
								// Ignore
								return false;
							} catch (ToadletContextClosedException e) {
								// Ignore
								return false;
							}
						}

					
	}

	public partial class PersistentJob_Anon3 : IPersistentJob {
	internal QueueToadlet outer;

		internal bool compress;
		internal IToadletContext ctx;
		internal CountDownLatch done;
		internal FileInfo file;
		internal FreenetURI furi;
		internal string identifier;
		internal byte[] overrideSplitfileKey;
		internal PersistentJob_Anon3(QueueToadlet outer, bool compress, IToadletContext ctx, CountDownLatch done, FileInfo file, FreenetURI furi, string identifier, byte[] overrideSplitfileKey) { this.outer = outer; this.compress = compress; this.ctx = ctx; this.done = done; this.file = file; this.furi = furi; this.identifier = identifier; this.overrideSplitfileKey = overrideSplitfileKey; }


						public override string ToString() {
							return "QueueToadlet StartLocalDirInsert";
						}

						public virtual bool Run(ClientContext context) {
							ClientPutDir clientPutDir;
							try {
								try {
									clientPutDir = new ClientPutDir(outer.fcp.GetGlobalForeverClient(), furi, identifier, int.MaxValue, RequestStarter.BULK_SPLITFILE_PRIORITY_CLASS, Persistence.FOREVER, null, false, !compress, -1, file, null, false, /* make include hidden files configurable? FIXME */ false, true, false, false, Freenet.Node.Node.FORK_ON_CACHEABLE_DEFAULT, HighLevelSimpleClientImpl.EXTRA_INSERTS_SINGLE_BLOCK, HighLevelSimpleClientImpl.EXTRA_INSERTS_SPLITFILE_HEADER, false, overrideSplitfileKey, outer.fcp.GetCore());
									if(logMINOR) Logger.Minor(this, "Started global request to insert dir "+file+" to "+furi+" as "+identifier);
									if(clientPutDir != null) {
										try {
											outer.fcp.StartBlocking(clientPutDir, context);
										} catch (IdentifierCollisionException e) {
											Logger.Error(this, "Cannot put same file twice in same millisecond");
											WritePermanentRedirect(ctx, "Done", outer.Path());
											return false;
										} catch (PersistenceDisabledException e) {
											outer.SendPersistenceDisabledError(ctx);
											return false;
										}
									}
									WritePermanentRedirect(ctx, "Done", outer.Path());
									return true;
								} catch (IdentifierCollisionException e) {
									Logger.Error(this, "Cannot put same directory twice in same millisecond");
									WritePermanentRedirect(ctx, "Done", outer.Path());
									return false;
								} catch (MalformedURLException e) {
									outer.WriteError(L10n("errorInvalidURI"), L10n("errorInvalidURIToU"), ctx);
									return false;
								} catch (FileNotFoundException e) {
									outer.WriteError(L10n("errorNoFileOrCannotRead"), L10n("errorAccessDeniedFile", "file", file.ToString()), ctx);
									return false;
								} catch (TooManyFilesInsertException e) {
									outer.WriteError(L10n("tooManyFilesInOneFolder"), L10n("tooManyFilesInOneFolder"), ctx);
									return false;
								} finally {
									done.CountDown();
								}
							} catch (IOException e) {
								// Ignore
								return false;
							} catch (ToadletContextClosedException e) {
								// Ignore
								return false;
							}
						}

					
	}

	public partial class PersistentJob_Anon4 : IPersistentJob {
	internal QueueToadlet outer;

		internal bool count;
		internal IToadletContext ctx;
		internal OutputWrapper ow;
		internal PageMaker pageMaker;
		internal PersistentJob_Anon4(QueueToadlet outer, bool count, IToadletContext ctx, OutputWrapper ow, PageMaker pageMaker) { this.outer = outer; this.count = count; this.ctx = ctx; this.ow = ow; this.pageMaker = pageMaker; }


				public override string ToString() {
					return "QueueToadlet ShowQueue";
				}

				public virtual bool Run(ClientContext context) {
					HTMLNode pageNode = null;
					string plainText = null;
					try {
						if(count) {
							long queued = outer.core.GetRequestStarters().chkFetchSchedulerBulk.CountPersistentWaitingKeys() + outer.core.GetRequestStarters().chkFetchSchedulerRT.CountPersistentWaitingKeys();
							Logger.Minor(this, "Total waiting CHKs: "+queued);
							long reallyQueued = outer.core.GetRequestStarters().chkFetchSchedulerBulk.CountQueuedRequests() + outer.core.GetRequestStarters().chkFetchSchedulerRT.CountQueuedRequests();
							Logger.Minor(this, "Total queued CHK requests (including transient): "+reallyQueued);
							PageNode page = pageMaker.GetPageNode(L10n("title"), ctx);
							pageNode = page.GetOuterNode();
							HTMLNode contentNode = page.GetContentNode();
							/* add alert summary box */
							if(ctx.IsAllowedFullAccess())
								contentNode.AddChild(ctx.GetAlertManager().CreateSummary());
							HTMLNode infoboxContent = pageMaker.GetInfobox("infobox-information", "Queued requests status", contentNode, null, false);
							infoboxContent.AddChild("p", "Total awaiting CHKs: "+queued);
							infoboxContent.AddChild("p", "Total queued CHK requests: "+reallyQueued);
							return false;
						} else /*if(keys)*/ {
							try {
								plainText = outer.MakeKeysList(context, outer.uploads);
							} catch (PersistenceDisabledException e) {
								plainText = null;
							}
							return false;
						}
					} finally {
						lock (ow) {
							ow.done = true;
							ow.pageNode = pageNode;
							ow.plainText = plainText;
							Monitor.PulseAll(ow);
						}
					}
				}
			// Do not use maximal priority: There may be exceptional cases which have higher priority than the UI, to get rid of excessive garbage for example.
			
	}

	public partial class Comparator_Anon1 : IComparer<RequestStatus> {
	internal QueueToadlet outer;

		internal IHTTPRequest request;
		internal Comparator_Anon1(QueueToadlet outer, IHTTPRequest request) : base() { this.outer = outer; this.request = request; }

			public virtual int Compare(RequestStatus firstRequest, RequestStatus secondRequest) {
				
				if(firstRequest == secondRequest) return 0; // Short cut.
				
				int result = 0;
				bool isSet = true;

				if(request.IsParameterSet("sortBy")){
					string sortBy = request.GetParam("sortBy");

					switch (sortBy) {
						case "id":
							result = firstRequest.GetIdentifier().CompareToIgnoreCase(secondRequest.GetIdentifier());
							if(result == 0)
								result = firstRequest.GetIdentifier().JCompareTo(secondRequest.GetIdentifier());
							break;
						case "size":
							result = Fields.Compare(firstRequest.GetTotalBlocks(), secondRequest.GetTotalBlocks());
							break;
						case "progress":
							bool firstFinalized = firstRequest.IsTotalFinalized();
							bool secondFinalized = secondRequest.IsTotalFinalized();
							if(firstFinalized && !secondFinalized)
								result = 1;
							else if(secondFinalized && !firstFinalized)
								result = -1;
							else {
								double firstProgress = ((double)firstRequest.GetFetchedBlocks()) / ((double)firstRequest.GetMinBlocks());
								double secondProgress = ((double)secondRequest.GetFetchedBlocks()) / ((double)secondRequest.GetMinBlocks());
								result = Fields.Compare(firstProgress, secondProgress);
							}
							break;
						case "lastActivity":
							result = Fields.Compare(firstRequest.GetLastSuccess(),
									secondRequest.GetLastSuccess());
							break;
						case "lastFailure":
							result = Fields.Compare(firstRequest.GetLastFailure(),
									secondRequest.GetLastFailure());
							break;
						default:
							isSet=false;
							break;
					}
				}else
					isSet=false;

				if(!isSet){
					result = Fields.Compare(firstRequest.GetPriority(), secondRequest.GetPriority());
					if(result == 0)
						result = firstRequest.GetIdentifier().JCompareTo(secondRequest.GetIdentifier());
				}

				if(result == 0){
					return 0;
				}else if(request.IsParameterSet("reversed")){
					outer.isReversed = true;
					return result > 0 ? -1 : 1;
				}else{
					outer.isReversed = false;
					return result < 0 ? -1 : 1;
				}
			}
		
	}
}
